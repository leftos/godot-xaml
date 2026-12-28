using System;
using System.IO;
using Godot;

namespace GodotXaml.AddonChecks;

// The checks of a Theme written grouped by type.
public partial class Checks
{
    private const string LeadComment = "<!-- about Lead -->";
    private const string LedgerNormal =
        "    <x:ThemeType.Styles.normal>\n      <StyleBoxFlat BgColor=\"#00ff00\" />\n    </x:ThemeType.Styles.normal>\n";

    // Lead and Ledger share the blue box; the green one is Ledger's alone.
    private const string GroupedTheme =
        "<Theme xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\">\n"
        + "  <x:Resources>\n"
        + "    <StyleBoxFlat x:Key=\"Shared\" BgColor=\"0, 0, 1, 1\" />\n"
        + "  </x:Resources>\n"
        + $"  {LeadComment}\n"
        + "  <x:ThemeType Name=\"Lead\" Base=\"Label\" Colors.font_color=\"1, 0, 0, 1\" Constants.outline_size=\"3\" Styles.normal=\"{Shared}\" />\n"
        + "  <x:ThemeType Name=\"Ledger\" Base=\"Button\" Styles.hover=\"{Shared}\">\n"
        + LedgerNormal
        + "  </x:ThemeType>\n"
        + "</Theme>\n";

    // C351: Godot reads a grouped Theme's colors, constants, variation bases and StyleBoxes, and a save over it keeps its
    // comment, its key and its in-place StyleBox.
    private static string AGroupedThemeLoadsAndKeepsItsLayoutThroughASave()
    {
        const string path = SavesFolder + "theme-types.xres";
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(SavesFolder));
        File.WriteAllText(ProjectSettings.GlobalizePath(path), GroupedTheme);
        if (ResourceLoader.Load(path, "", ResourceLoader.CacheMode.Ignore) is not Theme theme)
        {
            return $"loading {path} did not return a Theme";
        }

        string failure = Labeled("as loaded", GroupedThemeFailure(theme, new Color(1, 0, 0)));
        if (failure.Length > 0)
        {
            return failure;
        }

        theme.SetColor("font_color", "Lead", new Color(0, 1, 0));
        string text = System.Text.Encoding.UTF8.GetString(SaveAndRead(theme, path));
        failure = Judged(
            text,
            (text.Contains(LeadComment + "\n  <x:ThemeType", StringComparison.Ordinal), "has no comment before Lead's element"),
            (text.Contains("Colors.font_color=\"#00ff00\"", StringComparison.Ordinal), "does not hold the new color"),
            (Occurrences(text, "x:Key=") == 1 && text.Contains("x:Key=\"Shared\"", StringComparison.Ordinal), "does not keep the one key"),
            (Occurrences(text, "=\"{Shared}\"") == 2, "does not use the shared StyleBox twice"),
            (text.Contains(LedgerNormal, StringComparison.Ordinal), "does not hold Ledger's own StyleBox in place"),
            (!text.Contains("<x:Prop", StringComparison.Ordinal), "holds an x:Prop")
        );
        if (failure.Length > 0)
        {
            return failure;
        }

        return ResourceLoader.Load(path, "", ResourceLoader.CacheMode.Ignore) is Theme saved
            ? Labeled("as saved", GroupedThemeFailure(saved, new Color(0, 1, 0)))
            : $"loading the saved {path} did not return a Theme";
    }

    // Four users of one color: Lead's and Ledger's items, Ledger's own StyleBox, and the one Lead and Ledger share.
    private const string NamedTheme =
        "<Theme xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\">\n"
        + "  <x:Resources>\n"
        + "    <StyleBoxFlat x:Key=\"Shared\" BgColor=\"{Palette.blood}\" />\n"
        + "  </x:Resources>\n"
        + "  <x:ThemeType Name=\"Lead\" Colors.font_color=\"{Palette.blood}\" Styles.normal=\"{Shared}\" />\n"
        + "  <x:ThemeType Name=\"Ledger\" Colors.font_color=\"{Palette.blood}\" Styles.hover=\"{Shared}\">\n"
        + "    <x:ThemeType.Styles.normal>\n"
        + "      <StyleBoxFlat BgColor=\"{Palette.blood}\" />\n"
        + "    </x:ThemeType.Styles.normal>\n"
        + "  </x:ThemeType>\n"
        + "  <x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />\n"
        + "</Theme>\n";

    // C392: a save over a Theme whose items name a color keeps the names of all but the item set to another color, so the
    // others hold the named color's new value once the file is loaded again; a StyleBox color set to the class's default,
    // which Godot does not save, keeps its name too.
    private static string AThemeKeepsItsNamesThroughASave()
    {
        const string path = SavesFolder + "theme-names.xres";
        Color green = new(0, 1, 0);
        Color blue = new(0, 0, 1);
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(SavesFolder));
        File.WriteAllText(ProjectSettings.GlobalizePath(path), NamedTheme);
        if (LoadedAgain(path) is not { } theme)
        {
            return $"loading {path} did not return a Theme";
        }

        string failure = Labeled("as loaded", NamedThemeFailure(theme, new Color(1, 0, 0), new Color(1, 0, 0)));
        if (failure.Length > 0)
        {
            return failure;
        }

        theme.SetColor("blood", "Palette", green);
        theme.SetColor("font_color", "Ledger", blue);
        failure = NamedSaveFailure(theme, path, "#00ff00", green);
        if (failure.Length > 0)
        {
            return failure;
        }

        if (LoadedAgain(path) is not { } saved || saved.GetStylebox("normal", "Ledger") is not StyleBoxFlat box)
        {
            return $"loading the saved {path} did not return a Theme with Ledger's StyleBoxFlat";
        }

        Color byDefault = new StyleBoxFlat().BgColor;
        saved.SetColor("blood", "Palette", byDefault);
        box.BgColor = byDefault;
        return Labeled("with the default color", NamedSaveFailure(saved, path, "#999999", byDefault));
    }

    // NamedTheme held in place by a scene's root, where no entry is inside the Theme: Lead's StyleBox is its own.
    private const string NamedThemeScene =
        "<Control xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" Name=\"Root\">\n"
        + "  <Control.Theme>\n"
        + "    <Theme>\n"
        + "      <x:ThemeType Name=\"Lead\" Colors.font_color=\"{Palette.blood}\">\n"
        + "        <x:ThemeType.Styles.normal>\n"
        + "          <StyleBoxFlat BgColor=\"{Palette.blood}\" />\n"
        + "        </x:ThemeType.Styles.normal>\n"
        + "      </x:ThemeType>\n"
        + "      <x:ThemeType Name=\"Ledger\" Colors.font_color=\"{Palette.blood}\">\n"
        + "        <x:ThemeType.Styles.normal>\n"
        + "          <StyleBoxFlat BgColor=\"{Palette.blood}\" />\n"
        + "        </x:ThemeType.Styles.normal>\n"
        + "      </x:ThemeType>\n"
        + "      <x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />\n"
        + "    </Theme>\n"
        + "  </Control.Theme>\n"
        + "</Control>\n";

    // C393: a save over the open Theme's own file gives the items that follow a changed color its new value in the open Theme
    // too, so a second save without a reload keeps their names; a save elsewhere, or one that fails, leaves the Theme alone.
    private static string ASaveRecolorsTheOpenTheme()
    {
        DeleteFolder(OutFolder);
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(OutFolder));
        try
        {
            return Failures(
                Labeled("a theme", OpenThemeFailure()),
                Labeled("a scene's theme", OpenSceneThemeFailure()),
                Labeled("a save elsewhere", SavedElsewhereFailure()),
                Labeled("a save that cannot write", UnwrittenSaveFailure())
            );
        }
        finally
        {
            DeleteFolder(OutFolder);
        }
    }

    private static string OpenThemeFailure()
    {
        const string path = OutFolder + "theme-recolored.xres";
        return OpenedTheme(path) is { } theme ? RecoloredFailure(theme, theme, path) : $"loading {path} did not return a Theme";
    }

    private static string OpenSceneThemeFailure()
    {
        const string path = OutFolder + "theme-recolored.xscn";
        File.WriteAllText(ProjectSettings.GlobalizePath(path), NamedThemeScene);
        if (ResourceLoader.Load(path, "", ResourceLoader.CacheMode.Replace) is not PackedScene scene)
        {
            return $"loading {path} did not return a PackedScene";
        }

        Node root = scene.Instantiate();
        try
        {
            return root is Control { Theme: { } theme } ? RecoloredFailure(scene, theme, path) : $"{path} has no Control with a Theme at its root";
        }
        finally
        {
            root.Free();
        }
    }

    // Ledger's color is set to yellow, then the palette goes to green, stays, goes to blue, and back to green as an undo sets it.
    private static string RecoloredFailure(Resource saved, Theme theme, string path)
    {
        const ResourceSaver.SaverFlags takeOver = ResourceSaver.SaverFlags.ReplaceSubresourcePaths;
        Color green = new(0, 1, 0);
        Color blue = new(0, 0, 1);
        theme.SetColor("font_color", "Ledger", new Color(1, 1, 0));
        (string Step, Color Palette, string Hex, ResourceSaver.SaverFlags Flags)[] steps =
        [
            ("to green", green, "#00ff00", takeOver),
            ("saved again", green, "#00ff00", takeOver),
            ("to blue", blue, "#0000ff", takeOver),
            ("back to green", green, "#00ff00", ResourceSaver.SaverFlags.None),
        ];
        foreach ((string step, Color palette, string hex, ResourceSaver.SaverFlags flags) in steps)
        {
            theme.SetColor("blood", "Palette", palette);
            Error error = ResourceSaver.Save(saved, path, flags);
            string text = File.ReadAllText(ProjectSettings.GlobalizePath(path));
            string failure = Failures(
                error == Error.Ok ? "" : $"the save returned {error}",
                Judged(
                    text,
                    (text.Contains($"Colors.blood=\"{hex}\"", StringComparison.Ordinal), "does not hold the palette's color"),
                    (Occurrences(text, "\"{Palette.blood}\"") == 3, "does not name the palette's color three times"),
                    (text.Contains("Colors.font_color=\"#ffff00\"", StringComparison.Ordinal), "does not hold Ledger's own color")
                ),
                NamedThemeFailure(theme, palette, new Color(1, 1, 0))
            );
            if (failure.Length > 0)
            {
                return Labeled(step, failure);
            }
        }

        return "";
    }

    private static string SavedElsewhereFailure()
    {
        const string path = OutFolder + "theme-open.xres";
        const string copy = OutFolder + "theme-copy.xres";
        if (OpenedTheme(path) is not { } theme)
        {
            return $"loading {path} did not return a Theme";
        }

        File.WriteAllText(ProjectSettings.GlobalizePath(copy), NamedTheme);
        theme.SetColor("blood", "Palette", new Color(0, 1, 0));
        string text = System.Text.Encoding.UTF8.GetString(SaveAndRead(theme, copy));
        return Failures(
            Judged(
                text,
                (text.Contains("Colors.blood=\"#00ff00\"", StringComparison.Ordinal), "does not hold the palette's color"),
                (Occurrences(text, "\"{Palette.blood}\"") == 4, "does not name the palette's color four times")
            ),
            NamedThemeFailure(theme, new Color(1, 0, 0), new Color(1, 0, 0))
        );
    }

    private static string UnwrittenSaveFailure()
    {
        const string path = OutFolder + "held/theme.xres";
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(OutFolder + "held/"));
        if (OpenedTheme(path) is not { } theme)
        {
            return $"loading {path} did not return a Theme";
        }

        theme.SetColor("blood", "Palette", new Color(0, 1, 0));
        Error error = SavedOverAHeldFile(theme, ProjectSettings.GlobalizePath(path), path);
        return Failures(
            error == Error.Ok ? "the save over a held file returned Ok" : "",
            File.ReadAllText(ProjectSettings.GlobalizePath(path)) == NamedTheme ? "" : "the held file changed",
            NamedThemeFailure(theme, new Color(1, 0, 0), new Color(1, 0, 0))
        );
    }

    // The save can read the file and not replace it: Windows replaces no file another handle has open without sharing its
    // deletion, and elsewhere a folder that is not writable takes no new file.
    private static Error SavedOverAHeldFile(Theme theme, string file, string path)
    {
        const ResourceSaver.SaverFlags takeOver = ResourceSaver.SaverFlags.ReplaceSubresourcePaths;
        if (OperatingSystem.IsWindows())
        {
            using FileStream held = File.Open(file, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read);
            return ResourceSaver.Save(theme, path, takeOver);
        }

        string folder = Path.GetDirectoryName(file)!;
        UnixFileMode mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            return ResourceSaver.Save(theme, path, takeOver);
        }
        finally
        {
            File.SetUnixFileMode(folder, mode);
        }
    }

    // NamedTheme written to the path and loaded from it.
    private static Theme? OpenedTheme(string path)
    {
        File.WriteAllText(ProjectSettings.GlobalizePath(path), NamedTheme);
        return LoadedAgain(path);
    }

    private static Theme? LoadedAgain(string path) => ResourceLoader.Load(path, "", ResourceLoader.CacheMode.Replace) as Theme;

    // Saves NamedTheme's Theme, Ledger's color being blue and the palette's as given, and judges the text and what it loads as.
    private static string NamedSaveFailure(Theme theme, string path, string hex, Color palette)
    {
        string text = System.Text.Encoding.UTF8.GetString(SaveAndRead(theme, path));
        string failure = Judged(
            text,
            (text.Contains($"Colors.blood=\"{hex}\"", StringComparison.Ordinal), "does not hold the palette's new color"),
            (text.Contains("Name=\"Lead\" Colors.font_color=\"{Palette.blood}\"", StringComparison.Ordinal), "does not keep Lead's name"),
            (text.Contains("Name=\"Ledger\" Colors.font_color=\"#0000ff\"", StringComparison.Ordinal), "does not hold Ledger's own color"),
            (text.Contains("x:Key=\"Shared\" BgColor=\"{Palette.blood}\"", StringComparison.Ordinal), "does not keep the shared StyleBox's name"),
            (text.Contains("<StyleBoxFlat BgColor=\"{Palette.blood}\" />", StringComparison.Ordinal), "does not keep the in-place StyleBox's name")
        );
        if (failure.Length > 0)
        {
            return failure;
        }

        return LoadedAgain(path) is { } saved
            ? Labeled("as saved", NamedThemeFailure(saved, palette, new Color(0, 0, 1)))
            : $"loading the saved {path} did not return a Theme";
    }

    private static string NamedThemeFailure(Theme theme, Color palette, Color ledger)
    {
        Color lead = theme.GetColor("font_color", "Lead");
        Color own = theme.GetColor("font_color", "Ledger");
        return Failures(
            lead == palette ? "" : $"Lead's color is {lead}, not {palette}",
            own == ledger ? "" : $"Ledger's color is {own}, not {ledger}",
            BoxFailure("the shared StyleBox", theme.GetStylebox("normal", "Lead"), palette),
            BoxFailure("Ledger's normal", theme.GetStylebox("normal", "Ledger"), palette)
        );
    }

    // What Godot's Theme gives for each of GroupedTheme's items, Lead's color being the one expected.
    private static string GroupedThemeFailure(Theme theme, Color leadColor)
    {
        Color color = theme.GetColor("font_color", "Lead");
        int outline = theme.GetConstant("outline_size", "Lead");
        string bases = $"{theme.GetTypeVariationBase("Lead")}, {theme.GetTypeVariationBase("Ledger")}";
        StyleBox shared = theme.GetStylebox("normal", "Lead");
        return Failures(
            color == leadColor ? "" : $"Lead's color is {color}, not {leadColor}",
            outline == 3 ? "" : $"Lead's outline_size is {outline}, not 3",
            bases == "Label, Button" ? "" : $"the variation bases are {bases}",
            BoxFailure("Lead's normal", shared, new Color(0, 0, 1)),
            BoxFailure("Ledger's normal", theme.GetStylebox("normal", "Ledger"), new Color(0, 1, 0)),
            shared == theme.GetStylebox("hover", "Ledger") ? "" : "Ledger's hover is not Lead's StyleBox"
        );
    }

    private static string BoxFailure(string what, StyleBox box, Color expected) =>
        box is StyleBoxFlat flat && flat.BgColor == expected
            ? ""
            : $"{what} is {(box as StyleBoxFlat)?.BgColor.ToString() ?? box.GetClass()}, not {expected}";
}
