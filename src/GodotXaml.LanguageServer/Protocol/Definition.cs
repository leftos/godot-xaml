namespace GodotXaml.LanguageServer.Protocol;

/// <summary>The <c>textDocument/definition</c> request's parameters.</summary>
/// <param name="TextDocument">The document.</param>
/// <param name="Position">The 0-based position of the cursor.</param>
internal sealed record DefinitionParams(TextDocumentIdentifier TextDocument, LspPosition Position);

/// <summary>A range of a document, where a definition stands.</summary>
/// <param name="Uri">The document's URI.</param>
/// <param name="Range">The range.</param>
internal sealed record Location(string Uri, LspRange Range);
