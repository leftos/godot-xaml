using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using GodotXaml.Core.LoadPaths;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using FileAccess = Godot.FileAccess;

namespace GodotXaml.Addon;

/// <summary>
/// Judges every text a preview's document holds by the files Godot would load for it. A <c>Shader</c>'s code loads each file
/// an <c>#include</c> names and a <c>RichTextLabel</c>'s BBCode each file a tag names, as the property is set and with the
/// file's scripts, so with scripts off a document is refused when any of its text names a file that could run code. What
/// cannot be judged for certain is refused.
/// </summary>
/// <remarks>
/// Every property value at any depth, every property name and every node name is read as both, whatever the class or the
/// property, since a value can reach a shader or a label by more ways than the text shows. A path is judged in the form
/// Godot loads it: against every folder it could be relative to, after remaps, and unstripped, since no copy stands in for a
/// file a text names. Main thread only: it calls Godot.
/// </remarks>
internal static partial class XscnPreviewStrings
{
    private const string IncludeForm = "#include";
    private const string BbcodeForm = "BBCode";

    // The most slashes a path may hold, and the most its length times its slashes may come to, to be given to Godot.
    private const int MaxSlashes = 512;
    private const long MaxPathWork = 16_777_216;

    // The properties Godot parses as code or BBCode: each turns any other value it is given into one text.
    private static readonly string[] TextProperties = ["text", "bbcode_text", "code"];

    /// <summary>Why the document cannot be previewed with scripts off, by the files its text makes Godot load.</summary>
    /// <param name="document">The document as it was given, before anything of it is stripped or loaded.</param>
    /// <param name="location">The document's path, which names it in a message and which its relative includes start from.</param>
    /// <param name="verdicts">The preview's answers for the paths judged so far.</param>
    /// <returns>Each distinct message once; none when no text names a file that could run code.</returns>
    internal static IEnumerable<string> Refusals(TscnDocument document, string location, Verdicts verdicts)
    {
        Section[] sections = [.. Sections(document)];
        var judge = new Judge(location, verdicts);
        IEnumerable<string> ofTexts = sections
            .SelectMany(JoinedRefusals)
            .Concat(sections.SelectMany(HeldTexts).Concat(NodeNames(document)).SelectMany(judge.Refusals))
            .Distinct(StringComparer.Ordinal)
            .Select(refusal => $"{location}: {refusal}");
        return IdRefusals(document, location).Concat(ofTexts);
    }

    // The text loader gives a sub-resource the path "<file>::<id>" before it sets its code, and a relative include starts
    // from that path's folder, so an id with a separator in it would choose the folder. Godot writes no such id.
    private static IEnumerable<string> IdRefusals(TscnDocument document, string location) =>
        document
            .SubResources.Select(sub => sub.Id)
            .Where(id => id.AsSpan().IndexOfAny('/', '\\', ':') >= 0)
            .Distinct(StringComparer.Ordinal)
            .Select(id =>
                $"{location} holds a sub-resource with the id \"{id}\", which Godot reads as part of a path; {XscnPreviewInstances.AllowScriptsHint}"
            );

    // A place of the document that has properties: a node, a sub-resource or the resource, with the resource's class.
    private sealed record Section(string Place, string? ResourceType, ImmutableArray<TscnProperty> Properties);

    // A text of the document, where it is and what it is there.
    private readonly record struct Held(string Place, string Home, string Text);

    private static IEnumerable<Section> Sections(TscnDocument document) =>
        [
            .. document.SubResources.Select(sub => new Section($"sub-resource {sub.Id}", sub.Type, sub.Properties)),
            new Section("the resource", document.Header.Type, document.ResourceProperties),
            .. document.Nodes.Select(node => new Section(PlaceOf(node), null, node.Properties)),
        ];

    // The node by its path from the root, the root by its name.
    private static string PlaceOf(TscnNode node) => node.Parent is null or "." ? $"node \"{node.Name}\"" : $"node \"{node.Parent}/{node.Name}\"";

    private static IEnumerable<Held> NodeNames(TscnDocument document) => document.Nodes.Select(node => new Held(PlaceOf(node), "a name", node.Name));

    private static IEnumerable<Held> HeldTexts(Section section) =>
        section.Properties.SelectMany(property =>
            XscnPreviewText
                .Texts(property.Value)
                .Select(text => new Held(section.Place, $"text in {property.Name}", text))
                .Prepend(new Held(section.Place, "a property name", property.Name))
        );

    // The section's own text properties, and those of each node its _bundled holds, whose value is no plain text.
    private static IEnumerable<string> JoinedRefusals(Section section) =>
        section
            .Properties.Where(property => IsJoined(property.Name, property.Value))
            .Select(property => JoinedRefusal(section.Place, property.Name))
            .Concat(
                XscnPreviewBundled
                    .NodeProperties(section.ResourceType, section.Properties)
                    .Where(property => IsJoined(property.Name, property.Value))
                    .Select(property => JoinedRefusal($"{section.Place}'s node {property.Node}", property.Name))
            );

    private static string JoinedRefusal(string place, string property) =>
        $"{place} has a value in {property} that Godot would join into text the preview cannot check; {XscnPreviewInstances.AllowScriptsHint}";

    private static bool IsJoined(string property, GodotValue value) =>
        TextProperties.Contains(property, StringComparer.Ordinal) && !IsPlainText(value);

    // The values whose text is their own string or has a fixed form: any other is a container, a path or a resource, whose
    // text Godot builds from parts no single string shows (a resource's starts with its resource_name).
    private static bool IsPlainText(GodotValue value) =>
        value
            is GodotString
                or GodotStringName
                or GodotNull
                or GodotBool
                or GodotInt
                or GodotFloat
                or GodotReal
                or GodotInts
                or GodotRid
                or GodotSignal
                or GodotCallable;

    // Why a path that opens a network share or a pipe is refused; null for any other path. It is judged by the text alone,
    // since asking Godot whether such a file exists opens it.
    private static string? RemoteRefusal(string path, string named)
    {
        // Windows gets the path with its backslashes turned and then simplified (FileAccessWindows::fix_path), and
        // simplify_path leaves ".." and backslashes alone before a ":/", so the path is judged in that form as well.
        string slashed = path.Replace('\\', '/');
        return IsRemote(slashed) || IsRemote(slashed.SimplifyPath())
            ? $"{named} is a network or pipe path; {XscnPreviewInstances.AllowScriptsHint}"
            : null;
    }

    private static bool IsRemote(string slashed) =>
        slashed.StartsWith("//", StringComparison.Ordinal)
        || slashed.StartsWith("pipe:", StringComparison.OrdinalIgnoreCase)
        || IsDevicePath(slashed);

    // Whether an absolute path starts with a bare word and no drive or scheme. On Windows Godot puts \\?\ before it
    // (FileAccessWindows::fix_path, drivers/windows/file_access_windows.cpp), which makes the word a device: UNC opens a
    // share, pipe a pipe. The addon's own temp folder is such a path on other systems, and the addon chose it.
    private static bool IsDevicePath(string slashed) =>
        XscnPreviewReferences.IsAbsolutePath(slashed)
        && BareFirstSegment().IsMatch(slashed)
        && !slashed.StartsWith(AddonTempFolder.Get().TrimEnd('/') + "/", StringComparison.Ordinal);

    [GeneratedRegex("^/?[A-Za-z0-9_{}?.-]+/")]
    private static partial Regex BareFirstSegment();

    // Whether Godot's path functions could take too long over the path: localize_path calls itself once per segment of an
    // absolute path and simplifies the whole path each time, and simplify_path moves every later segment for each "." or
    // ".." it takes out. A relative path with such a segment can also climb out of its folder into the project's.
    private static bool IsCostly(string path)
    {
        string slashed = path.Replace('\\', '/');
        int slashes = slashed.AsSpan().Count('/');
        return (slashes > MaxSlashes || (long)slashed.Length * slashes > MaxPathWork)
            && (XscnPreviewReferences.IsAbsolutePath(slashed) || DotSegment().IsMatch(slashed));
    }

    [GeneratedRegex(@"(?:^|/)\.\.?(?:/|\z)")]
    private static partial Regex DotSegment();

    // What a text makes Godot load that could run code, each as how it is loaded and why it is refused.
    private sealed record TextVerdict(bool TooLong, ImmutableArray<(string Form, string Why)> Loads);

    // Judges the texts of one document, each distinct text once.
    private sealed class Judge(string location, Verdicts verdicts)
    {
        // The folders a relative include can start from: a sub-resource's shader is loaded from the temp folder's file, a
        // [resource]'s has no path yet, and a shader set again after the load has the document's. They are all of them only
        // because an id that would choose another folder is refused.
        private readonly string[] includeFolders = [AddonTempFolder.Get(), "res://", location.GetBaseDir()];

        private readonly Dictionary<string, TextVerdict> judged = new(StringComparer.Ordinal);

        internal IEnumerable<string> Refusals(Held held)
        {
            if (!judged.TryGetValue(held.Text, out TextVerdict? verdict))
            {
                verdict = Judged(held.Text);
                judged.Add(held.Text, verdict);
            }

            return verdict.TooLong
                ? [$"{held.Place} has {held.Home} too long to check; {XscnPreviewInstances.AllowScriptsHint}"]
                : verdict.Loads.Select(load => $"{held.Place} has {held.Home} that makes Godot load a file by {load.Form}: {load.Why}");
        }

        private TextVerdict Judged(string text)
        {
            if (
                !GodotShaderIncludes.TryCandidates(text, out ImmutableArray<string> includes)
                || !GodotBbcodePaths.TryCandidates(text, out ImmutableArray<string> tagged)
                || includes.Any(IsCostly)
                || tagged.Any(IsCostly)
            )
            {
                return new TextVerdict(TooLong: true, []);
            }

            return new TextVerdict(TooLong: false, [.. Loads(IncludeForm, includes, IncludePaths), .. Loads(BbcodeForm, tagged, path => [path])]);
        }

        private IEnumerable<(string Form, string Why)> Loads(
            string form,
            ImmutableArray<string> candidates,
            Func<string, IEnumerable<string>> pathsOf
        ) => candidates.SelectMany(candidate => CandidateRefusals(candidate, pathsOf)).Distinct(StringComparer.Ordinal).Select(why => (form, why));

        private IEnumerable<string> CandidateRefusals(string candidate, Func<string, IEnumerable<string>> pathsOf) =>
            ChangesOnItsWay(candidate) ? [$"a path Godot reads differently from this tool; {XscnPreviewInstances.AllowScriptsHint}"]
            : RemoteRefusal(candidate, candidate) is { } remote ? [remote]
            : pathsOf(candidate).SelectMany(PathRefusals);

        // The paths an include can be loaded from: Godot simplifies the path, then joins a relative one to the folder of the
        // file that has it.
        private IEnumerable<string> IncludePaths(string candidate)
        {
            string simplified = candidate.SimplifyPath();
            return XscnPreviewReferences.IsAbsolutePath(simplified) ? [simplified] : includeFolders.Select(folder => folder.PathJoin(simplified));
        }

        // A uid nothing registers loads nothing. A path with a "::" names a resource inside a file, so that file is judged as
        // well.
        private IEnumerable<string> PathRefusals(string path)
        {
            if (RemoteRefusal(path, path) is { } remote)
            {
                return [remote];
            }

            if (XscnPreviewReferences.PlaceholderPath(path) is not { } resolved)
            {
                return [];
            }

            int inner = resolved.IndexOf("::", StringComparison.Ordinal);
            string[] files = inner < 0 ? [resolved] : [resolved[..inner], resolved];
            return files.Select(verdicts.Of).OfType<string>();
        }

        // Godot's C# API ends a string at a U+0000, replaces a lone surrogate, and drops or reads by a leading byte order mark,
        // so it would be asked about another path than the one the text names.
        private static bool ChangesOnItsWay(string candidate) =>
            candidate.StartsWith('\uFEFF') || candidate.StartsWith('\uFFFE') || candidate.Contains('\0') || HasLoneSurrogate(candidate);

        private static bool HasLoneSurrogate(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsSurrogatePair(text, i))
                {
                    i++;
                }
                else if (char.IsSurrogate(text[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>A preview's answers for the paths its documents' texts name, each path judged once.</summary>
    internal sealed class Verdicts
    {
        private readonly Dictionary<string, string?> known = new(StringComparer.Ordinal);

        /// <summary>Why a path a text names cannot be loaded with scripts off.</summary>
        /// <param name="path">The resolved path.</param>
        /// <returns>The reason, or null when the path names nothing or only files that run no code.</returns>
        internal string? Of(string path)
        {
            if (!known.TryGetValue(path, out string? refusal))
            {
                refusal = Refusal(path);
                known.Add(path, refusal);
            }

            return refusal;
        }

        // The first reason among the files Godot may load for the path. The files are walked one at a time, since the walk
        // probes the disk for the sidecar of the file it gave last: a network path among them ends it before that.
        private static string? Refusal(string path)
        {
            List<PreviewLoadedFile> files = [];
            foreach (PreviewLoadedFile file in XscnPreviewReferences.LoadedFiles(path))
            {
                if (RemoteRefusal(file.Path, Named(file, path)) is { } remote)
                {
                    return remote;
                }

                files.Add(file);
            }

            return files.Any(file => Exists(file.Path)) ? files.Select(file => FileRefusal(file, path)).FirstOrDefault(why => why is not null) : null;
        }

        private static bool Exists(string path) =>
            FileAccess.FileExists(path) || FileAccess.FileExists(path + ".import") || FileAccess.FileExists(path + ".remap");

        private static string Named(PreviewLoadedFile file, string asked) => file.Path == asked ? asked : $"{file.Path}, loaded in place of {asked}";

        // Why one file cannot be loaded as it is on disk; null when it holds nothing that runs.
        private static string? FileRefusal(PreviewLoadedFile file, string asked)
        {
            if (file.UnsafeReason is { } reason)
            {
                return $"{reason}; {XscnPreviewInstances.AllowScriptsHint}";
            }

            PreviewClassification classification = XscnPreviewReferences.ClassificationInPlace(file.Path);
            return classification.Kind == PreviewReferenceKind.Kept && !IsShaderFile(file.Path)
                ? null
                : KindRefusal(classification, Named(file, asked));
        }

        private static string KindRefusal(PreviewClassification classification, string named) =>
            classification.Kind switch
            {
                PreviewReferenceKind.Kept =>
                    $"{named} is a shader file whose own includes the preview does not read; {XscnPreviewInstances.AllowScriptsHint}",
                PreviewReferenceKind.Script => $"{named} is a script; {XscnPreviewInstances.AllowScriptsHint}",
                PreviewReferenceKind.TextScene => $"{named} is a scene the preview cannot strip in place; {XscnPreviewInstances.AllowScriptsHint}",
                PreviewReferenceKind.TextResource => $"{named} is a text resource, which may hold a script; {XscnPreviewInstances.AllowScriptsHint}",
                _ => XscnPreviewInstances.Refusal(classification, named)
                    ?? $"{named} cannot be shown to hold no script; {XscnPreviewInstances.AllowScriptsHint}",
            };

        private static bool IsShaderFile(string path) =>
            path.GetExtension() is { } extension
            && (
                extension.Equals("gdshader", StringComparison.OrdinalIgnoreCase)
                || extension.Equals("gdshaderinc", StringComparison.OrdinalIgnoreCase)
            );
    }
}
