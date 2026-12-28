using System.Text.Json;
using GodotXaml.Core.Xscn;

namespace GodotXaml.LanguageServer.Tests;

public sealed partial class CompletionTests
{
    private const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#880000\" Colors.bone=\"#eeeecc\" />";

    private const string Sizes = "<x:ThemeType Name=\"Sizes\" Constants.body=\"16\" FontSizes.body=\"24\" />";

    private static readonly string[] PaletteNames = ["{Palette.blood}", "{Palette.bone}"];

    [Theory]
    [InlineData("")]
    [InlineData("{Pal")]
    public async Task AColorItemOffersTheThemesColors(string typed)
    {
        string source = Theme($"<x:ThemeType Name=\"Card\" Colors.font_color=\"{typed}|\" />\n  {Palette}");

        JsonElement result = await CompleteThemeAsync(source);

        Assert.Equal(PaletteNames, Labels(result));
        Assert.Equal("#880000", Item(result, "{Palette.blood}").GetProperty("detail").GetString());
        Assert.Equal(16, Item(result, "{Palette.blood}").GetProperty("kind").GetInt32());
        AssertEveryEdit(result, WholeValue(source));
    }

    [Theory]
    [InlineData("Constants.x", "16")]
    [InlineData("FontSizes.x", "24")]
    public async Task ANumberItemOffersItsOwnKind(string attribute, string detail)
    {
        string source = Theme($"{Sizes}\n  <x:ThemeType Name=\"Card\" {attribute}=\"|\" />");

        JsonElement result = await CompleteThemeAsync(source);

        Assert.Equal(["{Sizes.body}"], Labels(result));
        Assert.Equal(detail, Item(result, "{Sizes.body}").GetProperty("detail").GetString());
        Assert.Equal(12, Item(result, "{Sizes.body}").GetProperty("kind").GetInt32());
        AssertNameReads(source, "{Sizes.body}", XscnDocumentKind.Resource);
    }

    [Theory]
    [InlineData("BgColor", "{Palette.blood}")]
    [InlineData("BorderWidthTop", "{Sizes.body}")]
    public async Task AStyleBoxInPlaceOffersByItsPropertysType(string property, string name)
    {
        string source = Theme(
            $"{Palette}\n  {Sizes}\n  <x:ThemeType Name=\"Card\">\n    <x:ThemeType.Styles.normal>\n"
                + $"      <StyleBoxFlat {property}=\"|\" />\n    </x:ThemeType.Styles.normal>\n  </x:ThemeType>"
        );

        JsonElement result = await CompleteThemeAsync(source);

        Assert.Contains(name, Labels(result));
        AssertNameReads(source, name, XscnDocumentKind.Resource);
    }

    [Fact]
    public async Task AnEntryOfARootThemeOffersItsColors()
    {
        string source = Theme($"<x:Resources>\n    <StyleBoxFlat x:Key=\"Box\" BgColor=\"|\" />\n  </x:Resources>\n  {Palette}");

        JsonElement result = await CompleteThemeAsync(source);

        Assert.Equal(PaletteNames, Labels(result));
        AssertNameReads(source, "{Palette.blood}", XscnDocumentKind.Resource);
    }

    [Fact]
    public async Task AnEntryBesideAScenesThemeOffersNothing()
    {
        JsonElement result = await CompleteAsync(
            Root(
                $"<x:Resources>\n    <Theme x:Key=\"T\">\n      {Palette}\n    </Theme>\n"
                    + "    <StyleBoxFlat x:Key=\"Box\" BgColor=\"|\" />\n  </x:Resources>"
            ),
            seams: MetadataSeams.Pinned47
        );

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Fact]
    public async Task TheDefaultFontSizeOffersConstants()
    {
        string source = $"<Theme xmlns:x=\"{FormatNamespace}\" DefaultFontSize=\"|\">\n  {Sizes}\n</Theme>\n";

        JsonElement result = await CompleteThemeAsync(source);

        Assert.Equal(["{Sizes.body}"], Labels(result));
        Assert.Equal("16", Item(result, "{Sizes.body}").GetProperty("detail").GetString());
        AssertNameReads(source, "{Sizes.body}", XscnDocumentKind.Resource);
    }

    [Fact]
    public async Task ANodesColorOffersNoNames()
    {
        JsonElement result = await CompleteAsync(Root("<Control Name=\"C\" Modulate=\"|\" />"), seams: MetadataSeams.Pinned47);

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Fact]
    public async Task AnEnumInAThemeOffersItsMembersOnly()
    {
        string source = Theme($"{Sizes}\n  <x:Resources>\n    <StyleBoxTexture x:Key=\"Box\" AxisStretchHorizontal=\"|\" />\n  </x:Resources>");

        List<string> labels = Labels(await CompleteThemeAsync(source));

        Assert.Equal(["Stretch", "Tile", "TileFit"], labels);
    }

    [Fact]
    public async Task TheItemItselfAndItemsThatLeadToItAreNotOffered()
    {
        string card =
            "<x:ThemeType Name=\"Card\" Colors.a=\"{Palette.blood}|\" Colors.b=\"{Card.a}\" Colors.c=\"{Card.b}\" "
            + "Colors.d=\"{Palette.bone}\" />";

        JsonElement result = await CompleteThemeAsync(Theme($"{Palette}\n  {card}"));

        Assert.Equal(["{Card.d}", .. PaletteNames], Labels(result));
        Assert.Equal("#eeeecc", Item(result, "{Card.d}").GetProperty("detail").GetString());
    }

    [Fact]
    public async Task OnlyItemsANameCanSayOfTheKindsTypeAreOffered()
    {
        string source = Theme(
            "<x:Prop Name=\"Flat/colors/red\" Value=\"Color(1, 0, 0, 1)\" />\n  <x:Prop Name=\"Flat/colors/bad\" Value=\"5\" />\n"
                + "  <x:Prop Name=\"My Type/colors/x\" Value=\"Color(1, 0, 0, 1)\" />\n"
                + "  <x:ThemeType Name=\"Card\" Colors.font_color=\"|\" />"
        );

        JsonElement result = await CompleteThemeAsync(source);

        Assert.Equal(["{Flat.red}"], Labels(result));
    }

    [Theory]
    [InlineData("|", "#000000", "{Entry.one}")]
    [InlineData("#000000", "|", "{Node.two}")]
    public async Task EachThemeOffersItsOwnItems(string inEntry, string inNode, string name)
    {
        string source = Root(
            "<x:Resources>\n    <Theme x:Key=\"T\">\n      <x:ThemeType Name=\"Entry\" Colors.one=\"#111111\" />\n"
                + $"      <x:ThemeType Name=\"Card\" Colors.font_color=\"{inEntry}\" />\n    </Theme>\n  </x:Resources>\n"
                + "  <Control.Theme>\n    <Theme>\n      <x:ThemeType Name=\"Node\" Colors.two=\"#222222\" />\n"
                + $"      <x:ThemeType Name=\"Card\" Colors.font_color=\"{inNode}\" />\n    </Theme>\n  </Control.Theme>"
        );

        JsonElement result = await CompleteAsync(source, seams: MetadataSeams.Pinned47);

        Assert.Equal([name], Labels(result));
        AssertNameReads(source, name, XscnDocumentKind.Scene);
    }

    [Theory]
    [InlineData("<x:ThemeType Name=\"Card\" Colors.font_color=\"{Pal|")]
    [InlineData("<x:ThemeType Name=\"Card\" Colors.font_color=\"|\"")]
    [InlineData("<x:ThemeType Name=\"Card\">\n    <x:ThemeType.Styles.normal>\n      <StyleBoxFlat BgColor=\"{|")]
    public async Task ABrokenDocumentStillOffersTheNames(string broken)
    {
        JsonElement result = await CompleteThemeAsync(Theme($"{Palette}\n  {broken}"));

        Assert.Equal(PaletteNames, Labels(result));
    }

    // Nothing follows the cursor, so every element still open ends where the text does.
    [Theory]
    [InlineData("<x:ThemeType Name=\"Card\" Colors.font_color=\"|")]
    [InlineData("<x:ThemeType Name=\"Card\">\n    <x:ThemeType.Styles.normal>\n      <StyleBoxFlat BgColor=\"|")]
    public async Task ATextThatEndsAtTheCursorStillOffersTheNames(string typed)
    {
        JsonElement result = await CompleteThemeAsync($"<Theme xmlns:x=\"{FormatNamespace}\">\n  {Palette}\n  {typed}");

        Assert.Equal(PaletteNames, Labels(result));
    }

    [Fact]
    public async Task AThemeClosedBeforeTheCursorOffersNothing()
    {
        JsonElement result = await CompleteAsync(
            Root(
                $"<Control Name=\"A\">\n    <Control.Theme>\n      <Theme>\n        {Palette}\n      </Theme>\n"
                    + "    </Control.Theme>\n  </Control>\n  <Control Name=\"B\" Modulate=\"|\" />"
            ),
            seams: MetadataSeams.Pinned47
        );

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    private static Task<JsonElement> CompleteThemeAsync(string source) => CompleteAsync(source, ResourceUri, seams: MetadataSeams.Pinned47);

    // The reader, the other judge of the same rule, takes the offered name at the cursor.
    private static void AssertNameReads(string source, string name, XscnDocumentKind kind)
    {
        XscnParseResult result = XscnParser.Parse(source.Replace("|", name, StringComparison.Ordinal), kind, Metadata);

        Assert.DoesNotContain(result.Diagnostics, d => d.Code is "GX0129" or "GX0105");
    }
}
