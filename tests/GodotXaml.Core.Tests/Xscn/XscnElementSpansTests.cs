using System.Collections.Immutable;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

public sealed class XscnElementSpansTests
{
    [Fact]
    public void ElementsComeInTheOrderTheyStartWithBothNamesAndTheWholeElement()
    {
        const string text = "<Control Name=\"R\">\n  <x:Resources></x:Resources >\n  <Label />\n</Control>";

        ImmutableArray<XscnElementSpan> elements = XscnElementSpans.Read(text);

        Assert.Equal(3, elements.Length);
        Assert.Equal(new XscnElementSpan(new TextSpan(1, 7), new TextSpan(text.Length - 8, 7), new TextSpan(0, text.Length), false), elements[0]);
        Assert.Equal(["Control|Control|" + text, "x:Resources|x:Resources|<x:Resources></x:Resources >", "Label|/|<Label />"], Describe(text));
    }

    [Theory]
    // A '>' or a tag in an attribute value, in either quote.
    [InlineData("<A T=\"x > y\"></A>", "A|A|<A T=\"x > y\"></A>")]
    [InlineData("<A T='\">/>'/>", "A|/|<A T='\">/>'/>")]
    // What looks like a tag in a comment, CDATA, a processing instruction or a declaration.
    [InlineData("<A><!-- <B> --></A>", "A|A|<A><!-- <B> --></A>")]
    [InlineData("<A><![CDATA[</A><B>]]></A>", "A|A|<A><![CDATA[</A><B>]]></A>")]
    [InlineData("<?xml <B> ?><A/>", "A|/|<A/>")]
    [InlineData("<!DOCTYPE A><A/>", "A|/|<A/>")]
    // The same name nested.
    [InlineData("<A><A></A></A>", "A|A|<A><A></A></A>", "A|A|<A></A>")]
    public void TagsAreFoundOnlyWhereTheTextHoldsMarkup(string text, params string[] expected) => Assert.Equal(expected, Describe(text));

    [Theory]
    // An unclosed element ends before the end tag of the one around it, or at the end.
    [InlineData("<A><B></A>", "A|A|<A><B></A>", "B|-|<B>")]
    [InlineData("<A><B>", "A|-|<A><B>", "B|-|<B>")]
    // A stray end tag closes nothing.
    [InlineData("<A></B></A>", "A|A|<A></B></A>")]
    [InlineData("</B>")]
    // A tag left unfinished ends at the next one.
    [InlineData("<A><B T=\"x></A>", "A|A|<A><B T=\"x></A>", "B|-|<B T=\"x>")]
    [InlineData("<A><B", "A|-|<A><B", "B|-|<B")]
    [InlineData("<A></A", "A|A|<A></A")]
    [InlineData("<A></</A>", "A|A|<A></</A>")]
    // No tag at all, and markup that never ends.
    [InlineData("")]
    [InlineData("<")]
    [InlineData("</")]
    [InlineData("< 3 <> x")]
    [InlineData("<A/><!-- <B>", "A|/|<A/>")]
    [InlineData("<A/><![CDATA[<B>", "A|/|<A/>")]
    [InlineData("<A/><?x <B>", "A|/|<A/>")]
    [InlineData("<A/><!", "A|/|<A/>")]
    public void BrokenTextGivesWhatCanBeRead(string text, params string[] expected) => Assert.Equal(expected, Describe(text));

    // The cursor is the '|', just past the typed character.
    [Theory]
    [InlineData("<Button>|", "</Button>")]
    [InlineData("<Button></|", "Button>")]
    [InlineData("<Button></|>", "Button")]
    // A nameless end tag that has its '>' is not one being typed.
    [InlineData("<Button></>|", null)]
    // The quote is still open on its own line: the cursor is in the value.
    [InlineData("<Label Text=\"Press <Enter>|\" />", null)]
    [InlineData("<Label Text='Press <Enter>|' />", null)]
    [InlineData("<Label Text=\"it's <Enter>|\" />", null)]
    [InlineData("<Control>\n  <Label Text=\"</b></|\" />\n</Control>", null)]
    [InlineData("<Control>\n  <Label Text='</b></|' />\n</Control>", null)]
    // A line break after the quote: it was left unterminated, and the tag typed after it is a tag.
    [InlineData("<A><B T=\"x\n<C>|", "</C>")]
    [InlineData("<A><B T='x\r\n<C>|", "</C>")]
    [InlineData("<A><B T=\"x <D/>\n<C></|", "C>")]
    [InlineData("<A><B T=\"x\n</|", null)]
    // An unterminated quote further up does not make the next value's quote its end.
    [InlineData("<A><B T=\"x\n<Label Text=\"<Enter>|\" />", null)]
    // The quote has come again: the value has ended.
    [InlineData("<Label Text=\"a <b\" /><C>|", "</C>")]
    [InlineData("<Label Text='a <b' U='c' /><C>|", "</C>")]
    [InlineData("<Label Text=\"a <b>\" /><C></|", "C>")]
    public void AnEndTagIsMissingOnlyAfterATagBeingTyped(string marked, string? expected)
    {
        int offset = marked.IndexOf('|', StringComparison.Ordinal);

        Assert.Equal(expected, XscnElementSpans.MissingEndTag(marked.Remove(offset, 1), offset));
    }

    // Each element as its start name, its end name ('/' when self-closing, '-' when it has none) and its text.
    private static string[] Describe(string text) =>
        [
            .. XscnElementSpans
                .Read(text)
                .Select(e =>
                    $"{Slice(text, e.StartName)}|{(e.EndName is { } end ? Slice(text, end) : e.SelfClosing ? "/" : "-")}|{Slice(text, e.Span)}"
                ),
        ];

    private static string Slice(string text, TextSpan span) => text.Substring(span.Start, span.Length);
}
