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
/// built-in scene whose <c>_bundled</c> names a placeholder or cannot be read (<see cref="XscnPreviewBundled"/>), a
/// document that would make a class Godot's own runtime does not define for its place or holds an <c>Object()</c> value
/// (<see cref="XscnPreviewClasses"/>), one with a node name that a path reads as something else
/// (<see cref="XscnPreviewPaths.NameRefusals"/>), one with text that makes Godot load a file that could run code
/// (<see cref="XscnPreviewStrings"/>), and a document with text Godot would read back as other text (<see cref="XscnPreviewText"/>). A
/// <c>Resource()</c> value is loaded by its path, never a copy: one that names a script
/// is made null, and one that names a file the preview would copy or refuse is refused. A shader file, however it is named,
/// is refused when it includes a file that could run code or more than the preview can check
/// (<see cref="XscnPreviewStrings.Verdicts"/>). A referenced resource whose header type is a Script class is a script, never
/// copied, and a script ext_resource is never copied. Disposing deletes the copies. Main thread only: it calls Godot.
/// </summary>
internal sealed class XscnPreviewInstances : IDisposable
{
    /// <summary>The end of a refusal that allowing scripts lifts.</summary>
    internal static readonly string AllowScriptsHint = $"turn on {XscnPreviewScene.AllowScriptsSetting} to preview it";

    // The accepted paths of the preview being built, null while there is none.
    private static HashSet<string>? current;

    private readonly string folder = AddonTempFolder.Get();

    // Each path the judge lets load as it is on disk, in LocalizePath's form.
    private readonly HashSet<string> accepted = new(StringComparer.Ordinal);

    // The accepted paths of the preview this one was made inside of, current again once this one is disposed.
    private readonly HashSet<string>? outer = current;

    // Each scene's or resource's res:// path to its copy, written before the files it references are read, so a cycle
    // points at it.
    private readonly Dictionary<string, string> copies = new(StringComparer.Ordinal);

    // Each resolved path's classification, made once per preview: the redirect, the refusal and the strip read the same
    // answer.
    private readonly Dictionary<string, PreviewClassification> classifications = new(StringComparer.Ordinal);

    private readonly XscnPreviewStrings.Verdicts textVerdicts = new();

    private readonly List<ConversionIssue> issues = [];

    /// <summary>Makes this preview the one accepted paths are noted for, until it is disposed.</summary>
    internal XscnPreviewInstances() => current = accepted;

    /// <summary>Each referenced scene that could not be read or stripped, as an error; the preview then loads nothing.</summary>
    internal IReadOnlyList<ConversionIssue> Issues => issues;

    /// <summary>
    /// The document stripped of its scripts, each ext_resource that resolves to a scene pointed at that scene's stripped copy
    /// with no uid. A project that declares a global class whose native base is <c>ResourceFormatLoader</c>
    /// gets the document back as it was, with one issue per class:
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

        if (loaderClasses.Count > 0)
        {
            return document;
        }

        TscnDocument stripped = Judged(document, resPath);

        // Only now is every text of the preview known, and with it which defines meet.
        if (textVerdicts.Macros.Refusal() is { } refusal)
        {
            Failed(refusal.Path, refusal.Message);
        }

        return stripped;
    }

    /// <summary>Whether this preview's judge let the path load as it is on disk.</summary>
    /// <param name="path">The path, as Godot asks for it.</param>
    /// <returns>True for a path reported to <see cref="XscnPreviewReferences.ReportAccepted"/> while this preview was current.</returns>
    internal bool Accepts(string path) => accepted.Contains(ProjectSettings.LocalizePath(path));

    /// <summary>Notes a path that may load as it is on disk for the current preview; with none, does nothing.</summary>
    /// <param name="path">The path, resolved or absolute.</param>
    internal static void NoteAccepted(string path) => current?.Add(ProjectSettings.LocalizePath(path));

    // Why a project's loader class leaves nothing to preview.
    private static string LoaderClassRefusal(string className) =>
        $"{className} is a ResourceFormatLoader class, which Godot registers as a loader that a failed load hands files to; {AllowScriptsHint}";

    /// <summary>
    /// Makes the preview before this one current again and deletes every copy written; one that cannot be deleted is a
    /// warning, and the others are still deleted.
    /// </summary>
    public void Dispose()
    {
        current = outer;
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

    // The document stripped, its references pointed at stripped copies, with an issue for each thing in it that cannot be.
    private TscnDocument Judged(TscnDocument document, string location)
    {
        // Nothing of a document that fails here is kept.
        string[] refusals = WholeRefusals(document, location, textVerdicts);
        if (refusals.Length > 0)
        {
            foreach (string message in refusals)
            {
                Failed(location, message);
            }

            return new TscnDocument { Kind = document.Kind };
        }

        RefuseInlineInstances(document, location);
        RefuseBundledPlaceholders(document, location);

        // The editor stops Godot making placeholder nodes (editor_node.cpp) and loads each placeholder's scene as a real
        // instance, so a placeholder is pointed at that scene's stripped copy too (packed_scene.cpp). The ext_resources are
        // redirected first, so a copy is written before a placeholder that names it can reach it.
        TscnDocument redirected = document with
        {
            ExtResources = [.. document.ExtResources.Select(Redirected)],
            Nodes = [.. document.Nodes.Select(RedirectedPlaceholder)],
        };
        TscnDocument stripped = XscnPreviewScene.WithoutScripts(redirected, KindOf, RefusePathValue);

        // The strip nulls each reference to a script it removes, which can leave a _bundled no longer readable, so the
        // stripped values are judged again.
        RefuseBundledPlaceholders(stripped, location);
        return stripped;
    }

    /// <summary>
    /// Why nothing of the document can be stripped, copied or built, from the first judge that refuses it: each later one
    /// relies on what those before it let through.
    /// </summary>
    /// <param name="document">The document, its ext_resource paths resource paths.</param>
    /// <param name="location">The document's path, which names it in a message.</param>
    /// <param name="verdicts">The preview's answers for the paths judged so far.</param>
    /// <returns>The messages; none when it can be.</returns>
    internal static string[] WholeRefusals(TscnDocument document, string location, XscnPreviewStrings.Verdicts verdicts)
    {
        // First, since every later judgement is of the document's text.
        if (XscnPreviewText.ReadsDifferently(document))
        {
            return [$"{location} holds text Godot reads differently from this tool, which the preview cannot check"];
        }

        // Before any path is asked about: Godot's own path functions could exhaust the stack or the time on a hostile one.
        if (NamedPaths(document, XscnPreviewText.References(document)).Any(XscnPreviewStrings.IsTooLong))
        {
            return [LongPathRefusal(location)];
        }

        if (NamedPaths(document, XscnPreviewText.ReferencePaths(document)).Any(XscnPreviewReferences.IsUnreadableUid))
        {
            return [$"{location} names a path Godot reads differently from this tool, which the preview cannot check"];
        }

        // Before anything reads further, so no Object() value but a node's instance= is left to judge or strip.
        string[] named = [.. XscnPreviewClasses.Refusals(document, location), .. XscnPreviewPaths.NameRefusals(document, location)];
        return named.Length > 0 ? named : [.. XscnPreviewStrings.Refusals(document, location, verdicts)];
    }

    /// <summary>The refusal of a document that names a path Godot could take too long over.</summary>
    /// <param name="location">The document's path.</param>
    /// <returns>The message.</returns>
    internal static string LongPathRefusal(string location) => $"{location} names a path too long to check; {AllowScriptsHint}";

    // Every path the document has the preview resolve: its ext_resources', its placeholders' and, as given, those its
    // Resource() values name.
    private static IEnumerable<string> NamedPaths(TscnDocument document, IEnumerable<string> references) =>
        document
            .ExtResources.Select(ext => ext.Path)
            .Concat(document.Nodes.Select(node => node.InstancePlaceholder).OfType<string>())
            .Concat(references);

    // A node whose instance= is anything but an ExtResource instances what the value builds as written (packed_scene.cpp,
    // SceneState instantiate): a SubResource's built-in scene, or an Object(PackedScene, ...) whose _bundled the text loader
    // sets as it parses the value (variant_parser.cpp), which no copy can stand in for, so the document is refused. Only a
    // hand-written .tscn holds one: the saver writes every instance as an ext_resource. Nodes refused for the same reason
    // give one issue between them.
    private void RefuseInlineInstances(TscnDocument document, string location)
    {
        IEnumerable<string> messages = document
            .Nodes.Select(node => node.Instance)
            .OfType<GodotValue>()
            .Where(instance => instance is not GodotResourceRef { Kind: GodotRefKind.External })
            .Select(instance =>
                instance is GodotResourceRef
                    ? $"{location} instances a built-in scene directly (instance=SubResource), which the preview cannot strip"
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

    // A built-in scene's placeholder names its scene by a String no copy can stand in for (XscnPreviewBundled). A message
    // already given for this document is not given again when the strip has made another value unreadable too.
    private void RefuseBundledPlaceholders(TscnDocument document, string location)
    {
        foreach (string message in XscnPreviewBundled.Refusals(document, location))
        {
            FailedOnce(location, message);
        }
    }

    // A file kept as it is on disk loads whatever it includes, or a remap's target in its place does, so it is judged as a
    // path a text names is. A file named more than once gives one issue.
    private void RefuseKept(string resolved)
    {
        if (textVerdicts.KeptRefusal(resolved) is { } refusal)
        {
            FailedOnce(resolved, refusal);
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
    // a copy: a script is made null by the strip, a kept file stays unless it includes a file that could run code, and any
    // other kind is refused, with its own reason when it has one.
    private void RefusePathValue(string resolved, PreviewReferenceKind kind)
    {
        if (kind == PreviewReferenceKind.Kept)
        {
            RefuseKept(resolved);
        }
        else if (kind != PreviewReferenceKind.Script)
        {
            Failed(
                resolved,
                Refusal(kind, resolved, declaredType: null)
                    ?? $"{resolved} is referenced by a Resource() value, which the preview cannot redirect to a stripped copy"
            );
        }
    }

    // A text scene or text resource is pointed at its stripped copy, the uid dropped since a registered uid wins over the
    // path in the text loader (resource_format_text.cpp:491-507); a file that cannot be stripped, and a kept one that
    // includes a file that could run code, is an issue. Scripts are left to the strip.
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

        if (kind == PreviewReferenceKind.Kept)
        {
            RefuseKept(resolved);
        }
        else if (Refusal(kind, resolved, ext.Type) is { } message)
        {
            Failed(resolved, message);
        }

        return ext;
    }

    // A placeholder's scene is loaded when the document is instantiated, so it is copied stripped and the placeholder
    // points at the copy, as an ext_resource does. A placeholder's path cannot be removed as a script ext_resource can, so
    // a scene that cannot be stripped is refused, the node staying as written like every other failed node. A uid nothing
    // registers loads nothing, so the node stays as written with no issue, and so does one whose file is not there.
    private TscnNode RedirectedPlaceholder(TscnNode node)
    {
        if (node.InstancePlaceholder is not { } placeholder || XscnPreviewReferences.LoaderPath(placeholder) is not { } resolved)
        {
            return node;
        }

        // Before anything asks the disk about it: a share can answer that it has no such file, then give Godot a scene.
        if (XscnPreviewStrings.RemoteRefusal(resolved, resolved) is { } remote)
        {
            Failed(resolved, remote);
            return node;
        }

        PreviewReferenceKind kind = XscnPreviewReferences.PlaceholderKind(resolved, KindOf);
        return kind switch
        {
            PreviewReferenceKind.TextScene => RedirectToCopy(node, resolved),
            PreviewReferenceKind.Kept => KeptPlaceholder(node, resolved),
            _ => RefusedPlaceholder(node, resolved, kind),
        };
    }

    // The node left as written, its file judged as a kept ext_resource's is: a file that is not there can still have a sidecar.
    private TscnNode KeptPlaceholder(TscnNode node, string resolved)
    {
        RefuseKept(resolved);
        return node;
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
            PreviewReferenceKind.UnknownClass => UnknownClassRefusal(resolved, declaredType),
            _ when Classified(resolved) is { ImportTarget: not null } imported && imported.Kind == kind => Refusal(imported, resolved),
            _ => Refusal(new PreviewClassification(kind), resolved),
        };

    /// <summary>The refusal of a file declared as a class nothing here knows.</summary>
    /// <param name="resolved">How the message names the file.</param>
    /// <param name="declaredType">The class.</param>
    /// <returns>The message.</returns>
    internal static string UnknownClassRefusal(string resolved, string? declaredType) =>
        $"{resolved} is declared as {declaredType}, a class neither Godot nor the addon's metadata knows, so it may be a script; {AllowScriptsHint}";

    /// <summary>Why a file of the classification cannot be loaded with scripts off, as it is on disk.</summary>
    /// <param name="classification">The file's classification; a file the importer loads is named, as a remap target is.</param>
    /// <param name="resolved">How the message names the file.</param>
    /// <returns>The reason, or null for a kind each caller words itself: a kept file, a script and a text file.</returns>
    internal static string? Refusal(PreviewClassification classification, string resolved) =>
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
        File.WriteAllText(copy, TscnWriter.Write(Judged(localized, resPath)));
        XscnPreviewReferences.ReportAccepted(copy);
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

    // An issue not given yet.
    private void FailedOnce(string location, string message)
    {
        if (!issues.Any(issue => issue.Location == location && issue.Message == message))
        {
            Failed(location, message);
        }
    }

    private TscnDocument? Failed(string resPath, string message)
    {
        issues.Add(new ConversionIssue(ConversionCodes.InstanceNotStripped, ConversionSeverity.Error, message, resPath));
        return null;
    }
}
