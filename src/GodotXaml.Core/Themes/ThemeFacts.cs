using System.Collections.Immutable;

namespace GodotXaml.Core.Themes;

/// <summary>A theme type one Theme resource holds items of.</summary>
/// <param name="Name">The type's name.</param>
/// <param name="Base">The text of its <c>base_type</c>; null when it has none, or it is empty or no name.</param>
/// <param name="Line">The 1-based line of the type's first item, or of the element that holds it.</param>
/// <param name="Column">The 1-based column.</param>
public sealed record ThemeTypeDeclaration(string Name, string? Base, int Line, int Column);

/// <summary>A node's <c>theme_type_variation</c> that names a type.</summary>
/// <param name="Name">The type's name.</param>
/// <param name="NodeClass">The node's own engine class, or null when the document does not say it.</param>
/// <param name="Line">The 1-based line of the assignment, or of the node's element.</param>
/// <param name="Column">The 1-based column.</param>
public sealed record ThemeTypeUse(string Name, string? NodeClass, int Line, int Column);

/// <summary>What one document says about theme types.</summary>
/// <param name="Types">The types of the document's Themes, one per type per Theme.</param>
/// <param name="Uses">The types its nodes name.</param>
/// <param name="ThemeFiles">
/// Every theme file it names, in order, each once: what a node's <c>theme</c> names, each ext_resource of a Theme type, and a
/// file on a property typed as a Theme.
/// </param>
/// <param name="Classes">The classes its nodes have that the metadata does not know, as an extension adds them, each once.</param>
/// <param name="Strings">
/// The text of every String and StringName its nodes, resources and connection binds hold, at any depth, theme items left out,
/// each once.
/// </param>
public sealed record ThemeFacts(
    ImmutableArray<ThemeTypeDeclaration> Types,
    ImmutableArray<ThemeTypeUse> Uses,
    ImmutableArray<string> ThemeFiles,
    ImmutableArray<string> Classes,
    ImmutableArray<string> Strings
);
