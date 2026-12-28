using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using GodotXaml.Core.LoadPaths;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.Addon;

/// <summary>
/// Judges every text a preview's document holds by the files Godot would load for it, and every resource property by which
/// Godot opens a file itself (<c>OpenedRefusals</c>). A <c>Shader</c>'s code loads each file
/// an <c>#include</c> names and a <c>RichTextLabel</c>'s BBCode each file a tag names, as the property is set and with the
/// file's scripts, so with scripts off a document is refused when any of its text names a file that could run code. A shader
/// file, however the document names it, is read and what it includes is judged in turn (<see cref="Verdicts"/>). What
/// cannot be judged for certain is refused.
/// </summary>
/// <remarks>
/// Every property value at any depth, every property name and every node name is read as both, whatever the class or the
/// property, since a value can reach a shader or a label by more ways than the text shows. A path is judged in the form
/// Godot loads it: against every folder it could be relative to, after remaps, and unstripped, since no copy stands in for a
/// file a text names. An empty BBCode path, and a uid nothing registers, is judged as <c>res://</c>, which names no file and is safe unless a
/// <c>.remap</c> or an <c>.import</c> sidecar stands for it. Main thread only: it calls Godot.
/// </remarks>
internal static partial class XscnPreviewStrings
{
    private const string IncludeForm = "#include";
    private const string BbcodeForm = "BBCode";

    // The most slashes a path may hold, and the most its length times its slashes may come to, to be given to Godot.
    private const int MaxSlashes = 512;
    private const long MaxPathWork = 16_777_216;

    // The most characters a path that is always loaded may hold: an ext_resource's, a placeholder's or a Resource() value's.
    private const int MaxPathLength = 4096;

    // The most characters any system Godot runs on opens a path of, Windows' own limit: Linux and macOS allow fewer.
    private const int MaxOpenedLength = 32_767;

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
        Held[] texts = [.. sections.SelectMany(HeldTexts), .. NodeNames(document)];
        foreach (Held held in texts)
        {
            verdicts.Macros.Add(location, $"{location}: {held.Place}", held.Text);
        }

        var judge = new Judge(location, verdicts);
        XscnPreviewVisualShaders.Findings visualShaders = XscnPreviewVisualShaders.Of(sections);
        IEnumerable<string> ofTexts = sections
            .SelectMany(JoinedRefusals)
            .Concat(sections.SelectMany(OpenedRefusals))
            .Concat(visualShaders.Refusals)
            .Concat(texts.SelectMany(judge.Refusals))
            .Concat(visualShaders.Includes.SelectMany(judge.IncludeRefusals))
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

    // A place of the document that has properties: a node, a sub-resource or the resource, with the resource's class and
    // the sub-resource's id.
    internal sealed record Section(string Place, string? ResourceType, ImmutableArray<TscnProperty> Properties)
    {
        internal string? SubResourceId { get; init; }
    }

    // A text of the document, where it is and what it is there.
    private readonly record struct Held(string Place, string Home, string Text);

    private static IEnumerable<Section> Sections(TscnDocument document) =>
        [
            .. document.SubResources.Select(sub => new Section($"sub-resource {sub.Id}", sub.Type, sub.Properties) { SubResourceId = sub.Id }),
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

    /// <summary>
    /// Why a path that opens a network share or a pipe is refused. It is judged by the text alone, since asking Godot whether
    /// such a file exists opens it.
    /// </summary>
    /// <param name="path">The path, as Godot would be asked for it.</param>
    /// <param name="named">How the message names it.</param>
    /// <returns>The reason, or null for any other path.</returns>
    internal static string? RemoteRefusal(string path, string named)
    {
        // Godot opens the path as it is written or simplifies it first, and FileAccessWindows::fix_path turns the backslashes of
        // the one it is given. simplify_path leaves ".." and backslashes alone before a ":/", so a ".." after a drive can climb
        // out of it in the one and not in the other: the two are judged as fix_path would each.
        string[] opened = [path.Replace('\\', '/'), path.SimplifyPath().Replace('\\', '/')];
        return opened.Any(OpensRemote) ? $"{named} is a network or pipe path; {XscnPreviewInstances.AllowScriptsHint}" : null;
    }

    /// <summary>Whether a path opens a network share or a pipe, so that even asking whether it exists would.</summary>
    /// <param name="path">The path, as Godot would be asked for it.</param>
    /// <returns>True for a path to refuse unasked.</returns>
    internal static bool IsRemotePath(string path) => RemoteRefusal(path, path) is not null;

    // Whether fix_path makes a share or a pipe of the path it is given, its backslashes turned. It asks whether the path is
    // absolute, and so is joined to no folder, before it simplifies it, which can take out the ":/" that made it absolute, as in
    // "!/a:/../../UNC/host/share/x".
    private static bool OpensRemote(string slashed)
    {
        string simplified = slashed.SimplifyPath();
        return IsRemote(slashed)
            || IsRemote(simplified)
            || (XscnPreviewReferences.IsAbsolutePath(slashed) && (IsDevicePath(slashed) || IsDevicePath(simplified)));
    }

    private static bool IsRemote(string slashed) =>
        slashed.StartsWith("//", StringComparison.Ordinal) || slashed.StartsWith("pipe:", StringComparison.OrdinalIgnoreCase);

    // Whether a form of an absolute path starts with a bare word and no drive or scheme. On Windows Godot puts \\?\ before it
    // (FileAccessWindows::fix_path, drivers/windows/file_access_windows.cpp), which makes the word a device: UNC opens a
    // share, pipe a pipe. The addon's own temp folder is such a path on other systems, and the addon chose it; a path that
    // starts with that folder and climbs out of it does not lie in it.
    private static bool IsDevicePath(string slashed) =>
        BareFirstSegment().IsMatch(slashed) && !slashed.SimplifyPath().StartsWith(AddonTempFolder.Get().TrimEnd('/') + "/", StringComparison.Ordinal);

    [GeneratedRegex("^/?[A-Za-z0-9_{}?.-]+/")]
    private static partial Regex BareFirstSegment();

    /// <summary>
    /// Whether text that is always a path, not a candidate found in a text, is too long for Godot to be asked about it, or
    /// Godot's path functions could take too long over it.
    /// </summary>
    /// <param name="path">The path, as the document has it.</param>
    /// <returns>True for a path to refuse unasked.</returns>
    internal static bool IsTooLong(string path) => path.Length > MaxPathLength || IsCostly(path);

    // Whether Godot's path functions could take too long over the path: localize_path calls itself once per segment of an
    // absolute path and simplifies the whole path each time, and simplify_path moves every later segment for each "." or
    // ".." it takes out. A relative path with such a segment can also climb out of its folder into the project's.
    internal static bool IsCostly(string path)
    {
        string slashed = path.Replace('\\', '/');
        int slashes = slashed.AsSpan().Count('/');
        return (slashes > MaxSlashes || (long)slashed.Length * slashes > MaxPathWork)
            && (XscnPreviewReferences.IsAbsolutePath(slashed) || DotSegment().IsMatch(slashed));
    }

    [GeneratedRegex(@"(?:^|/)\.\.?(?:/|\z)")]
    private static partial Regex DotSegment();

    // A path a text makes Godot ask for, resolved, or why it is refused before Godot is asked about it.
    private readonly record struct Ask(string Path, string? Refusal);

    // What Godot asks for by one candidate of a text: an include's against each folder it could be relative to, a BBCode
    // path, which has no such folder (null), as it is. Given one at a time, so a caller that stops at a refusal asks Godot
    // nothing about the paths after it.
    private static IEnumerable<Ask> Asks(string candidate, string[]? folders) =>
        ChangesOnItsWay(candidate) || XscnPreviewReferences.IsUnreadableUid(candidate)
            ? [new Ask(candidate, $"a path Godot reads differently from this tool; {XscnPreviewInstances.AllowScriptsHint}")]
        : RemoteRefusal(candidate, candidate) is { } remote ? [new Ask(candidate, remote)]
        : (folders is null ? [candidate] : IncludePaths(candidate, folders)).SelectMany(PathAsks);

    // The paths an include can be loaded from: Godot simplifies the path, then joins a relative one to the folder of the
    // file that has it.
    private static IEnumerable<string> IncludePaths(string candidate, string[] folders)
    {
        string simplified = candidate.SimplifyPath();
        return XscnPreviewReferences.IsAbsolutePath(simplified) ? [simplified] : folders.Select(folder => folder.PathJoin(simplified));
    }

    // A uid nothing registers is asked about as res://: ResourceLoader::exists, which an #include calls first, makes it an
    // empty path and reads a .remap sidecar of that (resource_loader.cpp). A uid is never too long to ask about, since Godot
    // reads an id of any length. A path with a "::" names a resource inside a file, so that file is judged as well.
    private static Ask[] PathAsks(string path)
    {
        if (RemoteRefusal(path, path) is { } remote)
        {
            return [new Ask(path, remote)];
        }

        if (path.Length > MaxOpenedLength && !XscnPreviewReferences.IsUid(path) && UnopenedAsks(path) is { } instead)
        {
            return instead;
        }

        string resolved = XscnPreviewReferences.LoaderPath(path) ?? "res://";
        int inner = resolved.IndexOf("::", StringComparison.Ordinal);
        Ask whole = new(resolved, Refusal: null);
        return inner < 0 ? [whole] : [new Ask(resolved[..inner], Refusal: null), whole];
    }

    // What is asked in place of a path no system opens: nothing, or about the file before a "::". Null when the path can be
    // short enough once simplified.
    private static Ask[]? UnopenedAsks(string path)
    {
        // As simplify_path reads it, and as FileAccessWindows::fix_path does: only the first takes a ".." after a "x:\" out
        // with the part before it, and only the second one between a '\' and a ":/".
        string[] forms = [path.SimplifyPath(), path.Replace('\\', '/').SimplifyPath()];
        return forms.All(form => form.Length > MaxOpenedLength) ? [.. forms.Distinct(StringComparer.Ordinal).SelectMany(InnerFileAsks)] : null;
    }

    private static Ask[] InnerFileAsks(string simplified)
    {
        int inner = simplified.IndexOf("::", StringComparison.Ordinal);
        return inner < 0 ? [] : PathAsks(simplified[..inner]);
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

    // What a text makes Godot load that could run code, each as how it is loaded and why it is refused, and the work of
    // loading the shader files it names.
    private sealed record TextVerdict(bool TooLong, ImmutableArray<(string Form, string Why)> Loads, long Cost)
    {
        internal static readonly TextVerdict PastLimit = new(TooLong: true, [], Cost: 0);
    }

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

            return Refusals(held, verdict);
        }

        // An include of a visual shader's text, which the reading of the text by itself may have taken for a comment's.
        internal IEnumerable<string> IncludeRefusals(XscnPreviewVisualShaders.Include include)
        {
            var held = new Held(include.Place, $"text in {include.Property}", include.Path);
            return Refusals(
                held,
                IsCostly(include.Path) ? TextVerdict.PastLimit : Judged(Asks(include.Path, includeFolders).Select(ask => (IncludeForm, ask)))
            );
        }

        // Godot does the work of a text again for each place that holds it.
        private IEnumerable<string> Refusals(Held held, TextVerdict verdict)
        {
            return verdict.TooLong || (verdict.Loads.IsEmpty && !verdicts.TrySpend(verdict.Cost))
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
                return TextVerdict.PastLimit;
            }

            return Judged(
                includes
                    .SelectMany(include => Asks(include, includeFolders).Select(ask => (IncludeForm, ask)))
                    .Concat(tagged.SelectMany(path => Asks(path, folders: null).Select(ask => (BbcodeForm, ask))))
            );
        }

        // Each path is asked about only once those before it are, so none is after the preview's last.
        private TextVerdict Judged(IEnumerable<(string Form, Ask Ask)> asks)
        {
            List<(string Form, string Why)> loads = [];
            Dictionary<string, long> costs = new(StringComparer.Ordinal);
            foreach ((string form, Ask ask) in asks)
            {
                if (ask.Refusal is null && !verdicts.TryCount(ask.Path))
                {
                    return TextVerdict.PastLimit;
                }

                if (form == IncludeForm)
                {
                    verdicts.Macros.AddInclude(location, ask.Path);
                }

                Verdict verdict = ask.Refusal is { } refusal ? new Verdict(refusal, Cost: 0) : verdicts.Of(ask.Path);
                if (verdict.Refusal is { } why)
                {
                    loads.Add((form, why));
                }
                else
                {
                    costs[ask.Path] = verdict.Cost;
                }
            }

            // A shader whose code fails to preprocess drops what it included, as an include does, and loads it all twice.
            return new TextVerdict(TooLong: false, [.. loads.Distinct()], checked(2 * costs.Values.Sum()));
        }
    }
}
