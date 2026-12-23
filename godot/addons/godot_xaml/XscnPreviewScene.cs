using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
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
/// a stripped preview cannot read or strip a scene the text instances (an issue names it), or Godot could not load or
/// instantiate the converted text (its reason is then in Godot's log).
/// </param>
/// <param name="Diagnostics">The parse's diagnostics, never pushed to Godot's log.</param>
/// <param name="Issues">The conversion's issues, never pushed to Godot's log; empty when the text did not parse.</param>
/// <param name="Document">
/// The parsed document, whose elements' spans locate each node's source (<see cref="XscnPreviewRects"/>); null when the
/// text did not parse.
/// </param>
internal sealed record PreviewScene(
    Node? Root,
    ImmutableArray<XscnDiagnostic> Diagnostics,
    ImmutableArray<ConversionIssue> Issues,
    XscnDocument? Document
);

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

    // The base of every script class; outside the editor the conversion types a script's ext_resource with it.
    private const string ScriptClass = "Script";

    private static readonly GodotTypeRef ObjectType = new("Object");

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
            return new PreviewScene(null, parsed.Diagnostics, [], null);
        }

        ConversionResult<TscnDocument> result = XscnLoading.ToTscn(parsed.Document, resPath);
        if (result.Issues.Any(issue => issue.Severity == ConversionSeverity.Error))
        {
            return new PreviewScene(null, parsed.Diagnostics, result.Issues, parsed.Document);
        }

        // The text loader reads the temp file, so each path is made a resource path against the document's, as a load does.
        TscnDocument converted = result.Document with
        {
            ExtResources = [.. result.Document.ExtResources.Select(ext => ext with { Path = XscnLoading.Localized(resPath, ext.Path) })],
        };
        if (scriptsRequested && ScriptsAllowed())
        {
            return new PreviewScene(LoadAndInstantiate(resPath, converted), parsed.Diagnostics, result.Issues, parsed.Document);
        }

        // Each scene the text instances, at any depth, is loaded from a stripped copy, deleted once the load is done.
        using var instances = new XscnPreviewInstances();
        TscnDocument stripped = instances.Stripped(converted, resPath);
        return instances.Issues.Count > 0
            ? new PreviewScene(null, parsed.Diagnostics, [.. result.Issues, .. instances.Issues], parsed.Document)
            : new PreviewScene(LoadAndInstantiate(resPath, stripped), parsed.Diagnostics, result.Issues, parsed.Document);
    }

    private static bool ScriptsAllowed()
    {
        using Variant fallback = false;
        using Variant setting = ProjectSettings.GetSetting(AllowScriptsSetting, fallback);
        return setting.AsBool();
    }

    // The load route names the sub-resources "<resPath>::<id>" without caching them in this mode. The scene's wrapper is
    // disposed once instantiated, so the scene is freed with the last reference; the nodes do not hold it.
    private static Node? LoadAndInstantiate(string resPath, TscnDocument converted)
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
            return null;
        }

        using (scene)
        {
            return scene.Instantiate(PackedScene.GenEditState.Disabled);
        }
    }

    /// <summary>
    /// The document with no script from its own text: no <c>script</c> property that names a script (an explicit null
    /// stays), no Script-class sub-resource, no ext_resource whose resolved file is a script
    /// (<see cref="XscnPreviewReferences.Classify(TscnExtResource, Func{string, PreviewReferenceKind})"/>) or whose type is a
    /// Script class, no tag field the model does not hold, no connection, and no animation that plays
    /// (<see cref="Playback"/>): either would call a method or write a property of the preview's nodes, which can load a
    /// script. Every scene it holds is stripped so, the main scene, each embedded scene and each <c>_bundled</c> value
    /// (<see cref="XscnPreviewBundled"/>), and the <c>[resource]</c> section's properties as a sub-resource's are, in a scene
    /// as in a resource. Every other property stays: Godot sets each stored node property with <c>node->set</c> and is silent on one the class lacks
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
    /// The stripped scene. A reference to a removed resource, a <c>Resource()</c> value whose file is a script, or an
    /// <c>Object()</c> value whose class is a Script class or may be an AnimationMixer, in a property value, a node's <c>instance</c>, a bind or an
    /// <c>Object()</c> value's property becomes <c>null</c>; as a typed container's element, key or value type it becomes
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
        // Every scene's nodes, every sub_resource and both [resource] forms name the resources to remove before any is
        // filtered, so a reference from one scene to a script another names is nulled too.
        foreach (TscnNode node in document.Scenes.SelectMany(scene => scene.Nodes))
        {
            AddScriptReferences(node.Properties, removedExts, removedSubs);
        }

        foreach (TscnSubResource sub in document.SubResources)
        {
            AddScriptReferences(sub.Properties, removedExts, removedSubs);
        }

        AddScriptReferences(document.ResourceProperties, removedExts, removedSubs);
        AddScriptReferences(document.SceneProperties, removedExts, removedSubs);
        var removed = new RemovedResources(removedExts, removedSubs, kindOf, pathValue);
        return WithoutUnknownFields(
            document with
            {
                ExtResources = [.. document.ExtResources.Where(ext => !removedExts.Contains(ext.Id))],
                SubResources =
                [
                    .. document
                        .SubResources.Where(sub => !removedSubs.Contains(sub.Id))
                        .Select(sub =>
                            sub with
                            {
                                Properties = XscnPreviewBundled.Stilled(sub.Type, Stripped(sub.Properties, removed)),
                                Scene = sub.Scene is { } scene ? StrippedScene(scene, removed) : null,
                            }
                        ),
                ],
                ResourceProperties = XscnPreviewBundled.Stilled(document.Header.Type, Stripped(document.ResourceProperties, removed)),
                SceneProperties = Stripped(document.SceneProperties, removed),
                MainScene = StrippedScene(document.MainScene, removed),
            }
        );
    }

    // One scene with no script: each node's script removed, its values and instance nulled where they name a removed
    // resource and its animation stopped, no connection, and no tag field the model does not hold.
    private static TscnScene StrippedScene(TscnScene scene, RemovedResources removed) =>
        scene with
        {
            // The text loader parses a node's instance= as a value too, a Resource() path loading as it is parsed.
            Nodes =
            [
                .. scene
                    .Nodes.Select(Stilled)
                    .Select(node =>
                        node with
                        {
                            Properties = Stripped(node.Properties, removed),
                            Instance = node.Instance is { } instance ? Nulled(instance, removed) : null,
                            Extra = [],
                        }
                    ),
            ],
            // A connection calls any method of a node, and some built-in ones load a file, scripts included
            // (Node::_duplicate, scene/main/node.cpp), so which nodes lost a script does not say which are safe.
            Connections = [],
            Editables = [.. scene.Editables.Select(editable => editable with { Extra = [] })],
        };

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

    // The node with nothing that plays an animation. A name in node_paths makes Godot set the property to a node instead of
    // the value written (packed_scene.cpp, SceneState::instantiate), so active leaves that list too.
    private static TscnNode Stilled(TscnNode node)
    {
        Playback playback = PlaybackOf(node.Type, node.Instance is not null || node.InstancePlaceholder is not null);
        IEnumerable<TscnProperty> kept = node.Properties.Where(property => Keeps(playback, property.Name, property.Value));
        return node with
        {
            Properties = playback == Playback.Stopped ? [.. kept, new TscnProperty(ActiveProperty, new GodotBool(false))] : [.. kept],
            NodePaths = [.. node.NodePaths.Where(name => Keeps(playback, name, value: null))],
        };
    }

    // The document with no tag field the model does not hold in its header, ext_resources and sub_resources; each scene's
    // sections lose theirs as the scene is stripped. The text loader parses every tag field as a value, a Resource() path
    // loading as it is parsed (variant_parser.cpp, _parse_tag, with no Resource( hook set by resource_format_text.cpp), and
    // the model holds every field Godot reads.
    private static TscnDocument WithoutUnknownFields(TscnDocument document) =>
        document with
        {
            Header = document.Header with { Extra = [] },
            ExtResources = [.. document.ExtResources.Select(ext => ext with { Extra = [] })],
            SubResources = [.. document.SubResources.Select(sub => sub with { Extra = [] })],
        };

    /// <summary>The document with the map applied to every scene it holds: the main scene and each embedded scene.</summary>
    /// <param name="document">The document.</param>
    /// <param name="map">What each scene becomes.</param>
    /// <returns>The mapped document.</returns>
    internal static TscnDocument WithEveryScene(TscnDocument document, Func<TscnScene, TscnScene> map) =>
        document with
        {
            MainScene = map(document.MainScene),
            SubResources = [.. document.SubResources.Select(sub => sub.Scene is { } scene ? sub with { Scene = map(scene) } : sub)],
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

    // A script property that names a script. Any other value, such as the explicit null an instance or an override carries
    // to detach its scene's script (Script="{x:Null}"), attaches nothing and stays.
    private static bool IsScriptReference(TscnProperty property) =>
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

    private static ImmutableArray<TscnProperty> Stripped(ImmutableArray<TscnProperty> properties, RemovedResources removed) =>
        [.. properties.Where(property => !IsScriptReference(property)).Select(property => property with { Value = Nulled(property.Value, removed) })];

    // The value with each reference to a removed resource, each Resource() value whose file is a script, and each Object()
    // value whose class is a Script class made null, inside containers and objects too: the text loader loads a
    // Resource() value by its path as it parses it (variant_parser.cpp:1124-1176), inside an Object() value too
    // (:1011-1085), and an Object(GDScript, "script/source": …) compiles its source and runs its static initializer as it
    // is set (modules/gdscript/gdscript.cpp, GDScript::_set and reload). An Object() value that may be an AnimationMixer
    // becomes null too: a player in no tree still seeks through the stop it defers (AnimationPlayer::set_current_animation).
    private static GodotValue Nulled(GodotValue value, RemovedResources removed) =>
        value switch
        {
            GodotResourceRef reference => removed.Contains(reference) ? GodotNull.Instance : value,
            GodotPathRef reference => removed.RemovesPath(reference) ? GodotNull.Instance : value,
            ObjectValue objectValue when IsScriptClass(objectValue.ClassName) || MayBeMixer(objectValue.ClassName) => GodotNull.Instance,
            GodotArray array => new GodotArray([.. array.Items.Select(item => Nulled(item, removed))], Retyped(array.ElementType, removed)),
            GodotDictionary dictionary => new GodotDictionary(
                [.. dictionary.Entries.Select(entry => new GodotEntry(Nulled(entry.Key, removed), Nulled(entry.Value, removed)))],
                Retyped(dictionary.KeyType, removed),
                Retyped(dictionary.ValueType, removed)
            ),
            ObjectValue objectValue => XscnPreviewBundled.Stilled(
                new ObjectValue(
                    objectValue.ClassName,
                    [.. objectValue.Properties.Select(property => property with { Value = Nulled(property.Value, removed) })]
                )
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
