using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Projects;
using GodotXaml.Core.Xscn;
using GodotXaml.LanguageServer.Protocol;
using XmlConvert = System.Xml.XmlConvert;

namespace GodotXaml.LanguageServer;

/// <summary>
/// The files and folders of the document's Godot project a <c>res://</c> path takes: the entries of the typed folder, read
/// from disk on each request. Hidden entries, <c>.uid</c> and <c>.import</c> files and a folder holding a
/// <c>.gdignore</c> are left out. A document outside any project, a path that is no plain folder path and a folder that is
/// not there or cannot be read get none. A scene prefix's tags are read from its folder the same way.
/// </summary>
/// <param name="scope">The document.</param>
internal sealed class PathCompletions(CompletionScope scope)
{
    /// <summary>What a path under the project's root starts with.</summary>
    public const string Scheme = "res://";

    /// <summary>The entries of the folder a value names up to the cursor, over the value's segment at the cursor.</summary>
    /// <param name="value">The value's text on the cursor's line, which starts with <see cref="Scheme"/>.</param>
    /// <param name="offset">The cursor's offset, in the value and after its <see cref="Scheme"/>.</param>
    /// <returns>The entries and the segment, or null where the path names no folder of the project.</returns>
    public ValueCandidates? Entries(TextSpan value, int offset)
    {
        string text = scope.Text;
        if (text.IndexOf('\\', value.Start, offset - value.Start) >= 0)
        {
            return null;
        }

        int start = text.LastIndexOf('/', offset - 1) + 1;
        if (Read(XmlText.DecodeAttribute(text[value.Start..start])) is not { } entries)
        {
            return null;
        }

        bool terminated = IsTerminated(value);
        int end = SegmentEnd(value, offset, terminated);

        // The slash of a path that goes on stays in the text, so a folder's own would double it. In an unterminated value the
        // slash of "/>" is the tag's.
        bool goesOn = end < value.End && text[end] == '/' && (terminated || !text.AsSpan(end).StartsWith("/>"));
        string folderEnd = goesOn ? "" : "/";
        return new ValueCandidates(new TextSpan(start, end - start), entries.Select(e => Candidate(e, folderEnd)));
    }

    private int SegmentEnd(TextSpan value, int offset, bool terminated)
    {
        int end = offset;
        while (end < value.End && !EndsSegment(scope.Text[end], terminated))
        {
            end++;
        }

        return end;
    }

    // Whether the value's closing quote is its own. While it is not typed yet, the value runs on to the line's end or to the
    // quote that opens the next attribute's value, so its text ends in whitespace, a name and '='.
    private bool IsTerminated(TextSpan value)
    {
        string text = scope.Text;
        if (value.End >= text.Length || text[value.End] != text[value.Start - 1])
        {
            return false;
        }

        // The value starts with the scheme, whose slashes are no name characters, so the scan stops inside it.
        int equals = value.End - 1;
        int name = equals;
        while (IsNameCharacter(text[name - 1]))
        {
            name--;
        }

        bool endsInAttribute = text[equals] == '=' && name < equals && char.IsWhiteSpace(text[name - 1]);
        return !endsInAttribute;
    }

    private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c is '_' or ':' or '.' or '-';

    // A path may hold spaces, so only an unterminated value, which holds the rest of the tag, ends a segment at one.
    private static bool EndsSegment(char c, bool terminated) => c == '/' || (!terminated && (char.IsWhiteSpace(c) || c is '>' or '<'));

    /// <summary>
    /// The tags of the scenes directly in a scene prefix's folder: each <c>.xscn</c>, and a <c>.tscn</c> whose path has an
    /// <c>x:Uid</c> row, since a tag without one reads as the <c>.xscn</c>. The document's own scene, which cannot hold
    /// itself, and a name no tag can write are left out.
    /// </summary>
    /// <param name="prefix">The prefix and its folder.</param>
    /// <returns>The tags, or null where the prefix names no folder of the project.</returns>
    public IEnumerable<CompletionCandidate>? Scenes(XscnNamespace prefix) =>
        Read(prefix.Folder)
            ?.Where(e => e is FileInfo && IsTagScene(prefix.Folder, e) && !DocumentStore.PathComparer.Equals(e.FullName, scope.DocumentPath))
            .Select(e => $"{prefix.Prefix}:{Path.GetFileNameWithoutExtension(e.Name)}")
            .Select(tag => new CompletionCandidate(tag, CompletionItemKind.File, null, tag));

    private bool IsTagScene(string folder, FileSystemInfo file)
    {
        bool isRead = file.Extension == ".xscn" || (file.Extension == ".tscn" && scope.Parse.Document.Uids.Any(u => u.Path == folder + file.Name));
        return isRead && IsTagName(Path.GetFileNameWithoutExtension(file.Name));
    }

    // A dot would make the tag a property element.
    private static bool IsTagName(string name) =>
        name.Length > 0 && XmlConvert.IsStartNCNameChar(name[0]) && name.All(c => c != '.' && XmlConvert.IsNCNameChar(c));

    private static CompletionCandidate Candidate(FileSystemInfo entry, string folderEnd)
    {
        string name = ValueCompletions.Escaped(entry.Name);
        return entry is DirectoryInfo
            ? new CompletionCandidate(entry.Name + "/", CompletionItemKind.Folder, null, name + folderEnd)
            : new CompletionCandidate(entry.Name, CompletionItemKind.File, null, name);
    }

    // The entries of a folder path, which ends in '/'; null where there is no such folder to read.
    private List<FileSystemInfo>? Read(string path)
    {
        if (scope.ProjectRoot is not { } root || !NamesFolder(path))
        {
            return null;
        }

        string folder = GodotProject.DiskPath(root, path);
        try
        {
            DirectoryInfo info = new(folder);
            return info.Exists ? [.. info.EnumerateFileSystemInfos().Where(IsOffered)] : null;
        }
        catch (IOException exception)
        {
            scope.Log.WriteLine($"Error: {folder} could not be read: {exception.Message}");
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            scope.Log.WriteLine($"Error: {folder} could not be read: {exception.Message}");
            return null;
        }
    }

    private static bool NamesFolder(string path) => path == Scheme || path[Scheme.Length..^1].Split('/').All(IsSegment);

    // Windows drops a name's trailing dots and spaces and reads "C:" as a drive, so a segment that is only dots and spaces
    // or is rooted could leave the project.
    private static bool IsSegment(string segment) =>
        segment.TrimEnd('.', ' ').Length > 0 && segment.IndexOfAny(['\\', '\0']) < 0 && !Path.IsPathRooted(segment);

    // Godot's editor hides these: dot names, the files it keeps beside a resource, and a folder marked with .gdignore.
    private static bool IsOffered(FileSystemInfo entry)
    {
        if (entry.Name.StartsWith('.'))
        {
            return false;
        }

        return entry is DirectoryInfo
            ? !File.Exists(Path.Combine(entry.FullName, ".gdignore"))
            : !entry.Name.EndsWith(".uid", StringComparison.OrdinalIgnoreCase) && !entry.Name.EndsWith(".import", StringComparison.OrdinalIgnoreCase);
    }
}
