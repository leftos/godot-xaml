using GodotXaml.Core.Projects;
using GodotXaml.Core.Themes;

namespace GodotXaml.Cli;

/// <summary>What the theme scan needs of a <c>check</c> run.</summary>
/// <param name="Given">The paths as typed.</param>
/// <param name="ProjectFiles">Each <c>project.godot</c> the walk of a given folder found, as full paths.</param>
/// <param name="WorkingDirectory">The full path of the folder a relative path is resolved against.</param>
/// <param name="Choice">The metadata each file is read with.</param>
/// <param name="Output">Where the warnings go.</param>
/// <param name="Error">Where a file of the run that cannot be read is reported.</param>
internal sealed record ThemeRun(
    IReadOnlyList<string> Given,
    IReadOnlyList<string> ProjectFiles,
    string WorkingDirectory,
    MetadataChoice Choice,
    TextWriter Output,
    TextWriter Error
);

/// <summary>
/// Compares the theme type names of each Godot project the given paths are in or hold, reading the whole project and
/// reporting on the given files.
/// </summary>
internal static class ThemeScan
{
    private static readonly string[] Extensions = [".xscn", ".xres", ".tscn", ".tres", ".theme", ".scn", ".cs", ".gd"];

    /// <summary>Prints the theme warnings of every project.</summary>
    /// <param name="run">The run.</param>
    /// <returns>The number of warnings printed.</returns>
    internal static int Report(ThemeRun run)
    {
        var given = new GivenPaths(run);
        MetadataChoice quiet = run.Choice.Quiet();
        return given.ProjectRoots(run.ProjectFiles).Sum(root => Compare(new ThemeProject(root, quiet), given, run));
    }

    // A folder that cannot be read may hold any theme, so the project is not compared; the run's own files were read.
    private static int Compare(ThemeProject project, GivenPaths given, ThemeRun run)
    {
        TextWriter output = run.Output;
        List<string>? files = ReferenceScan.ProjectFiles(project.Root, Extensions, skipAddons: false, TextWriter.Null);
        if (files is null)
        {
            WarnUnreadable(output, given.PrintedOrFull(project.Root), "a folder of this project cannot be read, so its theme types are not compared");
            return 1;
        }
        files.ForEach(project.Read);
        project.ReadSettings();
        return project is { SettingsUnread: true, UnreadableTheme: null } ? ReportUnreadSettings(project, given, run) : Judge(project, given, output);
    }

    // A project.godot that cannot be read may name any theme. The run's metadata warning names the file already, but only when
    // a file of the project needed its Godot version.
    private static int ReportUnreadSettings(ThemeProject project, GivenPaths given, ThemeRun run)
    {
        if (run.Choice.HasWarnedOf(project.Root))
        {
            return 0;
        }
        string settings = given.PrintedOrFull(Path.Combine(project.Root, ThemeProject.SettingsFile));
        WarnUnreadable(run.Output, settings, "this file cannot be read, so the project's theme types are not compared");
        return 1;
    }

    private static int Judge(ThemeProject project, GivenPaths given, TextWriter output)
    {
        // A theme that cannot be read may hold any type, so no name can be judged.
        if (project.UnreadableTheme is { } theme)
        {
            WarnUnreadable(output, given.PrintedOrFull(theme), "this theme cannot be read, so the project's theme types are not compared");
            return 1;
        }
        int warnings = 0;
        bool whole = given.HoldsWhole(project.Root);
        bool listUnused = whole;
        // A scene or script that cannot be read may name any type, so no type is known to be unused.
        if (whole && project.Unlisted is { } unread)
        {
            WarnUnreadable(output, given.PrintedOrFull(unread.Path), unread.Message);
            listUnused = false;
            warnings++;
        }
        foreach (ThemeFinding finding in project.Findings())
        {
            bool listed = finding.Kind != ThemeFindingKind.UnusedType || listUnused;
            if (listed && given.Reported(project.Root, finding.Path) is { } path)
            {
                output.WriteLine($"{path.Printed}({finding.Line},{finding.Column}): warning {CodeOf(finding)}: {MessageOf(finding)}");
                warnings++;
            }
        }
        return warnings;
    }

    private static void WarnUnreadable(TextWriter output, string path, string message) =>
        output.WriteLine($"{path}: warning {CliCodes.UnreadableTheme}: {message}");

    private static string CodeOf(ThemeFinding finding) =>
        finding.Kind == ThemeFindingKind.UnusedType ? CliCodes.UnusedThemeType : CliCodes.UnknownThemeType;

    private static string MessageOf(ThemeFinding finding) =>
        finding.Kind switch
        {
            ThemeFindingKind.UnknownVariation => $"no theme of the project has a type '{finding.Name}', so Godot ignores this theme type variation",
            ThemeFindingKind.VariationWithoutBase =>
                $"the theme type '{finding.Name}' has no base type, so Godot ignores it as a theme type variation",
            ThemeFindingKind.UnknownBase =>
                $"the theme type '{finding.Name}' has the base type '{finding.Other}', which is neither a Godot class nor a theme type",
            _ => $"no scene, theme or script names the theme type '{finding.Name}'",
        };

    // The paths as typed, which decide what is reported and how a path prints.
    private sealed class GivenPaths(ThemeRun run)
    {
        private readonly List<(FilePath Path, bool IsFolder)> _paths =
        [
            .. run.Given.Select(typed => FilePath.Resolve(typed, run.WorkingDirectory)).Select(path => (path, Directory.Exists(path.Full))),
        ];

        // In given order, each once: the project of a given file; of a given folder, the one holding it and each below it.
        public IEnumerable<string> ProjectRoots(IReadOnlyList<string> projectFiles) =>
            _paths.SelectMany(given => RootsOf(given.Path.Full, given.IsFolder, projectFiles)).OfType<string>().Distinct(InputFiles.PathComparer);

        // Whether a given folder is the project's root or holds it.
        public bool HoldsWhole(string root) => _paths.Any(given => given.IsFolder && ThemeProject.IsWithin(given.Path.Full, root));

        // How a finding's file prints, or null when it is not reported: an addons file needs a given path inside addons.
        public FilePath? Reported(string root, string file)
        {
            string addons = Path.Combine(root, "addons");
            bool inAddons = ThemeProject.IsWithin(addons, file);
            return Covering(file, given => !inAddons || ThemeProject.IsWithin(addons, given.Full));
        }

        public string PrintedOrFull(string file) => Covering(file, _ => true)?.Printed ?? file;

        private static IEnumerable<string?> RootsOf(string given, bool isFolder, IReadOnlyList<string> projectFiles)
        {
            if (!isFolder)
            {
                return [GodotProject.Find(given)];
            }
            IEnumerable<string> below = projectFiles
                .Select(file => Path.GetDirectoryName(file)!)
                .Where(root => ThemeProject.IsWithin(given, root))
                .Order(StringComparer.Ordinal);
            return [GodotProject.Find(Path.Combine(given, "project.godot")), .. below];
        }

        private FilePath? Covering(string file, Func<FilePath, bool> allowed)
        {
            foreach ((FilePath given, bool isFolder) in _paths.Where(given => allowed(given.Path)))
            {
                if (!isFolder && InputFiles.PathComparer.Equals(given.Full, file))
                {
                    return given;
                }
                if (isFolder && ThemeProject.IsWithin(given.Full, file))
                {
                    return Under(given, file);
                }
            }
            return null;
        }

        // The file's path as the walk of a given folder would have derived it.
        private static FilePath Under(FilePath folder, string file)
        {
            string relative = Path.GetRelativePath(folder.Full, file);
            return relative == "."
                ? folder
                : relative.Split(Path.DirectorySeparatorChar).Aggregate(folder, (parent, name) => parent.Child(Path.Combine(parent.Full, name)));
        }
    }
}
