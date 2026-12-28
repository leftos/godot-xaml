using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace GodotXaml.Cli.Tests;

/// <summary>The <c>check</c> command comparing theme type names across the whole Godot project.</summary>
public sealed partial class CliProgramTests
{
    private const string ThemeUnknown = "GXT0010";
    private const string ThemeUnused = "GXT0011";
    private const string ThemeUnreadable = "GXT0012";
    private const string BadTscn = "[gd_scene format=3]\n\n[node name=\"R\" type=\"Control\"]\nx = )\n";

    [Fact]
    public void UnknownNoBaseAndUnknownBaseAreReportedInXscnAndXres()
    {
        ThemeProject();
        string scene = Write("main.xscn", XscnLabels("Nope", "Bare", "Odd"));
        string theme = Write("theme.xres", XresTheme("Name=\"Bare\" Constants.a=\"1\"", "Name=\"Odd\" Base=\"Nothing\""));

        RunResult run = Run("check", folder);

        ThemeLine[] expected = [new(scene, 2, 3, ThemeUnknown), new(scene, 3, 3, ThemeUnknown), new(theme, 3, 3, ThemeUnknown)];
        Assert.Equal(expected, Themes(run));
        string[] messages =
        [
            "no theme of the project has a type 'Nope', so Godot ignores this theme type variation",
            "the theme type 'Bare' has no base type, so Godot ignores it as a theme type variation",
            "the theme type 'Odd' has the base type 'Nothing', which is neither a Godot class nor a theme type",
        ];
        Assert.Equal(messages, Messages(run));
        Assert.EndsWith(" 0 error(s), 3 warning(s)", run.Lines[^1]);
        Assert.Equal(0, run.ExitCode);
    }

    [Fact]
    public void UnknownNoBaseAndUnknownBaseAreReportedInTscnAndTres()
    {
        ThemeProject();
        string scene = Write("main.tscn", TscnLabels("Nope", "Bare", "Odd"));
        string theme = Write("theme.tres", TresTheme("Bare/constants/a = 1", "Odd/base_type = &\"Nothing\""));

        RunResult run = Run("check", folder);

        ThemeLine[] expected = [new(scene, 6, 1, ThemeUnknown), new(scene, 9, 1, ThemeUnknown), new(theme, 5, 1, ThemeUnknown)];
        Assert.Equal(expected, Themes(run));
        Assert.EndsWith(" 0 error(s), 3 warning(s)", run.Lines[^1]);
    }

    [Theory]
    [InlineData("addons/kit/theme.tres", "[gd_resource type=\"Theme\" format=3]\n\n[resource]\nExtra/base_type = &\"Label\"\n")]
    [InlineData(
        "other.tscn",
        "[gd_scene format=3]\n\n[sub_resource type=\"Theme\" id=\"T\"]\nExtra/base_type = &\"Label\"\n\n[node name=\"R\" type=\"Control\"]\n"
    )]
    public void ATypeOfAnyThemeOfTheProjectIsKnown(string path, string text)
    {
        ThemeProject();
        Write(path, text);
        Write("main.xscn", XscnLabels("Extra"));

        RunResult run = Run("check", folder);

        Assert.Empty(Themes(run));
    }

    [Fact]
    public void GodotsOwnVariationIsKnown()
    {
        ThemeProject();
        Write("main.xscn", XscnLabels("HeaderSmall"));

        Assert.Empty(Themes(Run("check", folder)));
    }

    [Fact]
    public void OneGivenFileIsTheOnlyOneReportedOnAndListsNoUnusedTypes()
    {
        ThemeProject();
        string scene = Write("main.xscn", XscnLabels("Nope"));
        Write("other.xscn", XscnLabels("Nope"));
        Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        RunResult run = Run("check", scene);

        Assert.Equal([new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(run));
    }

    [Fact]
    public void ASubfolderListsNoUnusedTypes()
    {
        ThemeProject();
        string scene = Write("ui/main.xscn", XscnLabels("Nope"));
        Write("ui/theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        RunResult run = Run("check", Path.Combine(folder, "ui"));

        Assert.Equal([new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(run));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheProjectGivenWholeListsUnusedTypes(bool parent)
    {
        ThemeProject();
        Write("main.xscn", XscnLabels("HeaderSmall"));
        string theme = Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        RunResult run = Run("check", parent ? sandbox : folder);

        Assert.Equal([new ThemeLine(theme, 4, 1, ThemeUnused)], Themes(run));
        Assert.Equal(["no scene, theme or script names the theme type 'Spare'"], Messages(run));
    }

    [Theory]
    [InlineData("a.cs", "class A { string T = \"Spare\"; string U = \"Ghost\"; }\n")]
    [InlineData("addons/kit/a.gd", "var t = \"Spare\"\nvar u = &\"Ghost\"\n")]
    public void AScriptLiteralMarksATypeUsedButNeverKnown(string path, string script)
    {
        ThemeProject();
        Write(path, script);
        string scene = Write("main.xscn", XscnLabels("Ghost"));
        Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        RunResult run = Run("check", folder);

        Assert.Equal([new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(run));
    }

    [Fact]
    public void ATypeUnderAddonsIsNeverUnused()
    {
        ThemeProject();
        Write("addons/kit/theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        Assert.Empty(Themes(Run("check", folder)));
    }

    [Fact]
    public void AnAddonsFileIsReportedOnlyWhenAGivenPathIsInsideAddons()
    {
        ThemeProject();
        string scene = Write("addons/kit/main.xscn", XscnLabels("Nope"));

        Assert.Empty(Themes(Run("check", folder)));
        Assert.Equal([new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(Run("check", Path.Combine(folder, "addons"))));
    }

    [Fact]
    public void ABinaryThemeFileStopsTheComparison()
    {
        ThemeProject();
        Write("main.xscn", XscnLabels("Nope"));
        Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));
        string binary = WriteBytes("x.theme", [0x52, 0x53, 0x52, 0x43]);
        Write("y.theme", "");

        RunResult run = Run("check", folder);

        Assert.Equal([new ThemeLine(binary, 0, 0, ThemeUnreadable)], Themes(run));
        Assert.EndsWith("are not compared", Assert.Single(Messages(run)));
        Assert.EndsWith(" 0 error(s), 1 warning(s)", run.Lines[^1]);
    }

    [Fact]
    public void ANodeThemeThatIsABinaryResourceStopsTheComparison()
    {
        ThemeProject();
        Write("main.xscn", "<Control Name=\"Root\" Theme=\"res://x.res\">\n  <Label Name=\"L\" ThemeTypeVariation=\"Nope\" />\n</Control>");
        string binary = WriteBytes("x.res", [0x52, 0x53, 0x52, 0x43]);

        RunResult run = Run("check", folder);

        Assert.Equal([new ThemeLine(binary, 0, 0, ThemeUnreadable)], Themes(run));
    }

    [Fact]
    public void AThemeThatCannotBeParsedStopsTheComparison()
    {
        ThemeProject();
        Write("main.xscn", XscnLabels("Nope"));
        string theme = Write("theme.tres", TresTheme("Spare/base_type = )"));

        RunResult run = Run("check", folder);

        Assert.Equal([new ThemeLine(theme, 0, 0, ThemeUnreadable)], Themes(run));
    }

    [Fact]
    public void ASceneThatCannotBeParsedStopsOnlyTheUnusedTypes()
    {
        ThemeProject();
        string scene = Write("main.xscn", XscnLabels("Nope"));
        string broken = Write("broken.tscn", BadTscn);
        Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        RunResult whole = Run("check", folder);
        RunResult one = Run("check", scene);

        Assert.Equal([new ThemeLine(broken, 0, 0, ThemeUnreadable), new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(whole));
        Assert.EndsWith("are not listed", Messages(whole)[0]);
        Assert.Equal([new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(one));
    }

    [Fact]
    public void AFileInNoProjectGetsNoThemeWarnings()
    {
        string scene = Write("main.xscn", XscnLabels("Nope"));

        Assert.Empty(Themes(Run("check", scene)));
        Assert.Empty(Themes(Run("check", folder)));
    }

    [Fact]
    public void TwoProjectsUnderOneFolderAreJudgedApart()
    {
        Write("a/project.godot", "config_version=5\n");
        Write("b/project.godot", "config_version=5\n");
        Write("a/main.xscn", XscnLabels("OnlyA"));
        Write("a/theme.tres", TresTheme("OnlyA/base_type = &\"Label\""));
        string other = Write("b/main.xscn", XscnLabels("OnlyA"));

        RunResult run = Run("check", folder);

        Assert.Equal([new ThemeLine(other, 2, 3, ThemeUnknown)], Themes(run));
    }

    [Theory]
    [InlineData("Nope", true, 1)]
    [InlineData("HeaderSmall", true, 0)]
    [InlineData("Nope", false, 0)]
    public void WarningsAsErrorsExitsOneOnAnyWarning(string variation, bool asErrors, int exitCode)
    {
        ThemeProject();
        string scene = Write("main.xscn", XscnLabels(variation));

        RunResult run = asErrors ? Run("check", "--warnings-as-errors", scene) : Run("check", scene);

        Assert.Equal(exitCode, run.ExitCode);
    }

    [Theory]
    [InlineData("theme/custom=\"res://x.res\"", "x.res")]
    [InlineData("theme/custom.mobile=\"res://x.theme\"", "x.theme")]
    [InlineData("theme/custom=\"uid://nothere\"", "project.godot")]
    public void AnUnreadableProjectThemeStopsTheComparison(string setting, string named)
    {
        Write("project.godot", $"config_version=5\n\n[gui]\n{setting}\n");
        Write("main.xscn", XscnLabels("Nope"));
        Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        RunResult run = Run("check", folder);

        Assert.Equal([new ThemeLine(Path.Combine(folder, named), 0, 0, ThemeUnreadable)], Themes(run));
    }

    [Fact]
    public void NoNameIsJudgedWhileProjectGodotCannotBeRead()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows keeps another handle from reading a file opened with FileShare.None");
        ThemeProject();
        Write("main.xscn", XscnLabels("Nope"));

        using (File.Open(Path.Combine(folder, "project.godot"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Empty(Themes(Run("check", folder)));
        }
    }

    [Fact]
    public void AnUnreadProjectGodotIsNamedWhenNoFileNeedsItsVersion()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows keeps another handle from reading a file opened with FileShare.None");
        ThemeProject();
        const string marked = "<Control xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" x:Godot=\"4.7\" ";
        Write("main.xscn", XscnLabels("Nope").Replace("<Control ", marked, StringComparison.Ordinal));
        string project = Path.Combine(folder, "project.godot");

        using (File.Open(project, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal([new ThemeLine(project, 0, 0, ThemeUnreadable)], Themes(Run("check", folder)));
        }
    }

    [Theory]
    [InlineData("t.tres", "[gd_resource type=\"Theme\" format=3 uid=\"uid://here\"]\n")]
    [InlineData("t.xres", "<Theme xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" />")]
    public void AProjectThemeUidATextThemeCarriesIsReadable(string name, string text)
    {
        Write("project.godot", "config_version=5\n\n[gui]\ntheme/custom=\"uid://here\"\n");
        Write(name, text);
        Write(name + ".uid", "uid://here\n");
        string scene = Write("main.xscn", XscnLabels("Nope"));

        Assert.Equal([new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(Run("check", folder)));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void AFolderThatCannotBeReadIsOneWarningAndNoComparison(bool asErrors, int exitCode)
    {
        ThemeProject();
        string scene = Write("main.xscn", XscnLabels("Nope"));
        Write("locked/theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        using var denied = new DeniedFolder(Path.Combine(folder, "locked"));
        RunResult run = asErrors ? Run("check", "--warnings-as-errors", scene) : Run("check", scene);

        Assert.Equal([new ThemeLine(folder, 0, 0, ThemeUnreadable)], Themes(run));
        Assert.Equal(["a folder of this project cannot be read, so its theme types are not compared"], Messages(run));
        Assert.Equal("", run.Error);
        Assert.Equal(exitCode, run.ExitCode);
    }

    [Theory]
    [InlineData("broken.scn", "this scene cannot be read, so unused theme types are not listed")]
    [InlineData("broken.tscn", "this scene cannot be read, so unused theme types are not listed")]
    [InlineData("broken.cs", "this script cannot be read, so unused theme types are not listed")]
    [InlineData("broken.gd", "this script cannot be read, so unused theme types are not listed")]
    public void AnUnreadableSceneOrScriptStopsTheUnusedTypesOutsideAddonsOnly(string name, string message)
    {
        ThemeProject();
        string scene = Write("main.xscn", XscnLabels("Nope"));
        string theme = Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));
        byte[] unreadable = [0xFF, 0xFE, 0x41, 0x00];
        string inAddons = WriteBytes("addons/kit/" + name, unreadable);

        RunResult ignored = Run("check", folder);
        File.Delete(inAddons);
        string broken = WriteBytes(name, unreadable);
        RunResult outside = Run("check", folder);

        Assert.Equal([new ThemeLine(scene, 2, 3, ThemeUnknown), new ThemeLine(theme, 4, 1, ThemeUnused)], Themes(ignored));
        Assert.Equal([new ThemeLine(broken, 0, 0, ThemeUnreadable), new ThemeLine(scene, 2, 3, ThemeUnknown)], Themes(outside));
        Assert.Equal(message, Messages(outside)[0]);
    }

    [Fact]
    public void OnlyTheFirstUnreadableSceneOrScriptIsReported()
    {
        ThemeProject();
        Write("main.xscn", XscnLabels("HeaderSmall"));
        string script = WriteBytes("a.cs", [0xFF, 0xFE, 0x41, 0x00]);
        Write("b.tscn", BadTscn);

        Assert.Equal([new ThemeLine(script, 0, 0, ThemeUnreadable)], Themes(Run("check", folder)));
    }

    [Theory]
    [InlineData("s.tscn", "", "are not listed")]
    [InlineData("s.tscn", "x = 1\n", "are not listed")]
    [InlineData("t.tres", "", "are not compared")]
    [InlineData("t.tres", "x = 1\n", "are not compared")]
    public void AnEmptyOrHeaderlessTextFileCannotBeRead(string name, string text, string ending)
    {
        ThemeProject();
        Write("main.xscn", XscnLabels("HeaderSmall"));
        string file = Write(name, text);

        RunResult run = Run("check", folder);

        Assert.Equal([new ThemeLine(file, 0, 0, ThemeUnreadable)], Themes(run));
        Assert.EndsWith(ending, Assert.Single(Messages(run)));
    }

    [Fact]
    public void AGivenFolderInsideAProjectJudgesThatProject()
    {
        ThemeProject();
        string theme = Write("ui/theme.tres", TresTheme("Big/base_type = &\"Nothing\""));

        Assert.Equal([new ThemeLine(theme, 4, 1, ThemeUnknown)], Themes(Run("check", Path.Combine(folder, "ui"))));
    }

    [Fact]
    public void EveryProjectBelowAGivenFolderIsJudged()
    {
        Write("game/project.godot", "config_version=5\n");
        string theme = Write("game/theme.tres", TresTheme("Spare/base_type = &\"Label\""));
        Write("plain.xscn", XscnLabels("Nope"));

        Assert.Equal([new ThemeLine(theme, 4, 1, ThemeUnused)], Themes(Run("check", folder)));
    }

    [Theory]
    [InlineData("main.tscn", "[gd_scene format=3]\n\n[node name=\"R\" type=\"Control\"]\n\n[node name=\"E\" type=\"MyExt\" parent=\".\"]\n")]
    [InlineData("main.xscn", "<Control Name=\"Root\">\n  <MyExt Name=\"E\" />\n</Control>")]
    public void AnExtensionClassIsAKnownBaseAndNeverUnused(string name, string scene)
    {
        ThemeProject();
        Write(name, scene);
        Write("theme.tres", TresTheme("Big/base_type = &\"MyExt\"", "MyExt/constants/a = 1"));
        Write("use.xscn", XscnLabels("Big"));

        Assert.Empty(Themes(Run("check", folder)));
    }

    [Theory]
    [InlineData("metadata/kinds = [&\"Spare\"]\n")]
    [InlineData("metadata/kinds = {\"a\": [\"Spare\"]}\n")]
    [InlineData("\n[connection signal=\"ready\" from=\".\" to=\".\" method=\"M\" binds= [\"Spare\"]]\n")]
    public void ATypeNamedInAnyPropertyIsUsed(string tail)
    {
        ThemeProject();
        Write("main.tscn", "[gd_scene format=3]\n\n[node name=\"R\" type=\"Control\"]\n" + tail);
        Write("theme.tres", TresTheme("Spare/base_type = &\"Label\""));

        Assert.Empty(Themes(Run("check", folder)));
    }

    [Fact]
    public void ANumericExtResourceIdIsFollowed()
    {
        ThemeProject();
        Write(
            "main.tscn",
            "[gd_scene format=3]\n\n[ext_resource type=\"Theme\" path=\"res://ui.res\" id=1]\n\n"
                + "[node name=\"R\" type=\"Control\"]\ntheme = ExtResource(1)\n"
        );

        Assert.Equal([new ThemeLine(Path.Combine(folder, "ui.res"), 0, 0, ThemeUnreadable)], Themes(Run("check", folder)));
    }

    // A folder the current user may not list until this is disposed.
    private sealed class DeniedFolder : IDisposable
    {
        private readonly string _path;

        public DeniedFolder(string path)
        {
            _path = path;
            Deny(true);
        }

        public void Dispose() => Deny(false);

        private void Deny(bool deny)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_path, deny ? UnixFileMode.None : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return;
            }
            var folder = new DirectoryInfo(_path);
            DirectorySecurity security = folder.GetAccessControl();
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            if (deny)
            {
                security.AddAccessRule(rule);
            }
            else
            {
                security.RemoveAccessRule(rule);
            }
            folder.SetAccessControl(security);
        }
    }

    private void ThemeProject() => Write("project.godot", "config_version=5\n");

    // A scene whose Labels, one per line from line 2, each name a variation.
    private static string XscnLabels(params string[] variations)
    {
        IEnumerable<string> labels = variations.Select((name, i) => $"  <Label Name=\"L{i}\" ThemeTypeVariation=\"{name}\" />\n");
        return $"<Control Name=\"Root\">\n{string.Concat(labels)}</Control>";
    }

    // The variations stand on lines 6, 9, 12 and so on.
    private static string TscnLabels(params string[] variations)
    {
        IEnumerable<string> labels = variations.Select(
            (name, i) => $"[node name=\"L{i}\" type=\"Label\" parent=\".\"]\ntheme_type_variation = &\"{name}\"\n\n"
        );
        return $"[gd_scene format=3]\n\n[node name=\"R\" type=\"Control\"]\n\n{string.Concat(labels)}";
    }

    private static string XresTheme(params string[] types) =>
        "<Theme xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\">\n"
        + string.Concat(types.Select(type => $"  <x:ThemeType {type} />\n"))
        + "</Theme>";

    // The items stand on lines 4, 5 and so on.
    private static string TresTheme(params string[] items) => $"[gd_resource type=\"Theme\" format=3]\n\n[resource]\n{string.Join('\n', items)}\n";

    private static ThemeLine[] Themes(RunResult run) =>
        [.. ThemeMatches(run).Select(match => new ThemeLine(match.Groups[1].Value, Number(match, 2), Number(match, 3), match.Groups[4].Value))];

    private static string[] Messages(RunResult run) => [.. ThemeMatches(run).Select(match => match.Groups[5].Value)];

    private static IEnumerable<Match> ThemeMatches(RunResult run) => run.Lines.Select(line => ThemeLinePattern().Match(line)).Where(m => m.Success);

    private static int Number(Match match, int group) =>
        match.Groups[group].Success ? int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"^(.*?)(?:\((\d+),(\d+)\))?: warning (GXT001[0-2]): (.*)$")]
    private static partial Regex ThemeLinePattern();

    private sealed record ThemeLine(string Path, int Line, int Column, string Code);
}
