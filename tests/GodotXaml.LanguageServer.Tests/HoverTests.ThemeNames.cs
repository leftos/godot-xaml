using System.Text.Json;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer.Tests;

public sealed partial class HoverTests
{
    private const string NamesScene = """
        <Control xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="Root">
          <x:Resources>
            <StyleBoxFlat x:Key="Box.a" />
            <Theme x:Key="T">
              <x:ThemeType Name="Palette" Colors.blood="#880000" />
              <x:ThemeType Name="Sizes" Constants.edge="2" />
              <x:ThemeType Name="Card" Colors.font_color="{Palette.blood}"
                Colors.other="{Card.font_color}" Colors.gone="{Palette.none}" Styles.normal="{Box.a}">
                <x:ThemeType.Styles.hover>
                  <StyleBoxFlat BorderWidthTop="{Sizes.edge}" />
                </x:ThemeType.Styles.hover>
              </x:ThemeType>
              <x:Prop Name="Card/colors/flat" Value="{Palette.blood} " />
            </Theme>
          </x:Resources>
        </Control>
        """;

    [Theory]
    [InlineData("font_color=\"", "{Palette.blood}", "Color", "#880000")]
    [InlineData("BorderWidthTop=\"", "{Sizes.edge}", "int", "2")]
    [InlineData("Value=\"", "{Palette.blood} ", "Color", "#880000")]
    public async Task AThemeNameShowsItsTypeAndValue(string needle, string written, string type, string value) =>
        await AssertNameHoverAsync(needle, written, Markdown($"{written.Trim()}: {type}", value));

    [Fact]
    public async Task ANameOfANameShowsTheNextNameAndTheValue() =>
        await AssertNameHoverAsync("other=\"", "{Card.font_color}", Markdown("{Card.font_color}: Color", "{Palette.blood}, #880000"));

    [Fact]
    public async Task ANameOfNoItemShowsNothing()
    {
        await using ServerHarness server = await OpenAsync(MetadataSeams.Pinned47, NamesScene);
        int at = NamesScene.IndexOf("{Palette.none}", StringComparison.Ordinal);

        JsonElement result = await HoverAsync(server, PositionOf(NamesScene, at + 1));

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
        Assert.Equal(0, await server.ShutdownAndDrainAsync());
    }

    [Fact]
    public async Task ADottedKeyInAnObjectSlotShowsTheEntrysClass() =>
        await AssertNameHoverAsync("normal=\"", "{Box.a}", Markdown("{Box.a}: StyleBoxFlat"));

    [Theory]
    [InlineData("<x:ThemeType Name=\"Card\" Colors.font_color=\"{Palette.blood}")]
    [InlineData("<x:ThemeType Name=\"Card\" Colors.font_color=\"{Palette.blood}\"")]
    public async Task ABrokenDocumentHoversWithoutFailing(string broken)
    {
        string text =
            "<Theme xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\">\n"
            + "  <x:ThemeType Name=\"Palette\" Colors.blood=\"#880000\" />\n  "
            + broken;
        await using ServerHarness server = await OpenAsync(MetadataSeams.Pinned47, text);
        int at = text.IndexOf("{Palette", StringComparison.Ordinal);

        JsonElement result = await HoverAsync(server, PositionOf(text, at + 1));

        Assert.True(result.ValueKind is JsonValueKind.Object or JsonValueKind.Null);
        Assert.Equal(0, await server.ShutdownAndDrainAsync());
    }

    // Hovers inside the value that follows the needle and checks the markdown and the range.
    private static async Task AssertNameHoverAsync(string needle, string written, string expected)
    {
        int found = NamesScene.IndexOf(needle + written, StringComparison.Ordinal);
        Assert.True(found >= 0, $"no {needle}{written} in the scene");
        int start = found + needle.Length;
        await using ServerHarness server = await OpenAsync(MetadataSeams.Pinned47, NamesScene);

        JsonElement result = await HoverAsync(server, PositionOf(NamesScene, start + 1));

        Assert.Equal(JsonValueKind.Object, result.ValueKind);
        Assert.Equal(expected, result.GetProperty("contents").GetProperty("value").GetString());
        Assert.Equal(
            new LspRange(PositionOf(NamesScene, start), PositionOf(NamesScene, start + written.Length)),
            RangeOf(result.GetProperty("range"))
        );
        Assert.Equal(0, await server.ShutdownAndDrainAsync());
    }
}
