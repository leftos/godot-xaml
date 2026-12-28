using System;
using System.IO;
using Godot;

namespace GodotXaml.AddonChecks;

// The checks of a Theme written grouped by type.
public partial class Checks
{
    private const string LeadComment = "<!-- about Lead -->";
    private const string LedgerNormal =
        "    <x:ThemeType.Styles.normal>\n      <StyleBoxFlat BgColor=\"0, 1, 0, 1\" />\n    </x:ThemeType.Styles.normal>\n";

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
            (text.Contains("Colors.font_color=\"0, 1, 0, 1\"", StringComparison.Ordinal), "does not hold the new color"),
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
