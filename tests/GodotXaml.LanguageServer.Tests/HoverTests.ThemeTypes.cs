using System.Text.Json;
using GodotXaml.Core.Diagnostics;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer.Tests;

public sealed partial class HoverTests
{
    private const string ThemeScene = """
        <Control xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="Root">
          <x:Resources>
            <Theme x:Key="T">
              <x:ThemeType Name="Primary" Base="Button" Styles.normal="{x:Null}" Colors.nope="1, 0, 0, 1" />
              <x:ThemeType Name="Label" />
            </Theme>
          </x:Resources>
        </Control>
        """;

    private const string ElementLine = "godot-xaml format element: https://github.com/leftos/godot-xaml/blob/main/docs/format/README.md";

    [Fact]
    public async Task XThemeTypeShowsTheFormatElement() =>
        await AssertThemeHoverAsync("x:ThemeType", "x:ThemeType", Markdown("x:ThemeType", ElementLine));

    [Theory]
    [InlineData("Name=\"Primary", "Name")]
    [InlineData("Base=\"Button", "Base")]
    public async Task AThemeTypesNameAndBaseShowTheFormatAttribute(string needle, string name) =>
        await AssertThemeHoverAsync(needle, name, Markdown(name, FormatLink));

    [Fact]
    public async Task AKnownItemShowsItsTypeAndDescription() =>
        await AssertThemeHoverAsync("Styles.normal", "Styles.normal", Markdown("StyleBox Styles.normal", ThemeItem("Button", "normal")));

    [Fact]
    public async Task AnUnknownItemShowsItsKindAndType() => await AssertThemeHoverAsync("Colors.nope", "Colors.nope", Markdown("Color Colors.nope"));

    [Theory]
    [InlineData("Base=\"Button", "Button", "Button", "BaseButton")]
    [InlineData("Name=\"Label", "Label", "Label", "Control")]
    public async Task ATypesEngineClassValueShowsTheClass(string needle, string name, string godotClass, string parent)
    {
        ClassDoc doc = Docs.Class(godotClass)!;

        await AssertThemeHoverAsync(needle, name, Markdown($"class {godotClass} : {parent}", doc.Brief!, doc.Description!));
    }

    [Fact]
    public async Task ATypeNameThatIsNoClassShowsNothing()
    {
        await using ServerHarness server = await OpenAsync(MetadataSeams.Pinned47, ThemeScene);
        int at = ThemeScene.IndexOf("Primary", StringComparison.Ordinal);

        JsonElement result = await HoverAsync(server, PositionOf(ThemeScene, at + 1));

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
        Assert.Equal(0, await server.ShutdownAndDrainAsync());
    }

    // Hovers inside the name's first occurrence after the needle and checks the markdown and the range.
    private static async Task AssertThemeHoverAsync(string needle, string name, string expected)
    {
        int found = ThemeScene.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(found >= 0, $"no {needle} in the scene");
        int start = ThemeScene.IndexOf(name, found, StringComparison.Ordinal);
        await using ServerHarness server = await OpenAsync(MetadataSeams.Pinned47, ThemeScene);

        JsonElement result = await HoverAsync(server, PositionOf(ThemeScene, start + 1));

        Assert.Equal(JsonValueKind.Object, result.ValueKind);
        Assert.Equal(expected, result.GetProperty("contents").GetProperty("value").GetString());
        Assert.Equal(new LspRange(PositionOf(ThemeScene, start), PositionOf(ThemeScene, start + name.Length)), RangeOf(result.GetProperty("range")));
        Assert.Equal(0, await server.ShutdownAndDrainAsync());
    }
}
