namespace GodotXaml.LanguageServer.Protocol;

/// <summary>The <c>textDocument/documentHighlight</c> request's parameters.</summary>
/// <param name="TextDocument">The document.</param>
/// <param name="Position">The 0-based position of the cursor.</param>
internal sealed record DocumentHighlightParams(TextDocumentIdentifier TextDocument, LspPosition Position);

/// <summary>A range the client marks for the cursor's position.</summary>
/// <param name="Range">The range.</param>
/// <param name="Kind">How it is marked.</param>
internal sealed record DocumentHighlight(LspRange Range, DocumentHighlightKind Kind);

/// <summary>How a highlight is marked.</summary>
internal enum DocumentHighlightKind
{
    /// <summary>A text that belongs with the one at the cursor.</summary>
    Text = 1,

    /// <summary>A read of a symbol.</summary>
    Read = 2,

    /// <summary>A write of a symbol.</summary>
    Write = 3,
}

/// <summary>The characters that make the client send <c>textDocument/onTypeFormatting</c> when typed.</summary>
/// <param name="FirstTriggerCharacter">One of them.</param>
/// <param name="MoreTriggerCharacter">The others.</param>
internal sealed record DocumentOnTypeFormattingOptions(string FirstTriggerCharacter, string[] MoreTriggerCharacter);

/// <summary>The <c>textDocument/onTypeFormatting</c> request's parameters.</summary>
/// <param name="TextDocument">The document, which holds the typed character.</param>
/// <param name="Position">The 0-based position just past the typed character.</param>
/// <param name="Ch">The typed character.</param>
/// <param name="Options">How the client would format; the server reads none of it.</param>
internal sealed record DocumentOnTypeFormattingParams(
    TextDocumentIdentifier TextDocument,
    LspPosition Position,
    string Ch,
    FormattingOptions? Options
);

/// <summary>The <c>textDocument/foldingRange</c> request's parameters.</summary>
/// <param name="TextDocument">The document.</param>
internal sealed record FoldingRangeParams(TextDocumentIdentifier TextDocument);

/// <summary>Lines the client can fold; the first stays visible.</summary>
/// <param name="StartLine">The 0-based first line.</param>
/// <param name="EndLine">The 0-based last line, which is hidden.</param>
internal sealed record FoldingRange(int StartLine, int EndLine);
