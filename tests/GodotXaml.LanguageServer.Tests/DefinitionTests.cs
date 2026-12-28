using System.Text.Json;
using System.Text.RegularExpressions;
using GodotXaml.Core.Diagnostics;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer.Tests;

/// <summary>
/// Go to definition of a theme item's name. In a document, '|' is the cursor and "[[...]]" the text the answer covers; neither
/// is part of the document.
/// </summary>
public sealed partial class DefinitionTests
{
    private const string ThemeUri = "untitled:Theme.xres";

    private const string SceneUri = "untitled:Scene.xscn";

    private const string Open = "<Theme xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\">\n";

    private const string Palette = "  <x:ThemeType Name=\"Palette\" [[Colors.blood]]=\"#880000\" />\n";

    private const string Card = "  <x:ThemeType Name=\"Card\" Colors.font_color=\"{Pal|ette.blood}\" />\n";

    [Theory]
    [InlineData(Open + Palette + Card + "</Theme>")]
    [InlineData(Open + Card + Palette + "</Theme>")]
    public async Task ANameOnATypesAttributeGoesToTheAttribute(string marked) => await AssertDefinitionAsync(ThemeUri, marked);

    [Theory]
    [InlineData(
        "  <x:ThemeType Name=\"Card\">\n    <x:ThemeType.Styles.hover>\n"
            + "      <StyleBoxFlat BgColor=\"{Pal|ette.blood}\" />\n    </x:ThemeType.Styles.hover>\n  </x:ThemeType>\n"
    )]
    [InlineData("  <x:Resources>\n    <StyleBoxFlat x:Key=\"Box\" BgColor=\"{Pal|ette.blood}\" />\n  </x:Resources>\n")]
    public async Task ANameOnAStyleGoesToTheAttribute(string user) => await AssertDefinitionAsync(ThemeUri, Open + Palette + user + "</Theme>");

    [Fact]
    public async Task ANameInAPropsValueGoesToTheAttribute() =>
        await AssertDefinitionAsync(ThemeUri, Open + Palette + "  <x:Prop Name=\"Card/colors/flat\" Value=\"{Pal|ette.blood}\" />\n</Theme>");

    [Fact]
    public async Task ANameOfAPropsItemGoesToThePropsName() =>
        await AssertDefinitionAsync(ThemeUri, Open + "  <x:Prop Name=\"[[Palette/colors/blood]]\" Value=\"#880000\" />\n" + Card + "</Theme>");

    [Fact]
    public async Task ANameOfANameGoesOneStep() =>
        await AssertDefinitionAsync(
            ThemeUri,
            Open
                + "  <x:ThemeType Name=\"Palette\" Colors.blood=\"#880000\" />\n"
                + "  <x:ThemeType Name=\"Card\" [[Colors.font_color]]=\"{Palette.blood}\" Colors.other=\"{Card.fo|nt_color}\" />\n</Theme>"
        );

    [Theory]
    [InlineData("[[Constants.edge]]=\"2\" FontSizes.edge=\"20\"", "Constants.a=\"{Sizes.ed|ge}\"")]
    [InlineData("Constants.edge=\"2\" [[FontSizes.edge]]=\"20\"", "FontSizes.a=\"{Sizes.ed|ge}\"")]
    public async Task AConstantAndAFontSizeOfOneNameAreTheirOwn(string sizes, string user) =>
        await AssertDefinitionAsync(ThemeUri, Open + $"  <x:ThemeType Name=\"Sizes\" {sizes} />\n  <x:ThemeType Name=\"Card\" {user} />\n</Theme>");

    [Theory]
    [InlineData("[[Colors.blood]]", "{Pal|ette.blood}", "Colors.blood", "{Palette.blood}")]
    [InlineData("Colors.blood", "{Palette.blood}", "[[Colors.blood]]", "{Pal|ette.blood}")]
    public async Task ANameGoesToTheItemOfItsOwnTheme(string first, string firstUser, string second, string secondUser) =>
        await AssertDefinitionAsync(
            SceneUri,
            "<Control xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" Name=\"Root\">\n  <x:Resources>\n"
                + Keyed("A", first, firstUser)
                + Keyed("B", second, secondUser)
                + "  </x:Resources>\n</Control>"
        );

    [Fact]
    public async Task OfTwoPropsTheLastIsTheItem() =>
        await AssertAgreedDefinitionAsync(
            Open + Prop("Palette/colors/blood", "#110000") + Prop("[[Palette/colors/blood]]", "#220000") + Card + "</Theme>"
        );

    [Theory]
    [InlineData(
        "  <x:Prop Name=\"[[Palette/colors/blood]]\" Value=\"#110000\" />\n" + "  <x:ThemeType Name=\"Palette\" Colors.blood=\"#220000\" />\n"
    )]
    [InlineData(
        "  <x:ThemeType Name=\"Palette\" [[Colors.blood]]=\"#110000\" />\n" + "  <x:Prop Name=\"Palette/colors/blood\" Value=\"#220000\" />\n"
    )]
    public async Task OfAPropAndATypeTheFirstIsTheItem(string settings) => await AssertAgreedDefinitionAsync(Open + settings + Card + "</Theme>");

    [Theory]
    [InlineData("  <x:Prop Name=\"[[Palette/colors/blood]]\" Value=\"#110000\" />\n" + "  <x:Prop Name=\"Palette/colors/blood\" />\n")]
    [InlineData("  <x:Prop Name=\"Palette/colors/blood\" />\n" + "  <x:ThemeType Name=\"Palette\" [[Colors.blood]]=\"#220000\" />\n")]
    public async Task APropWithoutAValueSetsNothing(string settings) => await AssertAgreedDefinitionAsync(Open + settings + Card + "</Theme>");

    [Fact]
    public async Task OfTwoTypesOfOneNameTheFirstIsTheItem() =>
        await AssertAgreedDefinitionAsync(Open + Palette + "  <x:ThemeType Name=\"Palette\" Colors.blood=\"#220000\" />\n" + Card + "</Theme>");

    [Fact]
    public async Task ATypeNameWrittenWithAnEntityIsFound() =>
        await AssertAgreedDefinitionAsync(
            Open
                + "  <x:ThemeType Name=\"A&amp;B\" [[Colors.x]]=\"#880000\" />\n"
                + "  <x:ThemeType Name=\"Card\" Colors.font_color=\"{A&am|p;B.x}\" />\n</Theme>"
        );

    [Theory]
    [InlineData("\"|{Palette.blood}\"")]
    [InlineData("\"{Palett|e.blood}\"")]
    [InlineData("\"{Palette.blood}|\"")]
    public async Task EveryCursorInTheValueHasTheSameAnswer(string value) =>
        await AssertDefinitionAsync(ThemeUri, Open + Palette + $"  <x:ThemeType Name=\"Card\" Colors.font_color={value} />\n</Theme>");

    [Theory]
    [InlineData("Colors.font_|color=\"{Palette.blood}\"")]
    [InlineData("Colors.font_color=\"#88|0000\"")]
    [InlineData("Colors.font_color=\"{Palette.no|ne}\"")]
    [InlineData("Styles.normal=\"{Bo|x.a}\"")]
    public async Task ACursorOnNoThemeNameHasNoAnswer(string attribute)
    {
        string marked =
            Open
            + "  <x:Resources>\n    <StyleBoxFlat x:Key=\"Box.a\" />\n  </x:Resources>\n"
            + "  <x:ThemeType Name=\"Palette\" Colors.blood=\"#880000\" />\n"
            + $"  <x:ThemeType Name=\"Card\" {attribute} />\n</Theme>";

        JsonElement result = await AskAsync(ThemeUri, Read(marked));

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Theory]
    [InlineData("  <x:ThemeType Name=\"Card\" Colors.font_color=\"{Pal|ette.blood}\"")]
    [InlineData("  <x:ThemeType Name=\"Card\" Colors.font_color=\"{Pal|ette.blood}")]
    [InlineData("  <x:ThemeType Name=\"Card\" Colors.font_color=\"{Pal|ette.blood} />\n</Theme>")]
    public async Task ABrokenDocumentAnswersWithoutFailing(string broken)
    {
        JsonElement result = await AskAsync(ThemeUri, Read(Open + Palette + broken));

        Assert.True(result.ValueKind is JsonValueKind.Object or JsonValueKind.Null);
    }

    [Fact]
    public async Task ADocumentNotOpenHasNoAnswer()
    {
        await using ServerHarness server = new(MetadataSeams.Pinned47);
        await server.InitializeAsync();

        JsonElement result = await DefinitionAsync(server, ThemeUri, new LspPosition(0, 0));

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
        Assert.Equal(0, await server.ShutdownAndDrainAsync());
    }

    // A type the context lacks fails only in a NativeAOT build, where nothing reflects over it instead.
    [Fact]
    public void TheJsonContextWritesAndReadsEveryNewMessage()
    {
        LspPosition position = new(1, 2);

        AssertRoundTrip(
            new DefinitionParams(new TextDocumentIdentifier(ThemeUri), position),
            """{"textDocument":{"uri":"untitled:Theme.xres"},"position":{"line":1,"character":2}}"""
        );
        AssertRoundTrip(
            new Location(ThemeUri, new LspRange(position, position)),
            """{"uri":"untitled:Theme.xres","range":{"start":{"line":1,"character":2},"end":{"line":1,"character":2}}}"""
        );
    }

    private static string Keyed(string key, string item, string user) =>
        $"    <Theme x:Key=\"{key}\">\n      <x:ThemeType Name=\"Palette\" {item}=\"#880000\" />\n"
        + $"      <x:ThemeType Name=\"Card\" Colors.font_color=\"{user}\" />\n    </Theme>\n";

    private static string Prop(string name, string value) => $"  <x:Prop Name=\"{name}\" Value=\"{value}\" />\n";

    private static void AssertRoundTrip<T>(T message, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(message, typeof(T), LspJsonContext.Default));
        object? read = JsonSerializer.Deserialize(json, typeof(T), LspJsonContext.Default);
        Assert.Equal(json, JsonSerializer.Serialize(read, typeof(T), LspJsonContext.Default));
    }

    private static Marked Read(string marked)
    {
        int cursor = marked.IndexOf('|', StringComparison.Ordinal);
        string text = marked.Remove(cursor, 1);
        int start = text.IndexOf("[[", StringComparison.Ordinal);
        if (start < 0)
        {
            return new Marked(text, cursor, 0, "");
        }

        int end = text.IndexOf("]]", StringComparison.Ordinal);
        string target = text[(start + 2)..end];
        cursor -=
            cursor > end ? 4
            : cursor > start ? 2
            : 0;
        return new Marked(text.Remove(end, 2).Remove(start, 2), cursor, start, target);
    }

    private static async Task AssertDefinitionAsync(string uri, string marked)
    {
        Marked document = Read(marked);
        JsonElement result = await AskAsync(uri, document);
        AssertLocation(uri, document, result);
    }

    // As AssertDefinitionAsync, and the value written at the range is the one hover shows for the name.
    private static async Task AssertAgreedDefinitionAsync(string marked)
    {
        Marked document = Read(marked);
        await using ServerHarness server = await OpenAsync(ThemeUri, document.Text);
        LspPosition cursor = PositionOf(document.Text, document.Cursor);

        JsonElement result = await DefinitionAsync(server, ThemeUri, cursor);
        JsonElement hover = await server.RequestObjectAsync("textDocument/hover", Parameters(ThemeUri, cursor));

        AssertLocation(ThemeUri, document, result);
        Match written = WrittenValue().Match(document.Text[(document.Start + document.Target.Length)..]);
        Assert.True(written.Success, "no value after the target");
        Assert.EndsWith("\n\n" + written.Groups[1].Value, hover.GetProperty("contents").GetProperty("value").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, await server.ShutdownAndDrainAsync());
    }

    // What follows an attribute's name or a Name's text, up to the value it sets.
    [GeneratedRegex("""^(?:="|" Value=")([^"]*)(?=")""", RegexOptions.CultureInvariant)]
    private static partial Regex WrittenValue();

    private static void AssertLocation(string uri, Marked document, JsonElement result)
    {
        Assert.Equal(JsonValueKind.Object, result.ValueKind);
        Assert.Equal(uri, result.GetProperty("uri").GetString());
        LineMap lines = new(document.Text);
        int start = OffsetOf(lines, result.GetProperty("range").GetProperty("start"));
        int end = OffsetOf(lines, result.GetProperty("range").GetProperty("end"));
        Assert.Equal((document.Start, document.Target), (start, document.Text[start..end]));
    }

    private static int OffsetOf(LineMap lines, JsonElement position) =>
        lines.Offset(new LinePosition(position.GetProperty("line").GetInt32(), position.GetProperty("character").GetInt32()));

    private static async Task<JsonElement> AskAsync(string uri, Marked document)
    {
        await using ServerHarness server = await OpenAsync(uri, document.Text);

        JsonElement result = await DefinitionAsync(server, uri, PositionOf(document.Text, document.Cursor));

        Assert.Equal(0, await server.ShutdownAndDrainAsync());
        return result;
    }

    private static async Task<ServerHarness> OpenAsync(string uri, string text)
    {
        ServerHarness server = new(MetadataSeams.Pinned47);
        await server.InitializeAsync();
        await server.OpenAsync(uri, 1, text);
        await server.NextAsync(server.Published, "the didOpen publish");
        return server;
    }

    private static Task<JsonElement> DefinitionAsync(ServerHarness server, string uri, LspPosition position) =>
        server.RequestObjectAsync("textDocument/definition", Parameters(uri, position));

    private static JsonElement Parameters(string uri, LspPosition position) =>
        JsonSerializer.SerializeToElement(
            new { textDocument = new { uri }, position = new { line = position.Line, character = position.Character } }
        );

    private static LspPosition PositionOf(string text, int offset)
    {
        LinePosition position = new LineMap(text).ZeroBased(offset);
        return new LspPosition(position.Line, position.Column);
    }

    // A document without its marks, the cursor's offset, and the text the answer covers with its start.
    private sealed record Marked(string Text, int Cursor, int Start, string Target);
}
