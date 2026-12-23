using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;
using FileAccess = Godot.FileAccess;
using ObjectValue = GodotXaml.Core.Values.GodotObject;

namespace GodotXaml.Addon;

/// <summary>
/// Strips a preview's document and every text scene and text resource file it references, at any depth: each is read from
/// its file, stripped as the previewed text is (<see cref="XscnPreviewScene.WithoutScripts(TscnDocument)"/>), and written to
/// the addon's temp folder, and the ext_resource that names it points at that copy. Godot would otherwise load a referenced
/// file from disk with its scripts. A node's <c>instance_placeholder</c>, whose scene the editor's instantiation loads as an
/// instance, is pointed at that scene's stripped copy too, and a placeholder whose scene cannot be stripped is refused, as is a
/// built-in scene whose <c>_bundled</c> names a placeholder or cannot be read (<see cref="XscnPreviewBundled"/>), and a
/// document with text Godot would read back as other text (<see cref="XscnPreviewText"/>). A
/// <c>Resource()</c> value is loaded by its path, never a copy: one that names a script
/// is made null, and one that names a file the preview would copy or refuse is refused. A referenced resource whose header
/// type is a Script class is a script, never copied, and a script ext_resource is never copied. Disposing deletes the copies. Main
/// thread only: it calls Godot.
/// </summary>
internal sealed class XscnPreviewInstances : IDisposable
{
    private static readonly string AllowScriptsHint = $"turn on {XscnPreviewScene.AllowScriptsSetting} to preview it";

    private readonly string folder = AddonTempFolder.Get();

    // Each scene's or resource's res:// path to its copy, written before the files it references are read, so a cycle
    // points at it.
    private readonly Dictionary<string, string> copies = new(StringComparer.Ordinal);

    // Each resolved path's classification, made once per preview: the redirect, the refusal and the strip read the same
    // answer.
    private readonly Dictionary<string, PreviewClassification> classifications = new(StringComparer.Ordinal);

    // Each copied scene's res:// path to the paths, from its root, of its nodes that lost their script.
    private readonly Dictionary<string, HashSet<string>> lostScripts = new(StringComparer.Ordinal);

    private readonly List<ConversionIssue> issues = [];

    /// <summary>Each referenced scene that could not be read or stripped, as an error; the preview then loads nothing.</summary>
    internal IReadOnlyList<ConversionIssue> Issues => issues;

    /// <summary>
    /// The document stripped of its scripts, each ext_resource that resolves to a scene pointed at that scene's stripped copy
    /// with no uid, and no connection from or to an instanced node that lost its script. A project that declares a global
    /// class whose native base is <c>ResourceFormatLoader</c> gets the document back as it was, with one issue per class:
    /// nothing is read, classified or copied.
    /// </summary>
    /// <param name="document">A converted scene whose ext_resource paths are resource paths.</param>
    /// <param name="resPath">The document's <c>res://</c> path, which an issue about the document itself names.</param>
    /// <returns>The document to load; when <see cref="Issues"/> is not empty, one that must not be loaded.</returns>
    internal TscnDocument Stripped(TscnDocument document, string resPath)
    {
        // Godot registers a global class whose native base is ResourceFormatLoader as a loader, and a built-in loader that
        // fails on a file hands that file on to them (resource_loader.cpp, add_custom_loaders), which runs the class's
        // script: with scripts off such a project gets no preview.
        IReadOnlyList<(string Class, string Path)> loaderClasses = XscnPreviewReferences.ProjectLoaderClasses();
        foreach ((string className, string path) in loaderClasses)
        {
            Failed(path, LoaderClassRefusal(className));
        }

        return loaderClasses.Count > 0 ? document : Stripped(document, resPath, out _);
    }

    // Why a project's loader class leaves nothing to preview.
    private static string LoaderClassRefusal(string className) =>
        $"{className} is a ResourceFormatLoader class, which Godot registers as a loader that a failed load hands files to; {AllowScriptsHint}";

    /// <summary>Deletes every copy written; one that cannot be deleted is a warning, and the others are still deleted.</summary>
    public void Dispose()
    {
        foreach (string copy in copies.Values)
        {
            try
            {
                File.Delete(copy);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                GD.PushWarning($"godot-xaml: could not remove the preview's temp scene {copy}: {exception.Message}");
            }
        }

        copies.Clear();
    }

    private TscnDocument Stripped(TscnDocument document, string location, out HashSet<string> lost)
    {
        // First, since every later judgement is of the document's text; nothing of a document that fails is kept.
        if (XscnPreviewText.ReadsDifferently(document))
        {
            Failed(location, $"{location} holds text Godot reads differently from this tool, which the preview cannot check");
            lost = [];
            return new TscnDocument { Kind = document.Kind };
        }

        RefuseInlineInstances(document, location);
        RefuseBundledSceneProperties(document, location);
        RefuseBundledPlaceholders(document, location);

        // The editor stops Godot making placeholder nodes (editor_node.cpp) and loads each placeholder's scene as a real
        // instance, so a placeholder is pointed at that scene's stripped copy too (packed_scene.cpp), in every scene the
        // document holds. The ext_resources are redirected first, so a copy is written before a placeholder that names it
        // can reach it.
        TscnDocument redirected = XscnPreviewScene.WithEveryScene(
            document with
            {
                ExtResources = [.. document.ExtResources.Select(Redirected)],
            },
            scene => scene with { Nodes = [.. scene.Nodes.Select(RedirectedPlaceholder)] }
        );
        HashSet<string> instanced = LostUnderInstances(document, document.MainScene);

        // An embedded scene is not part of an instance tree, so its own lost nodes only drop its own connections.
        var embedded = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (TscnSubResource sub in document.SubResources)
        {
            if (sub.Scene is { } scene)
            {
                embedded[sub.Id] = LostUnderInstances(document, scene);
            }
        }

        lost = [.. instanced, .. XscnPreviewScene.ScriptedNodePaths(document)];
        return XscnPreviewScene.WithoutScripts(redirected, instanced, embedded, KindOf, RefusePathValue);
    }

    // A node whose instance= is anything but an ExtResource instances what the value builds as written (packed_scene.cpp,
    // SceneState instantiate): a SubResource's embedded scene, or an Object(PackedScene, ...) whose _bundled the text loader
    // sets as it parses the value (variant_parser.cpp), which no copy can stand in for, so the document is refused. Only a
    // hand-written .tscn holds one: the saver writes every instance as an ext_resource. Nodes refused for the same reason
    // give one issue between them.
    private void RefuseInlineInstances(TscnDocument document, string location)
    {
        IEnumerable<string> messages = document
            .Scenes.SelectMany(scene => scene.Nodes)
            .Select(node => node.Instance)
            .OfType<GodotValue>()
            .Where(instance => instance is not GodotResourceRef { Kind: GodotRefKind.External })
            .Select(instance =>
                instance is GodotResourceRef
                    ? $"{location} instances an embedded scene directly (instance=SubResource), which the preview cannot strip"
                    : $"{location} instances a scene given inline (instance={ValueKind(instance)}), which the preview cannot strip"
            )
            .Distinct(StringComparer.Ordinal);
        foreach (string message in messages)
        {
            Failed(location, message);
        }
    }

    // How an inline instance= value is named in its refusal.
    private static string ValueKind(GodotValue value) =>
        value switch
        {
            ObjectValue objectValue => $"Object({objectValue.ClassName})",
            GodotPathRef => "Resource()",
            GodotString => "a string",
            GodotNull => "null",
            _ => KindName(value),
        };

    // Any other value by its kind, in lower case with its article.
    private static string KindName(GodotValue value) =>
        IsVector(value)
            ? "a vector"
            : value switch
            {
                GodotInt => "an int",
                GodotFloat => "a float",
                GodotBool => "a bool",
                GodotArray => "an array",
                GodotDictionary => "a dictionary",
                _ => "a value",
            };

    private static bool IsVector(GodotValue value) =>
        value
            is GodotReal { Kind: GodotRealKind.Vector2 or GodotRealKind.Vector3 or GodotRealKind.Vector4 }
                or GodotInts { Kind: GodotIntKind.Vector2I or GodotIntKind.Vector3I or GodotIntKind.Vector4I };

    // A _bundled value in the scene's own properties is set on the PackedScene before its [node] sections are read
    // (resource_format_text.cpp, the [resource] tag; packed_scene.cpp, _set_bundled_scene), and instancing it loads its
    // instances and placeholders as written, which the strip never opens. The saver never writes it there.
    private void RefuseBundledSceneProperties(TscnDocument document, string location)
    {
        if (document.SceneProperties.Any(property => string.Equals(property.Name, "_bundled", StringComparison.Ordinal)))
        {
            Failed(location, $"{location} holds _bundled in the scene's own properties, which the preview cannot strip");
        }
    }

    // A built-in scene's placeholder names its scene by a String no copy can stand in for (XscnPreviewBundled).
    private void RefuseBundledPlaceholders(TscnDocument document, string location)
    {
        foreach (string message in XscnPreviewBundled.Refusals(document, location))
        {
            Failed(location, message);
        }
    }

    private PreviewReferenceKind KindOf(string resolved) => Classified(resolved).Kind;

    private PreviewClassification Classified(string resolved)
    {
        if (!classifications.TryGetValue(resolved, out PreviewClassification? classification))
        {
            classification = XscnPreviewReferences.Classification(resolved);
            classifications[resolved] = classification;
        }

        return classification;
    }

    // A Resource() value is loaded by its path as the text parses it (variant_parser.cpp:1124-1176), so it cannot point at
    // a copy: a script is made null by the strip, a kept file stays, and any other kind is refused, with its own reason
    // when it has one.
    private void RefusePathValue(string resolved, PreviewReferenceKind kind)
    {
        if (kind is not (PreviewReferenceKind.Script or PreviewReferenceKind.Kept))
        {
            Failed(
                resolved,
                Refusal(kind, resolved, declaredType: null)
                    ?? $"{resolved} is referenced by a Resource() value, which the preview cannot redirect to a stripped copy"
            );
        }
    }

    // The paths, from the scene's own root, of the nodes in its instanced scenes that lost their script; the document gives
    // the ext_resources the instances name. An instance that detaches its scene's script itself keeps its connections, as
    // it would with scripts allowed. A placeholder's scene is loaded as an instance is, so its nodes join the same way.
    private HashSet<string> LostUnderInstances(TscnDocument document, TscnScene scene)
    {
        var lost = new HashSet<string>(StringComparer.Ordinal);
        foreach (TscnNode node in scene.Nodes)
        {
            if (InstancedScenePath(document, node) is not { } path || !lostScripts.TryGetValue(path, out HashSet<string>? inside))
            {
                continue;
            }

            string at = XscnPreviewScene.NodePath(node);
            bool detached = XscnPreviewScene.DetachesScript(node);
            lost.UnionWith(inside.Where(path => !(detached && path == ".")).Select(path => Joined(at, path)));
        }

        return lost;
    }

    // The path of the scene the node loads: the ext_resource its instance names, or the scene its placeholder loads
    // (_validate_local_path, resource_loader.cpp, resolves the placeholder's path as a load's). A placeholder whose uid is
    // unregistered names no path, and Godot loads nothing for it.
    private static string? InstancedScenePath(TscnDocument document, TscnNode node)
    {
        if (node.Instance is GodotResourceRef { Kind: GodotRefKind.External } reference)
        {
            return document.ExtResources.FirstOrDefault(ext => ext.Id == reference.Id) is { } ext ? XscnPreviewReferences.ResolvedPath(ext) : null;
        }

        return node.InstancePlaceholder is { } placeholder ? XscnPreviewReferences.PlaceholderPath(placeholder) : null;
    }

    private static string Joined(string at, string path) =>
        at == "." ? path
        : path == "." ? at
        : XscnPreviewScene.Simplified(at + "/" + path);

    // A text scene or text resource is pointed at its stripped copy, the uid dropped since a registered uid wins over the
    // path in the text loader (resource_format_text.cpp:491-507); a file that cannot be stripped is an issue. Scripts are
    // left to the strip.
    private TscnExtResource Redirected(TscnExtResource ext)
    {
        // A script by its declared type is the strip's to remove, never copied.
        if (XscnPreviewScene.IsScriptClass(ext.Type))
        {
            return ext;
        }

        string resolved = XscnPreviewReferences.ResolvedPath(ext);
        PreviewReferenceKind kind = XscnPreviewReferences.Classify(ext, KindOf);
        if (kind is PreviewReferenceKind.TextScene or PreviewReferenceKind.TextResource)
        {
            return StrippedCopy(resolved, kind) is { } copy ? ext with { Path = copy, Uid = null } : ext;
        }

        if (Refusal(kind, resolved, ext.Type) is { } message)
        {
            Failed(resolved, message);
        }

        return ext;
    }

    // A placeholder's scene is loaded when the document is instantiated, so it is copied stripped and the placeholder
    // points at the copy, as an ext_resource does. A placeholder's path cannot be removed as a script ext_resource can, so
    // a scene that cannot be stripped is refused, the node staying as written like every other failed node. A uid nothing
    // registers loads nothing, so the node stays as written with no issue.
    private TscnNode RedirectedPlaceholder(TscnNode node)
    {
        if (node.InstancePlaceholder is not { } placeholder || XscnPreviewReferences.PlaceholderPath(placeholder) is not { } resolved)
        {
            return node;
        }

        PreviewReferenceKind kind = XscnPreviewReferences.PlaceholderKind(resolved, KindOf);
        return kind switch
        {
            PreviewReferenceKind.TextScene => RedirectToCopy(node, resolved),
            PreviewReferenceKind.Kept => node,
            _ => RefusedPlaceholder(node, resolved, kind),
        };
    }

    // The node pointed at its placeholder's scene's stripped copy. A copy that cannot be made is refused here instead: the
    // placeholder's path cannot be removed, so it never falls back to the file as written.
    private TscnNode RedirectToCopy(TscnNode node, string resolved)
    {
        if (StrippedCopy(resolved, PreviewReferenceKind.TextScene) is { } copy)
        {
            return node with { InstancePlaceholder = copy };
        }

        // The read reclassifies a file that is itself a script as one, and adds its own issue for a file it cannot read.
        PreviewReferenceKind kind = KindOf(resolved);
        if (kind == PreviewReferenceKind.Script)
        {
            Failed(resolved, PlaceholderRefusal(resolved, kind));
        }
        else if (!issues.Any(issue => issue.Location == resolved))
        {
            Failed(resolved, $"{resolved} is named by an instance placeholder, which the preview cannot strip of scripts; {AllowScriptsHint}");
        }

        return node;
    }

    // The node left as written, with the issue that says why its placeholder's scene cannot be previewed.
    private TscnNode RefusedPlaceholder(TscnNode node, string resolved, PreviewReferenceKind kind)
    {
        Failed(resolved, PlaceholderRefusal(resolved, kind));
        return node;
    }

    // Why a placeholder's scene cannot be previewed with scripts off: a script and a text resource get their own wording,
    // since a placeholder cannot remove their path as it removes a script ext_resource, and every other kind reaching here
    // has a file refusal.
    private string PlaceholderRefusal(string resolved, PreviewReferenceKind kind) =>
        kind switch
        {
            PreviewReferenceKind.Script => $"{resolved} is a script that an instance placeholder would load; {AllowScriptsHint}",
            PreviewReferenceKind.TextResource =>
                $"{resolved} is a text resource that an instance placeholder would load as a scene; {AllowScriptsHint}",
            _ => Refusal(kind, resolved, declaredType: null)
                ?? throw new InvalidOperationException($"No refusal is worded for the {kind} placeholder kind"),
        };

    // Why a referenced file of this kind cannot be previewed with scripts off, or null when it can; the file's own
    // classification names a remap's target and a sidecar's reason, and the declared type names the class.
    private string? Refusal(PreviewReferenceKind kind, string resolved, string? declaredType) =>
        kind switch
        {
            PreviewReferenceKind.Remapped or PreviewReferenceKind.UnsafeSidecar => Refusal(Classified(resolved), resolved),
            PreviewReferenceKind.UnknownClass => $"{resolved} is declared as {declaredType}, a class neither Godot nor the addon's metadata "
                + $"knows, so it may be a script; {AllowScriptsHint}",
            _ when Classified(resolved) is { ImportTarget: not null } imported && imported.Kind == kind => Refusal(imported, resolved),
            _ => Refusal(new PreviewClassification(kind), resolved),
        };

    // A refusal of a file the importer loads names that file, as a remap target's does.
    private static string? Refusal(PreviewClassification classification, string resolved) =>
        classification is { ImportTarget: { } target, ImportTargetClassification: { } inner }
            ? $"{resolved} is imported to {target}: {Refusal(inner, target)}"
            : KindRefusal(classification, resolved);

    private static string? KindRefusal(PreviewClassification classification, string resolved) =>
        classification.Kind switch
        {
            PreviewReferenceKind.BinaryScene => $"{resolved}: a binary scene cannot be previewed with scripts off",
            PreviewReferenceKind.OtherScene => $"{resolved} is not a text scene",
            PreviewReferenceKind.UnknownBinary => $"{resolved}: the binary resource's class cannot be read, so it may hold a scene",
            PreviewReferenceKind.ImportedScene => $"{resolved}: an imported scene cannot be previewed with scripts off; allow scripts to preview it",
            PreviewReferenceKind.BinaryResource => $"{resolved} is a binary resource, which the preview cannot strip of scripts; "
                + $"save it as .tres or turn on {XscnPreviewScene.AllowScriptsSetting}",
            PreviewReferenceKind.NativeLibrary => $"{resolved} is a GDExtension library, which loading opens as native code; {AllowScriptsHint}",
            PreviewReferenceKind.UnknownExtension =>
                $"{resolved} has an extension no Godot loader claims, so a project loader script could run on load; {AllowScriptsHint}",
            PreviewReferenceKind.UnsafeSidecar => $"{classification.Reason}; {AllowScriptsHint}",
            PreviewReferenceKind.Remapped when classification is { RemapTarget: { } target, RemapTargetClassification: { } inner } =>
                $"{resolved} is remapped to {target}, which could carry a script: {RemapTargetRefusal(inner, target)}",
            _ => null,
        };

    // Why the file a remap may load cannot be loaded in the original's place.
    private static string RemapTargetRefusal(PreviewClassification target, string path) =>
        target.Kind switch
        {
            PreviewReferenceKind.Script => $"{path} is a script; {AllowScriptsHint}",
            PreviewReferenceKind.TextScene or PreviewReferenceKind.TextResource =>
                $"{path} is a text file the preview cannot strip in place; {AllowScriptsHint}",
            _ => Refusal(target, path) ?? $"{path} cannot be shown to hold no script; {AllowScriptsHint}",
        };

    // The stripped copy's absolute path, written once per file; null, with an issue, when the file cannot be read, and null
    // with no issue when the file is a resource whose type is a Script class, which then reads as a script.
    private string? StrippedCopy(string resPath, PreviewReferenceKind kind)
    {
        if (copies.TryGetValue(resPath, out string? existing))
        {
            return existing;
        }

        // The copy is named by what it holds, since the ext_resource's type hint picks the loader by the extension: .tres
        // for any type but PackedScene, .tscn for a PackedScene (resource_format_text.cpp:1478-1492).
        TscnDocument? document = Read(resPath, kind);

        // A resource that is itself a script (a GDScript saved as .tres) is a script: no copy, and the strip removes every
        // reference to it, since the path's one answer now says so.
        if (document is { Kind: TscnKind.Resource, Header.Type: { } type } && XscnPreviewScene.IsScriptClass(type))
        {
            classifications[resPath] = new PreviewClassification(PreviewReferenceKind.Script);
            return null;
        }

        string extension = document?.Kind == TscnKind.Resource ? "tres" : "tscn";
        string copy = Path.Combine(folder, $"{Guid.NewGuid():N}.{extension}").Replace('\\', '/');
        copies[resPath] = copy;
        if (document is null)
        {
            return null;
        }

        // Its paths are made resource paths against its own path first, as a load of it does, since the copy is read from
        // the temp folder (resource_format_text.cpp:509-512).
        TscnDocument localized = document with
        {
            Header = document.Header with { Uid = null },
            ExtResources = [.. document.ExtResources.Select(ext => ext with { Path = XscnLoading.Localized(resPath, ext.Path) })],
        };
        File.WriteAllText(copy, TscnWriter.Write(Stripped(localized, resPath, out HashSet<string> lost)));
        lostScripts[resPath] = lost;
        return copy;
    }

    // The text scene or resource converted to the text loader's form, or null after adding the issue that says why not.
    private TscnDocument? Read(string resPath, PreviewReferenceKind kind)
    {
        string noun = kind == PreviewReferenceKind.TextResource ? "resource" : "scene";

        // Godot's FileAccess reads a file a mounted pack holds, as the addon's loader does.
        string text = FileAccess.GetFileAsString(resPath);
        Error openError = FileAccess.GetOpenError();
        if (openError != Error.Ok)
        {
            return Failed(resPath, $"{resPath}: the {noun} cannot be read: {openError}");
        }

        return XscnLoading.IsScene(resPath) ? FromXscn(resPath, text, XscnDocumentKind.Scene, noun)
            : XscnLoading.IsResource(resPath) ? FromXscn(resPath, text, XscnDocumentKind.Resource, noun)
            : FromTscn(resPath, text, noun);
    }

    private TscnDocument? FromXscn(string resPath, string text, XscnDocumentKind documentKind, string noun)
    {
        XscnParseResult parsed = XscnParser.Parse(text, documentKind, XscnMetadata.For(XscnMarker.Read(text), resPath));
        if (parsed.Diagnostics.FirstOrDefault(d => d.Severity == XscnSeverity.Error) is { } parseError)
        {
            return Failed(resPath, $"{resPath}: the {noun} does not parse: {parseError.Code}: {parseError.Message}");
        }

        ConversionResult<TscnDocument> result = XscnLoading.ToTscn(parsed.Document, resPath);
        if (result.Issues.FirstOrDefault(issue => issue.Severity == ConversionSeverity.Error) is { } conversionError)
        {
            return Failed(resPath, $"{resPath}: the {noun} does not convert: {conversionError.Code}: {conversionError.Message}");
        }

        return result.Document;
    }

    private TscnDocument? FromTscn(string resPath, string text, string noun)
    {
        try
        {
            return TscnReader.Read(text);
        }
        catch (TscnParseException exception)
        {
            return Failed(resPath, $"{resPath}: the {noun} does not parse: {exception.Message}");
        }
    }

    private TscnDocument? Failed(string resPath, string message)
    {
        issues.Add(new ConversionIssue(ConversionCodes.InstanceNotStripped, ConversionSeverity.Error, message, resPath));
        return null;
    }
}
