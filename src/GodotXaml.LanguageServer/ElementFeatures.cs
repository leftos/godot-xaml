using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Xscn;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer;

/// <summary>
/// Answers from a document's tags alone, with no project or metadata: the highlight of a tag's partner, the folding ranges and
/// the end tag a typed character asks for.
/// A text that is being typed is answered from the tags that can be read.
/// </summary>
internal sealed class ElementFeatures(DocumentStore store)
{
    /// <summary>The names of the element whose start or end tag's name holds the cursor.</summary>
    /// <param name="uri">The document's URI.</param>
    /// <param name="position">The 0-based position, clamped into the text.</param>
    /// <param name="cancellation">The request's cancellation.</param>
    /// <returns>Its start and end tag's names, or its one name when it has one tag; null anywhere else.</returns>
    public Task<DocumentHighlight[]?> HighlightAsync(string uri, LspPosition position, CancellationToken cancellation) =>
        AnswerAsync(uri, text => Highlights(text, position), cancellation);

    /// <summary>The end tag, or the rest of one, that a typed character asks for.</summary>
    /// <param name="uri">The document's URI.</param>
    /// <param name="position">The 0-based position just past the character.</param>
    /// <param name="typed">The character.</param>
    /// <param name="cancellation">The request's cancellation.</param>
    /// <returns>One insert at the position, or null when there is nothing to close.</returns>
    public Task<TextEdit[]?> CloseTagAsync(string uri, LspPosition position, string typed, CancellationToken cancellation) =>
        AnswerAsync(uri, text => EndTag(text, position, typed), cancellation);

    /// <summary>The folding ranges of a document's elements.</summary>
    /// <param name="uri">The document's URI.</param>
    /// <param name="cancellation">The request's cancellation.</param>
    /// <returns>
    /// A range for each element that hides a line: up to the line before its end tag, or to the last line of a self-closing
    /// tag. Null for a document not open.
    /// </returns>
    public Task<FoldingRange[]?> FoldAsync(string uri, CancellationToken cancellation) => AnswerAsync(uri, Folds, cancellation);

    // The document is found before the first await, on the dispatch thread: a later change must not answer an older position.
    private async Task<T[]?> AnswerAsync<T>(string uri, Func<string, T[]?> read, CancellationToken cancellation)
    {
        if (store.Find(uri) is not { } document)
        {
            return null;
        }

        T[]? answer = await Task.Run(() => read(document.Text), cancellation).ConfigureAwait(false);

        // A change or a close that landed while it ran makes the positions those of a text the buffer no longer holds.
        return store.IsCurrent(document) ? answer : null;
    }

    private static DocumentHighlight[]? Highlights(string text, LspPosition position)
    {
        LineMap lines = new(text);
        int offset = lines.ClampedOffset(new LinePosition(position.Line, position.Character));
        foreach (XscnElementSpan element in XscnElementSpans.Read(text))
        {
            if (Holds(element.StartName, offset) || (element.EndName is { } name && Holds(name, offset)))
            {
                DocumentHighlight start = Highlight(lines, element.StartName);
                return element.EndName is { } end ? [start, Highlight(lines, end)] : [start];
            }
        }

        return null;
    }

    // A cursor just past a name's last character is on the name, as an editor's word at the cursor is.
    private static bool Holds(TextSpan name, int offset) => name.Start <= offset && offset <= name.End;

    private static DocumentHighlight Highlight(LineMap lines, TextSpan name) =>
        new(new LspRange(PositionOf(lines, name.Start), PositionOf(lines, name.End)), DocumentHighlightKind.Text);

    private static LspPosition PositionOf(LineMap lines, int offset)
    {
        LinePosition position = lines.ZeroBased(offset);
        return new LspPosition(position.Line, position.Column);
    }

    private static TextEdit[]? EndTag(string text, LspPosition position, string typed)
    {
        LineMap lines = new(text);
        int offset = lines.ClampedOffset(new LinePosition(position.Line, position.Character));

        // A position that does not follow the character is not one the character was typed at.
        if (!text.AsSpan(0, offset).EndsWith(typed, StringComparison.Ordinal) || XscnElementSpans.MissingEndTag(text, offset) is not { } missing)
        {
            return null;
        }

        LspPosition at = PositionOf(lines, offset);
        return [new TextEdit(new LspRange(at, at), missing)];
    }

    private static FoldingRange[] Folds(string text)
    {
        LineMap lines = new(text);
        return [.. XscnElementSpans.Read(text).Select(e => Fold(lines, e)).OfType<FoldingRange>()];
    }

    private static FoldingRange? Fold(LineMap lines, XscnElementSpan element)
    {
        int start = lines.ZeroBased(element.Span.Start).Line;
        int? end =
            element.EndName is { } name ? lines.ZeroBased(name.Start).Line - 1
            : element.SelfClosing ? lines.ZeroBased(element.Span.End).Line
            : null;
        return end > start ? new FoldingRange(start, end.Value) : null;
    }
}
