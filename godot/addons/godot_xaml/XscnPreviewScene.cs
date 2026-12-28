using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;
using ObjectValue = GodotXaml.Core.Values.GodotObject;

namespace GodotXaml.Addon;

/// <summary>What a preview of <c>.xscn</c> text gave.</summary>
/// <param name="Root">
/// The instantiated scene, which the caller owns and frees; null when the text has a parse error, the conversion an error,
/// a stripped preview cannot read or strip a scene the text instances (an issue names it), a scene tile's scene builds
/// nothing (an issue names the tile), a stripped preview's build asked for a path the judge did not accept and that may run
/// code, or the guard over the build did not hold (an issue says which, <see cref="XscnPreviewGuard"/>), or Godot could not
/// load or instantiate the converted text (its reason is then in Godot's log).
/// </param>
/// <param name="Diagnostics">The parse's diagnostics, never pushed to Godot's log.</param>
/// <param name="Issues">
/// The conversion's and the build's issues, never pushed to Godot's log; empty when the text did not parse. A build the guard
/// refuses adds one <see cref="ConversionCodes.InstanceNotStripped"/> error at the document's path, its message the guard's
/// refusal.
/// </param>
/// <param name="Document">
/// The parsed document, whose elements' spans locate each node's source (<see cref="XscnPreviewRects"/>); null when the
/// text did not parse.
/// </param>
/// <param name="ScriptsRan">
/// Whether the scene was built with its own scripts, which a request asks for and the project setting allows; false when
/// there is no root.
/// </param>
/// <param name="HoldsFiles">
/// Whether the preview may keep files of the project in Godot's cache through C# wrappers until they are let go: the build read a
/// tile map's TileSet (<see cref="XscnPreviewTiles"/>), or the document refers to a file that is no scene and no script and has
/// no .import file beside it, or it has a sub-resource that is a Shader, or it refers to a scene and scripts were kept or the
/// scene is used as a value. False when no build ran.
/// </param>
internal sealed record PreviewScene(
    Node? Root,
    ImmutableArray<XscnDiagnostic> Diagnostics,
    ImmutableArray<ConversionIssue> Issues,
    XscnDocument? Document,
    bool ScriptsRan,
    bool HoldsFiles
)
{
    /// <summary>Frees the root, when there is one, and lets go of the files it may hold. Main thread only.</summary>
    internal void Free() => FreeWith(Root);

    /// <summary>
    /// Frees the node, which holds the root by now, unless it is freed already, and lets go of the files the preview may hold.
    /// Main thread only.
    /// </summary>
    /// <param name="holder">The root, or the ancestor it was added under; null for a preview with no root.</param>
    internal void FreeWith(Node? holder)
    {
        if (holder is not null && Godot.GodotObject.IsInstanceValid(holder))
        {
            holder.Free();
        }

        if (HoldsFiles)
        {
            XscnPreviewTiles.Release();
        }
    }
}

/// <summary>
/// Turns <c>.xscn</c> text, saved or not, into an instantiated scene for the preview server: parsed, converted, loaded
/// through Godot's text loader with the cache ignored, and instantiated. The text is written only to the load route's own
/// temp file, and a stripped preview's instanced scenes only to their copies in the same folder, never under the project.
/// Main thread only: it calls Godot.
/// </summary>
internal static class XscnPreviewScene
{
    /// <summary>The project setting that lets a request keep the scene's scripts; off when unset.</summary>
    internal const string AllowScriptsSetting = "godot_xaml/preview_server/allow_scripts";

    private const string ScriptProperty = "script";

    /// <summary>AnimationMixer's property that lets it process.</summary>
    internal const string ActiveProperty = "active";

    // The base of AnimationPlayer and AnimationTree, the nodes that play an animation by themselves.
    private const string MixerClass = "AnimationMixer";

    // The base of the one class that turns a translated message into a load (see MayBeLabel).
    private const string LabelClass = "RichTextLabel";

    // The one class whose plural_format Godot translates (see KeepsTranslation).
    private const string SpinBoxClass = "SpinBox";

    // Node's auto_translate_mode property (scene/main/node.h, AutoTranslateMode) and its Disabled value.
    internal const string AutoTranslateProperty = "auto_translate_mode";

    internal const int DisabledAutoTranslateMode = 2;

    // The base of every script class; outside the editor the conversion types a script's ext_resource with it.
    private const string ScriptClass = "Script";

    // The class whose built-in sources can include files.
    private const string ShaderClass = "Shader";

    private const string SceneClass = "PackedScene";

    private static readonly GodotTypeRef ObjectType = new("Object");

    // Made once, since a StringName made per call from a literal is left to its finalizer, which can run after the engine
    // has shut down. The empty name is the main translation domain (TranslationServer::get_or_add_domain,
    // core/string/translation_server.cpp), where a node outside the tree translates.
    private static readonly StringName MainTranslationDomain = "";

    /// <summary>Parses, converts, loads and instantiates the text as the scene at <paramref name="resPath"/>.</summary>
    /// <param name="text">The <c>.xscn</c> text.</param>
    /// <param name="resPath">The document's <c>res://</c> path, which relative references resolve against.</param>
    /// <param name="scriptsRequested">
    /// Whether the request asks for the scene's scripts; they are kept only when <see cref="AllowScriptsSetting"/> is on too.
    /// </param>
    /// <returns>The root, or null, with the parse's diagnostics and the conversion's issues.</returns>
    internal static PreviewScene Instantiate(string text, string resPath, bool scriptsRequested)
    {
        XscnParseResult parsed = XscnParser.Parse(text, XscnDocumentKind.Scene, XscnMetadata.For(XscnMarker.Read(text), resPath));
        if (parsed.HasErrors)
        {
            return new PreviewScene(null, parsed.Diagnostics, [], null, ScriptsRan: false, HoldsFiles: false);
        }

        ConversionResult<TscnDocument> result = XscnLoading.ToTscn(parsed.Document, resPath);
        if (result.Issues.Any(issue => issue.Severity == ConversionSeverity.Error))
        {
            return new PreviewScene(null, parsed.Diagnostics, result.Issues, parsed.Document, ScriptsRan: false, HoldsFiles: false);
        }

        // The text loader reads the temp file, so each path is made a resource path against the document's, as a load does.
        TscnDocument converted = result.Document with
        {
            ExtResources = [.. result.Document.ExtResources.Select(ext => ext with { Path = XscnLoading.Localized(resPath, ext.Path) })],
        };
        if (scriptsRequested && ScriptsAllowed())
        {
            return Previewed(Build(resPath, converted), parsed, result.Issues, converted, scripts: true);
        }

        // Each scene the text instances, at any depth, is loaded from a stripped copy, deleted once the load is done.
        using var instances = new XscnPreviewInstances();
        TscnDocument stripped = instances.Stripped(converted, resPath);
        return instances.Issues.Count > 0
            ? new PreviewScene(
                null,
                parsed.Diagnostics,
                [.. result.Issues, .. instances.Issues],
                parsed.Document,
                ScriptsRan: false,
                HoldsFiles: false
            )
            : Previewed(LoadStripped(resPath, stripped, instances), parsed, result.Issues, converted, scripts: false);
    }

    // The converted document is the one before stripping, which says what the preview may hold.
    private static PreviewScene Previewed(
        BuiltScene built,
        XscnParseResult parsed,
        ImmutableArray<ConversionIssue> issues,
        TscnDocument converted,
        bool scripts
    ) =>
        new(
            built.Root,
            parsed.Diagnostics,
            built.Refusal is { } refusal ? [.. issues, refusal] : issues,
            parsed.Document,
            ScriptsRan: scripts && built.Root is not null,
            HoldsFiles: built.TileSetRead || HoldsFiles(converted, scripts)
        );

    // Whether the document may make a build keep files of the project in Godot's cache that letting go of them helps with. An
    // imported file is stale because of its import, which letting go does not change.
    private static bool HoldsFiles(TscnDocument converted, bool scripts)
    {
        if (converted.SubResources.Any(sub => XscnPreviewReferences.Inherits(sub.Type, ShaderClass) == true))
        {
            return true;
        }

        HashSet<string> values = ExtValueIds(converted);
        return converted.ExtResources.Any(ext =>
            ext.Type == SceneClass
                ? scripts || values.Contains(ext.Id)
                : !IsScriptClass(ext.Type) && !File.Exists(ProjectSettings.GlobalizePath(ext.Path) + ".import")
        );
    }

    // The ids of the ext_resources used as a value, at any depth: a node's instance is none. Godot's loader of a .xscn, which
    // scripts that are kept leave in place, and its walk of a held scene read the files the scene holds.
    private static HashSet<string> ExtValueIds(TscnDocument converted) =>
        XscnPreviewText
            .References(converted with { Nodes = [.. converted.Nodes.Select(node => node with { Instance = null })] })
            .ToHashSet(StringComparer.Ordinal);

    // What a build gave: the root, which its receiver owns, and whether a TileSet was read, or no root, with the issue that
    // refused it when one did.
    private readonly record struct BuiltScene(Node? Root, ConversionIssue? Refusal, bool TileSetRead);

    private static bool ScriptsAllowed()
    {
        using Variant fallback = false;
        using Variant setting = ProjectSettings.GetSetting(AllowScriptsSetting, fallback);
        return setting.AsBool();
    }

    // The scripts-off build: no translated text is looked up, and no tray icon is left to show. It runs under the guard, which
    // answers for every path the judge did not accept; a build it refuses gives no root and the refusal as its one issue.
    private static BuiltScene LoadStripped(string resPath, TscnDocument stripped, XscnPreviewInstances instances)
    {
        GuardedBuild<BuiltScene> guarded = XscnPreviewGuard.Run(instances.Accepts, () => WithoutMainTranslations(() => Build(resPath, stripped)));
        BuiltScene built = guarded.Refusal is { } refusal ? Refused(guarded.Value.Root, refusal, resPath) : guarded.Value;
        if (built.Root is not null)
        {
            XscnPreviewReach.HideStatusIndicators(built.Root);
        }

        return built;
    }

    // Nothing of a build the guard refuses is kept: its root is freed, then what it read is let go of, since a stand-in can
    // be why a tile's scene built nothing.
    private static BuiltScene Refused(Node? root, string refusal, string resPath)
    {
        root?.Free();
        XscnPreviewTiles.Release();
        var issue = new ConversionIssue(ConversionCodes.InstanceNotStripped, ConversionSeverity.Error, refusal, resPath);
        return new BuiltScene(null, issue, TileSetRead: false);
    }

    // The built scene. A refusal lets go of the files it read, so the preview of a corrected one does not get the old scene
    // from Godot's cache.
    private static BuiltScene Build(string resPath, TscnDocument converted)
    {
        BuiltScene built = LoadAndInstantiate(resPath, converted);
        if (built.Refusal is not null)
        {
            XscnPreviewTiles.Release();
        }

        return built;
    }

    // The load route names the sub-resources "<resPath>::<id>" without caching them in this mode. The scene's wrapper is
    // disposed once instantiated, so the scene is freed with the last reference; the nodes do not hold it.
    // Never inlined: every local that holds a wrapper of a resource must be gone when Build lets go of them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static BuiltScene LoadAndInstantiate(string resPath, TscnDocument converted)
    {
        using Variant loaded = XscnLoadRoute.Load(
            resPath,
            TscnWriter.Write(converted),
            isScene: true,
            "PackedScene",
            ResourceFormatLoader.CacheMode.Ignore
        );
        if (loaded.VariantType != Variant.Type.Object || loaded.AsGodotObject() is not PackedScene scene)
        {
            return default;
        }

        using (scene)
        {
            Node? root = scene.Instantiate(PackedScene.GenEditState.Disabled);
            return root is null ? default : WithTilesChecked(root, resPath);
        }
    }

    // The root, or the refusal of a scene tile that would end Godot once the root is inside a tree; the root is then freed.
    private static BuiltScene WithTilesChecked(Node root, string resPath)
    {
        bool kept = false;
        try
        {
            TileTrial trial = XscnPreviewTiles.Try(root, resPath);
            kept = trial.Refusal is null;
            return new BuiltScene(kept ? root : null, trial.Refusal, kept && trial.TileSetRead);
        }
        finally
        {
            if (!kept)
            {
                root.Free();
            }
        }
    }

    // Turns the main translation domain off while the build runs and puts back the Enabled value it had, which the editor
    // normally keeps off already.
    internal static T WithoutMainTranslations<T>(Func<T> build)
    {
        TranslationDomain domain = TranslationServer.GetOrAddDomain(MainTranslationDomain);
        bool enabled = domain.Enabled;
        domain.Enabled = false;
        try
        {
            return build();
        }
        finally
        {
            domain.Enabled = enabled;
        }
    }

    /// <summary>
    /// The document with no script from its own text: no <c>script</c> property that names a script (an explicit null
    /// stays), no Script-class sub-resource, no ext_resource whose resolved file is a script
    /// (<see cref="XscnPreviewReferences.Classify(TscnExtResource, Func{string, PreviewReferenceKind})"/>) or whose type is a
    /// Script class, no tag field the model does not hold, no connection, no animation that plays (<see cref="Playback"/>),
    /// and no translation a RichTextLabel could make: a node that may be a RichTextLabel is written
    /// <c>auto_translate_mode</c> Disabled first (<see cref="MayBeLabel"/>), and a node whose class another scene says
    /// keeps only a Disabled mode (<see cref="KeepsTranslation"/>), and no <c>plural_format</c> on a node that may be a
    /// SpinBox. A connection or an animation calls a method or writes a property of the preview's nodes, and a translated
    /// message's [img] path loads a file. Each <c>_bundled</c> value is stripped so too (<see cref="XscnPreviewBundled"/>),
    /// and a resource file's
    /// <c>[resource]</c> properties as a sub-resource's are. A property that would act on the editor around the preview or
    /// keep a node processing, or move a built node, is dropped or overridden (<see cref="XscnPreviewReach"/>). A
    /// NodePath that leaves its own scene, or a String or StringName Godot turns into one, is emptied
    /// (<see cref="XscnPreviewPaths"/>), and an override loses its <c>unique_id</c>, by which Godot could find the file's root
    /// for it (<see cref="WithoutRecovery"/>). Every other property stays: Godot sets each stored node
    /// property with <c>node->set</c> and is silent on one the class lacks
    /// (packed_scene.cpp:372-383), so a script's exported values stay where the class has them. The scenes the document
    /// instances are stripped apart (<see cref="XscnPreviewInstances"/>).
    /// </summary>
    /// <remarks>
    /// A test seam: each file is classified afresh and no path value is reported, so every <c>Resource()</c> value of a
    /// kind the preview refuses is kept as written. The preview strips through the overload that takes a classification
    /// and a path-value callback.
    /// </remarks>
    /// <param name="document">The converted scene.</param>
    /// <returns>
    /// The stripped scene. A reference to a removed resource, or a <c>Resource()</c> value whose file is a script, in a
    /// property value or a node's <c>instance</c> becomes <c>null</c>; as a typed container's element, key or value type it becomes
    /// <c>Object</c>, the values kept, since the text loader loads every script a type names and a GDScript runs its static
    /// initializer as it loads. A <c>Resource()</c> type becomes <c>Object</c> whatever it names.
    /// </returns>
    internal static TscnDocument WithoutScripts(TscnDocument document) => WithoutScripts(document, XscnPreviewReferences.ClassifyFile, (_, _) => { });

    /// <summary>The document with no script from its own text, as <see cref="WithoutScripts(TscnDocument)"/> gives it.</summary>
    /// <param name="document">The converted scene or resource.</param>
    /// <param name="kindOf">What the preview makes of a resolved path, read for every ext_resource and path value.</param>
    /// <param name="pathValue">Called with each <c>Resource()</c> value's resolved path and kind, the strip's own answer.</param>
    /// <returns>The stripped document.</returns>
    internal static TscnDocument WithoutScripts(
        TscnDocument document,
        Func<string, PreviewReferenceKind> kindOf,
        Action<string, PreviewReferenceKind> pathValue
    )
    {
        // The text loader loads every ext_resource and sub_resource, and a built-in script runs its static initializer as
        // its source is set (modules/gdscript/gdscript.cpp), so a script must leave the text, not only the nodes.
        var removedExts = new HashSet<string>(
            // An ext is a script by the file it resolves to (XscnPreviewReferences); its declared type, the converter's guess,
            // can only add one.
            document
                .ExtResources.Where(ext => IsScriptClass(ext.Type) || XscnPreviewReferences.Classify(ext, kindOf) == PreviewReferenceKind.Script)
                .Select(ext => ext.Id),
            StringComparer.Ordinal
        );
        var removedSubs = new HashSet<string>(
            document.SubResources.Where(sub => IsScriptClass(sub.Type)).Select(sub => sub.Id),
            StringComparer.Ordinal
        );
        // The nodes, every sub_resource and the [resource] section name the resources to remove before any is filtered,
        // so a reference to a script another names is nulled too.
        foreach (TscnNode node in document.Nodes)
        {
            AddScriptReferences(node.Properties, removedExts, removedSubs);
        }

        foreach (TscnSubResource sub in document.SubResources)
        {
            AddScriptReferences(sub.Properties, removedExts, removedSubs);
        }

        AddScriptReferences(document.ResourceProperties, removedExts, removedSubs);
        var removed = new RemovedResources(removedExts, removedSubs, kindOf, pathValue);
        return WithoutUnknownFields(
            StrippedScene(
                document with
                {
                    ExtResources = [.. document.ExtResources.Where(ext => !removedExts.Contains(ext.Id))],
                    // Each _bundled is stilled while its references are still there, then nulled with the rest of the
                    // resource's values: one stilled after nulling loses the External scene it names and is left unstripped.
                    SubResources =
                    [
                        .. document
                            .SubResources.Where(sub => !removedSubs.Contains(sub.Id))
                            .Select(sub => sub with { Properties = StrippedResource(sub.Type, sub.Properties, removed) }),
                    ],
                    ResourceProperties = StrippedResource(document.Header.Type, document.ResourceProperties, removed),
                },
                removed
            )
        );
    }

    // A resource's properties with no script, nothing in a _bundled that runs, and no path that leaves the file's scene.
    private static ImmutableArray<TscnProperty> StrippedResource(string? type, ImmutableArray<TscnProperty> properties, RemovedResources removed) =>
        Stripped(type, XscnPreviewPaths.OfResource(type, XscnPreviewBundled.Stilled(type, properties)), removed);

    // Whether Godot makes the node from this text: it has a class, or an instance the strip left.
    private static bool Creates(TscnNode node) => node.Type is not null || node.Instance is not (null or GodotNull);

    // An override without its unique id. Godot looks one it does not find by name up by that id, from the nearest instance
    // above it or the root, that node included (scene/resources/packed_scene.cpp, _find_node_by_id), so its properties could
    // land on the file's root, where a path that climbs once leaves the scene. By name Godot looks below the parent alone.
    private static TscnNode WithoutRecovery(TscnNode node) =>
        Creates(node) || node.InstancePlaceholder is not null ? node : node with { UniqueId = null };

    // The scene with no script: each node's script removed, its values and instance nulled where they name a removed
    // resource, its paths that leave the scene emptied and its animation stopped, no connection, and no tag field the model
    // does not hold.
    private static TscnDocument StrippedScene(TscnDocument document, RemovedResources removed)
    {
        // The text loader parses a node's instance= as a value too, a Resource() path loading as it is parsed.
        ImmutableArray<TscnNode> nodes =
        [
            .. document
                .Nodes.Select(Stilled)
                .Select(node => node with { Instance = node.Instance is { } instance ? Nulled(instance, removed) : null, Extra = [] })
                .Select(WithoutRecovery),
        ];
        return document with
        {
            // The root is the node with no parent.
            Nodes =
            [
                .. nodes.Select(node =>
                    node with
                    {
                        Properties = Stripped(
                            resourceType: null,
                            XscnPreviewPaths.OfNode(node, XscnPreviewPaths.DepthOf(isRoot: node.Parent is null)),
                            removed
                        ),
                    }
                ),
            ],
            // A connection calls any method of a node, and some built-in ones load a file, scripts included
            // (Node::_duplicate, scene/main/node.cpp), so which nodes lost a script does not say which are safe.
            Connections = [],
            Editables = [.. document.Editables.Select(editable => editable with { Extra = [] })],
        };
    }

    /// <summary>What the strip does to the properties that make a node play an animation.</summary>
    internal enum Playback
    {
        /// <summary>The node's class plays nothing by itself.</summary>
        Unchanged,

        /// <summary>The node's class may be an AnimationMixer, active unless told otherwise: it is written inactive.</summary>
        Stopped,

        /// <summary>
        /// The node's class is another scene's to say, so whatever would start a player is dropped. The scene that creates
        /// the player has it inactive.
        /// </summary>
        NotStarted,
    }

    /// <summary>What the strip does to a node's playback.</summary>
    /// <param name="type">The class the node names, or null when it names none.</param>
    /// <param name="instanced">Whether the node is an instance's root, whose class Godot takes from the instanced scene.</param>
    /// <returns>The treatment.</returns>
    internal static Playback PlaybackOf(string? type, bool instanced) =>
        type is not null && MayBeMixer(type) ? Playback.Stopped
        : type is null || instanced ? Playback.NotStarted
        : Playback.Unchanged;

    // Whether Godot may make an AnimationMixer of the class. One nothing here knows may be an old name that Godot maps to
    // another class as it loads (ClassDB::add_compatibility_class: AnimationTreePlayer becomes AnimationTree), and active is
    // a property any other class ignores.
    private static bool MayBeMixer(string type) => XscnPreviewReferences.Inherits(type, MixerClass) != false;

    // Whether Godot may make a RichTextLabel of the class. One nothing here knows may be an old name that Godot maps to
    // another class as it loads (ClassDB::add_compatibility_class), and RichTextLabel is the only class that turns a
    // translated message into a load (scene/gui/rich_text_label.cpp, append_text: an [img] path loads as the text parses).
    internal static bool MayBeLabel(string? type) => type is not null && XscnPreviewReferences.Inherits(type, LabelClass) != false;

    // Whether Godot may make a SpinBox of the node: its class is another scene's to say (no type, an instance or a
    // placeholder), or the class is SpinBox, inherits it or is one nothing here knows (an old name Godot may map to it).
    private static bool MayBeSpinBox(string? type, bool instanced) =>
        type is null || instanced || XscnPreviewReferences.Inherits(type, SpinBoxClass) != false;

    // Whether a property that reaches translation, or a node_paths entry where value is null, stays as written.
    // plural_format never stays on a node that may be a SpinBox: SpinBox::_get_text passes it to tr_n in Godot 4.8, which
    // evaluates a translation's plural rule as an Expression, and an Expression can load a script.
    internal static bool KeepsTranslation(string? type, bool instanced, string? name, GodotValue? value) =>
        name switch
        {
            "auto_translate_mode" or "auto_translate" => KeepsTranslateMode(type, instanced, name, value),
            "plural_format" => !MayBeSpinBox(type, instanced),
            _ => true,
        };

    // Whether a node's translation mode property stays. A node that may be a RichTextLabel gets auto_translate_mode
    // Disabled written first instead, whatever instance, placeholder or base scene says (rich_text_label.cpp turns a
    // translated message into a load, MayBeLabel). A typed node that cannot be a label keeps its own writes: Godot 4.8's
    // SpinBox reads the mode for its number format (scene/gui/spin_box.cpp). A node whose class is another scene's to say
    // (no type, an instance, a placeholder, or the first node of a _bundled whose base_scene key is present;
    // packed_scene.cpp inherits only from a base scene of 0 or more) keeps auto_translate_mode only when it is already
    // Disabled: any other value would turn translation on for a RichTextLabel that scene creates. auto_translate is
    // Control's and Window's old bool for the mode (scene/gui/control.cpp, scene/main/window.cpp) and stays only on a
    // typed non-label node.
    private static bool KeepsTranslateMode(string? type, bool instanced, string name, GodotValue? value)
    {
        if (MayBeLabel(type))
        {
            return false;
        }

        if (type is not null && !instanced)
        {
            return true;
        }

        return name == AutoTranslateProperty && value is GodotInt { Value: DisabledAutoTranslateMode };
    }

    /// <summary>
    /// Whether the property stays under the treatment. <c>playback_active</c> is AnimationPlayer's old name for
    /// <c>active</c>, and any name that starts with <c>playback/play</c> one for <c>current_animation</c>, which no other
    /// class has (animation_player.cpp, AnimationPlayer::_set). An animation is never set to an empty name instead: that
    /// asks a playing player for a stop, which seeks (AnimationPlayer::set_current_animation).
    /// </summary>
    /// <param name="playback">The node's treatment.</param>
    /// <param name="name">The property's name.</param>
    /// <param name="value">The property's value.</param>
    /// <returns>False for a property to drop.</returns>
    internal static bool Keeps(Playback playback, string? name, GodotValue? value) =>
        name?.StartsWith("playback/play", StringComparison.Ordinal) != true
        && (
            playback == Playback.Unchanged
            || name switch
            {
                "current_animation" or "autoplay" => false,
                ActiveProperty or "playback_active" => playback == Playback.NotStarted && value is GodotBool { Value: false },
                _ => true,
            }
        );

    // The node with nothing that plays an animation and with translation Disabled when it may be a RichTextLabel, whatever
    // instance, placeholder or base scene says, written first because properties are set in order and text parses as it is
    // set. A name in node_paths makes Godot set the property to a node instead of the value written (packed_scene.cpp,
    // SceneState::instantiate), so active and every property Keeps, KeepsTranslation or XscnPreviewReach drops leave that
    // list too.
    private static TscnNode Stilled(TscnNode node)
    {
        bool instanced = node.Instance is not null || node.InstancePlaceholder is not null;
        Playback playback = PlaybackOf(node.Type, instanced);
        ImmutableArray<TscnProperty> kept = [.. node.Properties.Where(property => Stays(property.Name, property.Value))];
        if (playback == Playback.Stopped)
        {
            kept = kept.Add(new TscnProperty(ActiveProperty, new GodotBool(false)));
        }

        kept = kept.AddRange(XscnPreviewReach.SafeValuesOf(node.Type));

        if (MayBeLabel(node.Type))
        {
            kept = kept.Insert(0, new TscnProperty(AutoTranslateProperty, new GodotInt(DisabledAutoTranslateMode)));
        }

        return node with
        {
            Properties = kept,
            NodePaths = [.. node.NodePaths.Where(name => Stays(name, value: null))],
        };

        bool Stays(string name, GodotValue? value) =>
            Keeps(playback, name, value)
            && KeepsTranslation(node.Type, instanced, name, value)
            && XscnPreviewReach.KeepsOnNode(node.Type, instanced, name);
    }

    // The document with no tag field the model does not hold in its header, ext_resources and sub_resources; the scene's
    // sections lose theirs as it is stripped. The text loader parses every tag field as a value, a Resource() path
    // loading as it is parsed (variant_parser.cpp, _parse_tag, with no Resource( hook set by resource_format_text.cpp), and
    // the model holds every field Godot reads.
    private static TscnDocument WithoutUnknownFields(TscnDocument document) =>
        document with
        {
            Header = document.Header with { Extra = [] },
            ExtResources = [.. document.ExtResources.Select(ext => ext with { Extra = [] })],
            SubResources = [.. document.SubResources.Select(sub => sub with { Extra = [] })],
        };

    /// <summary>
    /// Whether the type is Script or a class that inherits it, asked of the running <c>ClassDB</c> first and of the addon's
    /// metadata for a class <c>ClassDB</c> lacks (<see cref="XscnPreviewReferences.Inherits"/>).
    /// </summary>
    /// <param name="type">A class name.</param>
    /// <returns>True for a Script class; false for any other, and for a class neither knows.</returns>
    internal static bool IsScriptClass(string type) => XscnPreviewReferences.Inherits(type, ScriptClass) == true;

    // Adds the resource each script reference names to the removed ones.
    private static void AddScriptReferences(ImmutableArray<TscnProperty> properties, HashSet<string> removedExts, HashSet<string> removedSubs)
    {
        foreach (TscnProperty property in properties.Where(IsScriptReference))
        {
            if (property.Value is GodotResourceRef reference)
            {
                (reference.Kind == GodotRefKind.External ? removedExts : removedSubs).Add(reference.Id);
            }
        }
    }

    /// <summary>
    /// Whether the property is a script property that names a script. Any other value, such as the explicit null an instance
    /// or an override carries to detach its scene's script (<c>Script="{x:Null}"</c>), attaches nothing and stays.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <returns>True for a property the strip drops, with the resource it names.</returns>
    internal static bool IsScriptReference(TscnProperty property) =>
        string.Equals(property.Name, ScriptProperty, StringComparison.Ordinal) && property.Value is GodotResourceRef or GodotPathRef;

    /// <summary>
    /// A relative path simplified as NodePath::simplify does (core/string/node_path.cpp): empty and "." segments are dropped,
    /// a ".." removes itself and the segment before it unless that segment is another "..", when both stay; nothing left is
    /// ".".
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The simplified path.</returns>
    internal static string Simplified(string path)
    {
        var segments = new List<string>();
        foreach (string segment in path.Split('/').Where(segment => segment.Length > 0 && segment != "."))
        {
            if (segment == ".." && segments.Count > 0 && segments[^1] != "..")
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }

        return segments.Count == 0 ? "." : string.Join('/', segments);
    }

    // Every resource's properties and every node's, with no resource class, pass here; no node has a property
    // KeepsOnResource drops.
    private static ImmutableArray<TscnProperty> Stripped(string? resourceType, ImmutableArray<TscnProperty> properties, RemovedResources removed) =>
        [
            .. properties
                .Where(property => !IsScriptReference(property) && XscnPreviewReach.KeepsOnResource(resourceType, property.Name))
                .Select(property => property with { Value = Nulled(property.Value, removed) }),
        ];

    // The value with each reference to a removed resource and each Resource() value whose file is a script made null, inside
    // containers too: the text loader loads a Resource() value by its path as it parses it (variant_parser.cpp:1124-1176).
    private static GodotValue Nulled(GodotValue value, RemovedResources removed) =>
        value switch
        {
            GodotResourceRef reference => removed.Contains(reference) ? GodotNull.Instance : value,
            GodotPathRef reference => removed.RemovesPath(reference) ? GodotNull.Instance : value,
            // An Object() value is refused before the strip (XscnPreviewClasses); null keeps one out of the text whatever
            // calls this.
            ObjectValue => GodotNull.Instance,
            GodotArray array => new GodotArray([.. array.Items.Select(item => Nulled(item, removed))], Retyped(array.ElementType, removed)),
            GodotDictionary dictionary => new GodotDictionary(
                [.. dictionary.Entries.Select(entry => new GodotEntry(Nulled(entry.Key, removed), Nulled(entry.Value, removed)))],
                Retyped(dictionary.KeyType, removed),
                Retyped(dictionary.ValueType, removed)
            ),
            _ => value,
        };

    // A container type that names a removed script becomes Object, which every script's instance is. A Resource() type
    // becomes Object whatever it names, since the text loader loads its file as it parses the type
    // (variant_parser.cpp:1217-1237, 1263-1283, 1354-1371) and types the container only by a script, which Object covers.
    private static GodotTypeRef? Retyped(GodotTypeRef? type, RemovedResources removed) =>
        type?.Script switch
        {
            GodotResourceRef reference when removed.Contains(reference) => ObjectType,
            GodotPathRef => ObjectType,
            _ => type,
        };

    // The ext_resource and sub_resource ids the strip removes, and the preview's answer for a Resource() value's file.
    private sealed record RemovedResources(
        HashSet<string> Exts,
        HashSet<string> Subs,
        Func<string, PreviewReferenceKind> KindOf,
        Action<string, PreviewReferenceKind> PathValue
    )
    {
        public bool Contains(GodotResourceRef reference) => (reference.Kind == GodotRefKind.External ? Exts : Subs).Contains(reference.Id);

        // Whether either file the value may load is a script, each reported; a value that resolves to no path loads
        // nothing and stays.
        public bool RemovesPath(GodotPathRef reference)
        {
            bool script = false;
            foreach (string resolved in XscnPreviewReferences.ResolvedPaths(reference))
            {
                PreviewReferenceKind kind = KindOf(resolved);
                PathValue(resolved, kind);
                script |= kind == PreviewReferenceKind.Script;
            }

            return script;
        }
    }
}
