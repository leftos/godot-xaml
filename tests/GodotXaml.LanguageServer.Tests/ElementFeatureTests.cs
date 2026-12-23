using System.Text.Json;
using GodotXaml.Core.Diagnostics;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer.Tests;

public sealed class ElementFeatureTests
{
    private const string Uri = "untitled:Scene.xscn";

    // The cursor is the '|', which is not in the document; the answer is each marked text with its start.
    [Theory]
    [InlineData("<But|ton Name=\"B\">\n</Button>", "0:1 Button", "1:2 Button")]
    [InlineData("<Button Name=\"B\">\n</But|ton>", "0:1 Button", "1:2 Button")]
    [InlineData("<|Button></Button>", "0:1 Button", "0:10 Button")]
    [InlineData("<Button|></Button>", "0:1 Button", "0:10 Button")]
    [InlineData("<Control>\n  <x:Re|sources>\n  </x:Resources>\n</Control>", "1:3 x:Resources", "2:4 x:Resources")]
    [InlineData("<Control><Con|trol></Control></Control>", "0:10 Control", "0:20 Control")]
    [InlineData("<Control>\n  <La|bel />\n</Control>", "1:3 Label")]
    [InlineData("<Control>\n  <La|bel", "1:3 Label")]
    public async Task ACursorOnATagsNameMarksTheElementsNames(string marked, params string[] expected)
    {
        (string text, LspPosition position) = Cursor(marked);

        JsonElement result = await AskAsync(text, "textDocument/documentHighlight", new { textDocument = new { uri = Uri }, position });

        Assert.All(result.EnumerateArray(), h => Assert.Equal(1, h.GetProperty("kind").GetInt32()));
        Assert.Equal(expected, result.EnumerateArray().Select(h => Describe(text, h.GetProperty("range"))));
    }

    [Theory]
    [InlineData("<Button Name=\"But|ton\">\n</Button>")]
    [InlineData("<Button Na|me=\"B\">\n</Button>")]
    [InlineData("<Button>But|ton</Button>")]
    [InlineData("<Button><!-- <But|ton> --></Button>")]
    [InlineData("<Control></But|ton></Control>")]
    [InlineData("|")]
    public async Task ACursorOffATagsNameMarksNothing(string marked)
    {
        (string text, LspPosition position) = Cursor(marked);

        JsonElement result = await AskAsync(text, "textDocument/documentHighlight", new { textDocument = new { uri = Uri }, position });

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    // The cursor is the '|', just past the typed character; the answer is what is inserted there.
    [Theory]
    [InlineData("<Control Name=\"R\">\n  <Button>|\n</Control>", "</Button>")]
    [InlineData("<Control>\n  <x:Resources>|\n</Control>", "</x:Resources>")]
    [InlineData("<Button Text=\"a > b\">|", "</Button>")]
    // The end tags after the cursor close the outer elements of the same name, not the one typed.
    [InlineData("<Control Name=\"R\">\n  <Control>|\n</Control>", "</Control>")]
    [InlineData("<Control><Control><Control>|</Control></Control>", "</Control>")]
    [InlineData("<Control>\n  <Button>|\n  <Button></Button>\n</Control>", "</Button>")]
    public async Task AGreaterThanThatEndsAStartTagInsertsItsEndTag(string marked, string expected) => await AssertInsertAsync(marked, ">", expected);

    [Theory]
    [InlineData("<Button />|")]
    [InlineData("<Button Text=\"a>|")]
    [InlineData("<Control>\n  <Button Text=\"a>|\n</Control>")]
    [InlineData("<Button>|</Button>")]
    [InlineData("<Control><Control>|</Control></Control>")]
    // An element left unclosed further out does not take the typed one's end tag.
    [InlineData("<Control><Panel><Button>|</Button></Control>")]
    [InlineData("<!-- <a>| -->")]
    [InlineData("<Control><![CDATA[<a>|]]></Control>")]
    [InlineData("<Control><!-- a -->|")]
    [InlineData("<Control><Button></Button>|")]
    [InlineData("<Control>a >|")]
    [InlineData("<>|")]
    [InlineData("<Button></>|")]
    [InlineData("<Label Text=\"Press <Enter>|\" />")]
    public async Task AGreaterThanElsewhereInsertsNothing(string marked) => await AssertInsertAsync(marked, ">", null);

    [Theory]
    [InlineData("<Button Name=\"B\">\n  </|", "Button>")]
    [InlineData("<Control>\n  <Label />\n  <Button></Button>\n</|", "Control>")]
    [InlineData("<Control>\n  <x:Resources>\n  </|\n</Control>", "x:Resources>")]
    [InlineData("<Control>\n  <Control>\n  </|\n</Control>", "Control>")]
    // The client's own bracket closing put the '>' there.
    [InlineData("<Button></|>", "Button")]
    public async Task ASlashThatStartsAnEndTagInsertsTheRest(string marked, string expected) => await AssertInsertAsync(marked, "/", expected);

    [Theory]
    [InlineData("<Label /|")]
    [InlineData("</|")]
    [InlineData("<Control></Control></|")]
    [InlineData("<Control>\n</|\n</Control>")]
    [InlineData("<Control></|Control>")]
    [InlineData("<Control Name=\"</|")]
    [InlineData("<Control>\n  <Label Text=\"</b></|\" />\n</Control>")]
    [InlineData("<Control><!-- </| -->")]
    [InlineData("<Control>a/|")]
    public async Task ASlashElsewhereInsertsNothing(string marked) => await AssertInsertAsync(marked, "/", null);

    [Fact]
    public async Task APositionThatDoesNotFollowTheTypedCharacterInsertsNothing() => await AssertInsertAsync("<Button>|", "/", null);

    [Theory]
    [InlineData(
        "<Control Name=\"R\">\n<Button Name=\"B\">\n<Button.Theme><Theme /></Button.Theme>\n</Button>\n<Label Name=\"L\" />\n"
            + "<Panel Name=\"P\"\nVisible=\"True\" />\n</Control>",
        "0-6",
        "1-2",
        "5-6"
    )]
    // No line lies between the tags.
    [InlineData("<Control>\n</Control>")]
    [InlineData("<Control></Control>")]
    // An unclosed element has no range of its own and leaves the one around it whole.
    [InlineData("<Control>\n<Button>\n\n</Control>", "0-2")]
    [InlineData("<Control>\n<Button Text=\"a>\n\n</Control>", "0-2")]
    [InlineData("<Control>\n\n")]
    [InlineData("")]
    public async Task AnElementFoldsUpToTheLineBeforeItsEndTag(string text, params string[] expected)
    {
        JsonElement result = await AskAsync(text, "textDocument/foldingRange", new { textDocument = new { uri = Uri } });

        Assert.Equal(expected, result.EnumerateArray().Select(r => $"{r.GetProperty("startLine").GetInt32()}-{r.GetProperty("endLine").GetInt32()}"));
    }

    [Theory]
    [InlineData("textDocument/documentHighlight")]
    [InlineData("textDocument/foldingRange")]
    [InlineData("textDocument/onTypeFormatting")]
    public async Task ADocumentNotOpenHasNoAnswer(string method)
    {
        JsonElement result = await AskAsync(
            null,
            method,
            new
            {
                textDocument = new { uri = Uri },
                position = new { line = 0, character = 0 },
                ch = ">",
            }
        );

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    // A type the context lacks fails only in a NativeAOT build, where nothing reflects over it instead.
    [Fact]
    public void TheJsonContextWritesAndReadsEveryNewMessage()
    {
        TextDocumentIdentifier document = new(Uri);
        LspPosition position = new(1, 2);

        AssertRoundTrip(
            new DocumentHighlightParams(document, position),
            """{"textDocument":{"uri":"untitled:Scene.xscn"},"position":{"line":1,"character":2}}"""
        );
        AssertRoundTrip(
            new DocumentHighlight[] { new(new LspRange(position, position), DocumentHighlightKind.Text) },
            """[{"range":{"start":{"line":1,"character":2},"end":{"line":1,"character":2}},"kind":1}]"""
        );
        AssertRoundTrip(
            new DocumentOnTypeFormattingParams(document, position, "/", null),
            """{"textDocument":{"uri":"untitled:Scene.xscn"},"position":{"line":1,"character":2},"ch":"/"}"""
        );
        AssertRoundTrip(new DocumentOnTypeFormattingOptions(">", ["/"]), """{"firstTriggerCharacter":"\u003E","moreTriggerCharacter":["/"]}""");
        AssertRoundTrip(new FoldingRangeParams(document), """{"textDocument":{"uri":"untitled:Scene.xscn"}}""");
        AssertRoundTrip(new FoldingRange[] { new(0, 6) }, """[{"startLine":0,"endLine":6}]""");
    }

    private static async Task AssertInsertAsync(string marked, string typed, string? expected)
    {
        (string text, LspPosition position) = Cursor(marked);
        var options = new { tabSize = 2, insertSpaces = true };

        JsonElement result = await AskAsync(
            text,
            "textDocument/onTypeFormatting",
            new
            {
                textDocument = new { uri = Uri },
                position,
                ch = typed,
                options,
            }
        );

        if (expected is null)
        {
            Assert.Equal(JsonValueKind.Null, result.ValueKind);
            return;
        }

        JsonElement edit = Assert.Single(result.EnumerateArray());
        Assert.Equal(expected, edit.GetProperty("newText").GetString());
        Assert.Equal(new LspRange(position, position), edit.GetProperty("range").Deserialize<LspRange>(Web));
    }

    private static void AssertRoundTrip<T>(T message, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(message, typeof(T), LspJsonContext.Default));
        object? read = JsonSerializer.Deserialize(json, typeof(T), LspJsonContext.Default);
        Assert.Equal(json, JsonSerializer.Serialize(read, typeof(T), LspJsonContext.Default));
    }

    private static (string Text, LspPosition Position) Cursor(string marked)
    {
        int offset = marked.IndexOf('|', StringComparison.Ordinal);
        string text = marked.Remove(offset, 1);
        LinePosition position = new LineMap(text).ZeroBased(offset);
        return (text, new LspPosition(position.Line, position.Column));
    }

    // The camelCase keys an LSP client sends, which the serializer's defaults would not write for the server's own records.
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static async Task<JsonElement> AskAsync(string? text, string method, object parameters)
    {
        await using ServerHarness server = new();
        await server.InitializeAsync();
        if (text is not null)
        {
            await server.OpenAsync(Uri, 1, text);
        }

        JsonElement result = await server.RequestObjectAsync(method, JsonSerializer.SerializeToElement(parameters, Web));

        Assert.Equal(0, await server.ShutdownAndDrainAsync());
        return result;
    }

    private static string Describe(string text, JsonElement range)
    {
        LineMap lines = new(text);
        int start = OffsetOf(lines, range.GetProperty("start"));
        LinePosition position = lines.ZeroBased(start);
        return $"{position.Line}:{position.Column} {text[start..OffsetOf(lines, range.GetProperty("end"))]}";
    }

    private static int OffsetOf(LineMap lines, JsonElement position) =>
        lines.Offset(new LinePosition(position.GetProperty("line").GetInt32(), position.GetProperty("character").GetInt32()));
}
