namespace GodotXaml.LanguageServer.Protocol;

/// <summary>The <c>textDocument/completion</c> request's parameters.</summary>
/// <param name="TextDocument">The document.</param>
/// <param name="Position">The 0-based cursor position, between two characters.</param>
/// <param name="Context">How the client triggered the request: the character it typed, or null for one the user invoked.</param>
internal sealed record CompletionParams(TextDocumentIdentifier TextDocument, LspPosition Position, CompletionContext? Context);

/// <summary>How a completion was triggered.</summary>
/// <param name="TriggerKind">LSP's kind: 1 the user invoked it, 2 a character was typed, 3 an earlier list was incomplete.</param>
/// <param name="TriggerCharacter">The character typed, when the kind is 2; null otherwise.</param>
internal sealed record CompletionContext(int TriggerKind, string? TriggerCharacter);

/// <summary>What the server completes on, advertised in <c>initialize</c>.</summary>
/// <param name="TriggerCharacters">The characters that ask for completions as they are typed.</param>
internal sealed record CompletionOptions(string[] TriggerCharacters);

/// <summary>A completion's answer: every item, filtered by the server.</summary>
/// <param name="IsIncomplete">Whether typing more should ask again; false, the list is whole.</param>
/// <param name="Items">The items, sorted by label, a path's folders before its files.</param>
internal sealed record CompletionList(bool IsIncomplete, CompletionItem[] Items);

/// <summary>One completion.</summary>
/// <param name="Label">The name it writes.</param>
/// <param name="Kind">What the name is.</param>
/// <param name="Detail">A type, <c>signal</c>, a parent class, an enum member's integer or an entry's class shown beside the label, or null.</param>
/// <param name="SortText">The text the client orders the item by, where that is not the label, or null.</param>
/// <param name="FilterText">The text the client filters what is typed against, where the label is not what is inserted, or null.</param>
/// <param name="TextEdit">The edit that writes the label over the token at the cursor.</param>
internal sealed record CompletionItem(string Label, CompletionItemKind Kind, string? Detail, string? SortText, string? FilterText, TextEdit TextEdit);

/// <summary>The kinds of completion item the server sends, with LSP's numbers.</summary>
internal enum CompletionItemKind
{
    /// <summary>A Godot class.</summary>
    Class = 7,

    /// <summary>A property, a theme override or a property element.</summary>
    Property = 10,

    /// <summary>A bool value, <c>True</c> or <c>False</c>.</summary>
    Value = 12,

    /// <summary>A theme's named color.</summary>
    Color = 16,

    /// <summary>A name of the format: an <c>x:</c> element or attribute, <c>Name</c>, <c>Script</c>.</summary>
    Keyword = 14,

    /// <summary>A file of the project.</summary>
    File = 17,

    /// <summary>A <c>{Key}</c> reference to an <c>x:Resources</c> entry.</summary>
    Reference = 18,

    /// <summary>A folder of the project.</summary>
    Folder = 19,

    /// <summary>An enum or flags member in a value.</summary>
    EnumMember = 20,

    /// <summary>A signal.</summary>
    Event = 23,
}
