using System.Collections.Immutable;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Projects;
using GodotXaml.Core.Themes;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Cli;

/// <summary>What one project's files say about theme types, and the first file of each kind that cannot be read.</summary>
/// <param name="root">The project root's full path.</param>
/// <param name="quiet">The metadata the files are read with, printing nothing.</param>
internal sealed class ThemeProject(string root, MetadataChoice quiet)
{
    internal const string SettingsFile = "project.godot";
    private const string UidPrefix = "uid://";

    private readonly List<ThemeSource> _sources = [];
    private readonly HashSet<string> _literals = new(StringComparer.Ordinal);

    // The uids the project's text themes and resources carry.
    private readonly HashSet<string> _uids = new(StringComparer.Ordinal);

    internal string Root => root;

    // Whether project.godot could not be read. It may name any theme, so no name can be judged.
    internal bool SettingsUnread { get; private set; }

    // A file that may hold any theme type.
    internal string? UnreadableTheme { get; private set; }

    // The first file that may name any theme type, a scene or a script, and what to say of it.
    internal (string Path, string Message)? Unlisted { get; private set; }

    internal static bool IsWithin(string folder, string path)
    {
        string relative = Path.GetRelativePath(folder, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    internal void Read(string file)
    {
        if (ScriptPaths.KindOf(file) is { } kind)
        {
            ReadScript(file, kind);
        }
        else if (IsBinaryTheme(file))
        {
            UnreadableTheme ??= file;
        }
        else if (HasExtension(file, ".scn"))
        {
            UnreadScene(file);
        }
        else
        {
            ReadDocument(file);
        }
    }

    // Read after the files, whose uids a setting's uid:// value is matched against.
    internal void ReadSettings() => UnreadableTheme ??= UnreadableSetting();

    internal ImmutableArray<ThemeFinding> Findings()
    {
        GodotMetadata metadata = quiet.Unmarked(FilePath.OfFull(Path.Combine(root, SettingsFile))).Metadata;
        return ThemeCheck.Of(_sources, _literals, metadata);
    }

    private static bool HasExtension(string path, string extension) => Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase);

    private static bool IsBinaryTheme(string path) => HasExtension(path, ".res") || HasExtension(path, ".theme");

    private static bool IsScene(string path) => HasExtension(path, ".tscn") || HasExtension(path, ".xscn");

    private bool InAddons(string file) => IsWithin(Path.Combine(root, "addons"), file);

    private void UnreadScene(string file) => Unread(file, "this scene cannot be read, so unused theme types are not listed");

    // Nothing under addons/ lists a type as unused, so what cannot be read there changes nothing.
    private void Unread(string file, string message)
    {
        if (!InAddons(file))
        {
            Unlisted ??= (file, message);
        }
    }

    private void ReadScript(string file, ScriptKind kind)
    {
        if (SourceText.Read(file, TextWriter.Null) is { } text)
        {
            _literals.UnionWith(ScriptPaths.Literals(text, kind).Select(literal => literal.Text));
        }
        else
        {
            Unread(file, "this script cannot be read, so unused theme types are not listed");
        }
    }

    private void ReadDocument(string file)
    {
        string? text = SourceText.Read(file, TextWriter.Null);
        if (text is not null && UidOf(file, text) is { } uid)
        {
            _uids.Add(uid);
        }
        ThemeFacts? facts = text is null ? null : FactsOf(FilePath.OfFull(file), text);
        if (facts is not null)
        {
            _sources.Add(new ThemeSource(file, facts, InAddons(file)));
            UnreadableTheme ??= facts.ThemeFiles.Where(IsBinaryTheme).Select(reference => PathOf(reference, file)).FirstOrDefault();
        }
        else if (IsScene(file))
        {
            UnreadScene(file);
        }
        else
        {
            UnreadableTheme ??= file;
        }
    }

    // A .tres keeps its uid in its header, an .xres in the .uid sidecar beside it, whose first line is the uid.
    private static string? UidOf(string file, string text)
    {
        if (HasExtension(file, ".xres"))
        {
            string sidecar = file + ".uid";
            return File.Exists(sidecar) ? SourceText.Read(sidecar, TextWriter.Null)?.Split('\n', 2)[0].Trim() : null;
        }
        if (!HasExtension(file, ".tres"))
        {
            return null;
        }
        try
        {
            return TscnReader.ReadUid(text);
        }
        catch (TscnParseException)
        {
            return null;
        }
    }

    // The file the project's own theme setting makes unreadable, or null: a binary theme, or project.godot for a uid no
    // text file carries. Any other theme it names is read with the rest of the project.
    private string? UnreadableSetting()
    {
        string settings = Path.Combine(root, SettingsFile);
        try
        {
            foreach (string value in StartupFiles.CustomThemes(settings))
            {
                if (IsBinaryTheme(value))
                {
                    return PathOf(value, settings);
                }
                if (value.StartsWith(UidPrefix, StringComparison.Ordinal) && !_uids.Contains(value))
                {
                    return settings;
                }
            }
            return null;
        }
        catch (IOException)
        {
            SettingsUnread = true;
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            SettingsUnread = true;
            return null;
        }
    }

    // Null when the file cannot be parsed.
    private ThemeFacts? FactsOf(FilePath file, string text)
    {
        if (
            InputFiles.XscnExtensions.FirstOrDefault(pair => file.Full.EndsWith(pair.Key, StringComparison.OrdinalIgnoreCase)) is
            { Key: not null } xscn
        )
        {
            GodotMetadata metadata = quiet.Of(file, text).Metadata;
            XscnParseResult result = XscnParser.Parse(text, xscn.Value, metadata);
            return result.HasErrors ? null : XscnThemeFacts.Of(result.Document, text, metadata);
        }
        try
        {
            return TscnThemeFacts.Of(text, quiet.Unmarked(file).Metadata);
        }
        catch (TscnParseException)
        {
            return null;
        }
    }

    private string PathOf(string reference, string referrer) =>
        reference.StartsWith("res://", StringComparison.Ordinal)
            ? GodotProject.DiskPath(root, reference)
            : Path.GetFullPath(reference, Path.GetDirectoryName(referrer)!);
}
