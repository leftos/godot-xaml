namespace GodotXaml.Cli.Tests;

/// <summary>The <c>snap-colors</c> command.</summary>
public sealed partial class CliProgramTests
{
    private const string SnapScene = """
        <Control Name="Root">
          <Panel Name="A" Modulate="0.5, 0, 0, 1" SelfModulate="0.352941, 0, 0, 1" />
          <Panel Name="B" Modulate="#336699" />
        </Control>
        """;

    private const string LeftScene = "<Control Name=\"Root\" Modulate=\"0.5, 0, 0, 1\" />";

    [Fact]
    public void SnapColorsMovesNearColorsAndNamesTheLeftOnes()
    {
        string file = Write("root.xscn", SnapScene);

        RunResult run = Run("snap-colors", file);

        string[] expected =
        [
            $"{file}(2,3): modulate: 0.5, 0, 0, 1 left, no hex color is that close",
            $"{file}(2,3): self_modulate: 0.352941, 0, 0, 1 -> #5a0000",
            "1 color(s) moved in 1 file(s), 1 left",
        ];
        Assert.Equal(expected, run.Lines);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.Error);
        Assert.Equal(CanonicalScene(SnapScene.Replace("0.352941, 0, 0, 1", "#5a0000", StringComparison.Ordinal)), File.ReadAllText(file));
    }

    [Fact]
    public void SnapColorsCheckListsAndLeavesTheFileAsItWas()
    {
        string file = Write("root.xscn", SnapScene);
        byte[] before = File.ReadAllBytes(file);

        RunResult run = Run("snap-colors", "--check", file);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal($"{file}(2,3): self_modulate: 0.352941, 0, 0, 1 -> #5a0000", run.Lines[1]);
        Assert.Equal("1 color(s) would move in 1 file(s), 1 left", run.Lines[2]);
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Fact]
    public void SnapColorsCheckWithOnlyLeftColorsExitsZero()
    {
        string file = Write("root.xscn", LeftScene);

        RunResult run = Run("snap-colors", "--check", file);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(
            [$"{file}(1,1): modulate: 0.5, 0, 0, 1 left, no hex color is that close", "0 color(s) would move in 0 file(s), 1 left"],
            run.Lines
        );
    }

    [Fact]
    public void SnapColorsDoesNotWriteAFileWhereNothingMoves()
    {
        string file = Write("root.xscn", NonCanonicalScene);

        RunResult run = Run("snap-colors", file);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["0 color(s) moved in 0 file(s), 0 left"], run.Lines);
        Assert.Equal(NonCanonicalScene, File.ReadAllText(file));
    }

    [Fact]
    public void SnapColorsSearchesAFolderAndGoesOnPastAFileWithAnError()
    {
        const string Broken = "<Control Name=\"Root\" Modulate=\"0.352941, 0, 0, 1\">\n  <Label />\n</Control>";
        string broken = Write("a.xscn", Broken);
        string nested = Write("sub/b.xscn", SnapScene);

        RunResult run = Run("snap-colors", folder);

        string[] expected =
        [
            $"{broken}(2,4): error GX0104: <Label> has no Name; every node needs one.",
            $"{nested}(2,3): modulate: 0.5, 0, 0, 1 left, no hex color is that close",
            $"{nested}(2,3): self_modulate: 0.352941, 0, 0, 1 -> #5a0000",
            "1 color(s) moved in 1 file(s), 1 left",
        ];
        Assert.Equal(expected, run.Lines);
        Assert.Equal(1, run.ExitCode);
        Assert.Equal(Broken, File.ReadAllText(broken));
        Assert.Contains("#5a0000", File.ReadAllText(nested), StringComparison.Ordinal);
    }

    [Fact]
    public void SnapColorsASecondTimeMovesNothing()
    {
        string file = Write("root.xscn", SnapScene);
        Run("snap-colors", file);
        byte[] first = File.ReadAllBytes(file);

        RunResult run = Run("snap-colors", file);

        Assert.Equal("0 color(s) moved in 0 file(s), 1 left", run.Lines[^1]);
        Assert.Equal(first, File.ReadAllBytes(file));
    }

    [Fact]
    public void SnapColorsMovesANamedItemOnceAndLeavesItsUsersNamed()
    {
        string file = Write(
            "theme.xres",
            XresTheme(
                "Name=\"Palette\" Colors.blood=\"0.352941, 0, 0, 1\"",
                "Name=\"A\" Colors.x=\"{Palette.blood}\"",
                "Name=\"B\" Colors.x=\"{Palette.blood}\""
            )
        );

        RunResult run = Run("snap-colors", file);
        RunResult check = Run("snap-colors", "--check", file);

        string[] expected = [$"{file}(2,3): Palette/colors/blood: 0.352941, 0, 0, 1 -> #5a0000", "1 color(s) moved in 1 file(s), 0 left"];
        Assert.Equal(expected, run.Lines);
        Assert.Equal(2, File.ReadAllText(file).Split("\"{Palette.blood}\"").Length - 1);
        Assert.Equal(["0 color(s) would move in 0 file(s), 0 left"], check.Lines);
        Assert.Equal(0, check.ExitCode);
    }

    [Fact]
    public void SnapColorsRefusesATscn()
    {
        string file = Write("scene.tscn", "[gd_scene format=3]\n");

        RunResult run = Run("snap-colors", file);

        Assert.Equal(2, run.ExitCode);
        Assert.Equal([$"{file}: only .xscn and .xres files can have their colors moved."], run.ErrorLines);
    }
}
