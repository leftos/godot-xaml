using System.Collections.Immutable;
using System.Xml;
using GodotXaml.Core.Diagnostics;

namespace GodotXaml.Core.Xscn;

/// <summary>Where an element and its tag names lie in a text.</summary>
/// <param name="StartName">The name in its start tag, the prefix included.</param>
/// <param name="EndName">The name in its end tag, or null when it has none.</param>
/// <param name="Span">
/// The whole element, from its start tag's '&lt;' to its end tag's '&gt;'. One left unclosed ends where the end tag of an
/// element around it starts, or at the text's end.
/// </param>
/// <param name="SelfClosing">Whether its one tag ends with a slash.</param>
public readonly record struct XscnElementSpan(TextSpan StartName, TextSpan? EndName, TextSpan Span, bool SelfClosing);

/// <summary>
/// Finds the elements of a text that may be broken, by its tags alone: comments, CDATA sections, processing instructions,
/// declarations and quoted attribute values hold no tags. A '&lt;' ends a tag left unfinished, since XML allows none in an
/// attribute value.
/// </summary>
public static class XscnElementSpans
{
    // The order matters: the last one starts as the first two do.
    private static readonly (string Open, string Close)[] OtherMarkup = [("<!--", "-->"), ("<![CDATA[", "]]>"), ("<?", "?>"), ("<!", ">")];

    /// <summary>The elements of a text, in the order they start.</summary>
    /// <param name="text">The text, well formed or not.</param>
    /// <returns>
    /// The elements. An end tag closes the innermost open element of its name, and one that closes none is left out.
    /// </returns>
    public static ImmutableArray<XscnElementSpan> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<XscnElementSpan> elements = [];
        List<int> open = [];
        foreach (Tag tag in Tags(text, 0))
        {
            if (tag.Kind == TagKind.End)
            {
                Close(text, elements, open, tag);
                continue;
            }

            if (tag.Kind == TagKind.Start)
            {
                open.Add(elements.Count);
            }

            elements.Add(new XscnElementSpan(tag.Name, null, tag.Span, tag.Kind == TagKind.SelfClosing));
        }

        EndUnclosed(elements, open, 0, text.Length);
        return [.. elements];
    }

    /// <summary>What the tag typed just before an offset still needs to close its element.</summary>
    /// <param name="text">The text, well formed or not.</param>
    /// <param name="offset">The offset just past the typed text, from 0 to the text's length.</param>
    /// <returns>
    /// The end tag of a start tag that ends at the offset, or the rest of an end tag of which only the '&lt;/' stands there;
    /// null when neither stands there, when the offset is in an attribute value whose quote is open on the same line, or when
    /// the element has its end tag after the offset.
    /// </returns>
    public static string? MissingEndTag(string text, int offset)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, text.Length);

        // Read alone, the text before the offset ends in the tag just typed, whatever follows it.
        List<Tag> before = [.. Tags(text[..offset], 0)];
        if (before.Count == 0 || !AsksForEndTag(before, offset) || InOpenValue(text[..offset], before))
        {
            return null;
        }

        (List<TextSpan> open, _) = Pair(text, before);
        if (open.Count == 0 || IsClosedAfter(text, open, offset))
        {
            return null;
        }

        string name = Slice(text, open[^1]).ToString();
        return before[^1].Kind == TagKind.Start ? $"</{name}>" : RestOfEndTag(text, offset, name);
    }

    // What follows a '</' that ends at an offset; before a name, it was typed into an end tag that is already there.
    private static string? RestOfEndTag(string text, int offset, string name) =>
        NameAt(text, offset).Length > 0 ? null
        : IsGreaterThan(text, offset) ? name
        : name + ">";

    // Whether the last tag ends at an offset and is a whole start tag, or an end tag of which only the '</' is there.
    private static bool AsksForEndTag(List<Tag> tags, int offset)
    {
        Tag last = tags[^1];
        if (last.Span.End != offset)
        {
            return false;
        }

        // A '</' right after a tag with no '>' may stand in an attribute value whose quote is still open.
        return last.Kind == TagKind.End
            ? last.Name.Length == 0 && !last.Finished && (tags.Count == 1 || tags[^2].Finished || tags[^2].Span.End != last.Span.Start)
            : last.Kind == TagKind.Start && last.Finished;
    }

    // Whether a text ends inside an attribute value that holds a '<', where its tag was taken to stop. A line break after
    // the quote says that the quote was left unterminated instead, since a value seldom spans lines.
    private static bool InOpenValue(string text, List<Tag> tags)
    {
        int valueEnd = 0;
        foreach (Tag tag in tags)
        {
            // What looks like a tag inside a value can take the value's closing quote for an opening one.
            if (tag.OpenQuote is not { } quote || tag.Span.Start < valueEnd)
            {
                continue;
            }

            int end = text.AsSpan(quote + 1).IndexOfAny(text[quote], '\n', '\r');
            if (end < 0)
            {
                return true;
            }

            valueEnd = quote + 1 + end;
        }

        return false;
    }

    // The names of the start tags left open, outermost first, and of the end tags that close none of them, in text order.
    private static (List<TextSpan> Open, List<TextSpan> Stray) Pair(string text, IEnumerable<Tag> tags)
    {
        List<TextSpan> open = [];
        List<TextSpan> stray = [];
        foreach (Tag tag in tags)
        {
            if (tag.Kind == TagKind.Start)
            {
                open.Add(tag.Name);
            }
            else if (tag.Kind == TagKind.End)
            {
                int found = open.FindLastIndex(name => Slice(text, name).SequenceEqual(Slice(text, tag.Name)));
                if (found < 0)
                {
                    stray.Add(tag.Name);
                }
                else
                {
                    open.RemoveRange(found, open.Count - found);
                }
            }
        }

        return (open, stray);
    }

    // Whether the innermost open element has its end tag after an offset. The end tags there are given out from the
    // outermost element in, so that one the text lacks is the innermost's and not that of an outer element of its name.
    private static bool IsClosedAfter(string text, List<TextSpan> open, int offset)
    {
        List<TextSpan> ends = Pair(text, Tags(text, offset)).Stray;
        int next = 0;
        for (int i = ends.Count - 1; i >= 0 && next < open.Count; i--)
        {
            TextSpan end = ends[i];
            int found = open.FindIndex(next, name => Slice(text, name).SequenceEqual(Slice(text, end)));
            next = found < 0 ? next : found + 1;
        }

        return next == open.Count;
    }

    // Closes the innermost open element of an end tag's name; the elements opened inside it are left unclosed.
    private static void Close(string text, List<XscnElementSpan> elements, List<int> open, Tag end)
    {
        int found = open.FindLastIndex(i => Slice(text, elements[i].StartName).SequenceEqual(Slice(text, end.Name)));
        if (found < 0)
        {
            return;
        }

        EndUnclosed(elements, open, found + 1, end.Span.Start);
        XscnElementSpan element = elements[open[found]];
        elements[open[found]] = element with { EndName = end.Name, Span = Between(element.Span.Start, end.Span.End) };
        open.RemoveRange(found, open.Count - found);
    }

    private static void EndUnclosed(List<XscnElementSpan> elements, List<int> open, int from, int end)
    {
        foreach (int index in open.Skip(from))
        {
            elements[index] = elements[index] with { Span = Between(elements[index].Span.Start, end) };
        }
    }

    private static IEnumerable<Tag> Tags(string text, int start)
    {
        int i = start;
        while ((i = text.IndexOf('<', i)) >= 0)
        {
            if (EndOfOtherMarkup(text, i) is { } after)
            {
                i = after;
            }
            else if (TagAt(text, i) is { } tag)
            {
                yield return tag;
                i = tag.Span.End;
            }
            else
            {
                i++;
            }
        }
    }

    // Where a comment, a CDATA section, a processing instruction or a declaration that starts at a '<' ends, the text's
    // end for one that never does, or null when none starts there.
    private static int? EndOfOtherMarkup(string text, int lessThan)
    {
        foreach ((string open, string close) in OtherMarkup)
        {
            if (string.CompareOrdinal(text, lessThan, open, 0, open.Length) == 0)
            {
                int end = text.IndexOf(close, lessThan + open.Length, StringComparison.Ordinal);
                return end < 0 ? text.Length : end + close.Length;
            }
        }

        return null;
    }

    // The tag at a '<', or null when no name follows it.
    private static Tag? TagAt(string text, int lessThan) =>
        lessThan + 1 < text.Length && text[lessThan + 1] == '/' ? EndTagAt(text, lessThan) : StartTagAt(text, lessThan);

    private static Tag? StartTagAt(string text, int lessThan)
    {
        TextSpan name = NameAt(text, lessThan + 1);
        if (name.Length == 0)
        {
            return null;
        }

        (int stop, int? openQuote) = TagStop(text, name.End);
        if (!IsGreaterThan(text, stop))
        {
            return new Tag(TagKind.Start, name, Between(lessThan, stop), false, openQuote);
        }

        bool selfClosing = stop > name.End && text[stop - 1] == '/';
        return new Tag(selfClosing ? TagKind.SelfClosing : TagKind.Start, name, Between(lessThan, stop + 1), true, null);
    }

    // An end tag may lack its name, as one being typed does; one with no '>' ends at its name, before what follows it.
    private static Tag EndTagAt(string text, int lessThan)
    {
        TextSpan name = NameAt(text, lessThan + 2);
        (int stop, _) = TagStop(text, name.End);
        bool finished = IsGreaterThan(text, stop);
        return new Tag(TagKind.End, name, Between(lessThan, finished ? stop + 1 : name.End), finished, null);
    }

    private static bool IsGreaterThan(string text, int offset) => offset < text.Length && text[offset] == '>';

    private static TextSpan NameAt(string text, int start) => Between(start, NameEnd(text, start));

    private static int NameEnd(string text, int start)
    {
        if (start >= text.Length || !(text[start] == ':' || XmlConvert.IsStartNCNameChar(text[start])))
        {
            return start;
        }

        int end = start + 1;
        while (end < text.Length && (text[end] == ':' || XmlConvert.IsNCNameChar(text[end])))
        {
            end++;
        }

        return end;
    }

    // The first '>' outside quotes, or the first '<' anywhere, or the text's end, and the offset of the quote open there.
    private static (int Stop, int? OpenQuote) TagStop(string text, int start)
    {
        int? quote = null;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '<' || (c == '>' && quote is null))
            {
                return (i, quote);
            }

            quote = QuoteAfter(text, quote, i);
        }

        return (text.Length, quote);
    }

    // The offset of the quote still open after a character, or null.
    private static int? QuoteAfter(string text, int? open, int i)
    {
        if (open is { } quote)
        {
            return text[i] == text[quote] ? null : open;
        }

        return text[i] is '"' or '\'' ? i : null;
    }

    private static TextSpan Between(int start, int end) => new(start, end - start);

    private static ReadOnlySpan<char> Slice(string text, TextSpan span) => text.AsSpan(span.Start, span.Length);

    private enum TagKind
    {
        Start,
        SelfClosing,
        End,
    }

    // A tag; one that is not finished lacks its '>', and a start tag may then have a quote still open, given by its offset.
    private readonly record struct Tag(TagKind Kind, TextSpan Name, TextSpan Span, bool Finished, int? OpenQuote);
}
