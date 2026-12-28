using System.Collections.Frozen;

namespace GodotXaml.Core.Themes;

// The type variations Godot's default theme has (scene/theme/default_theme.cpp), which a project uses without declaring them.
internal static class GodotDefaultVariations
{
    public static FrozenSet<string> Names { get; } =
        new[]
        {
            "FlatButton",
            "FlatMenuButton",
            "HeaderSmall",
            "HeaderMedium",
            "HeaderLarge",
            "GraphNodeTitleLabel",
            "GraphFrameTitleLabel",
            "TooltipPanel",
            "TooltipLabel",
        }.ToFrozenSet(StringComparer.Ordinal);
}
