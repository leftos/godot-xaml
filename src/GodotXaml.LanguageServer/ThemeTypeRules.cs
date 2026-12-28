using GodotXaml.Core.Metadata;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;
using Microsoft.Language.Xml;

namespace GodotXaml.LanguageServer;

/// <summary>An <c>x:ThemeType</c> as its tag writes it: its values decoded, each null when not written.</summary>
/// <param name="Name">The type's name.</param>
/// <param name="Base">The type it is a variation of.</param>
internal sealed record ThemeTypeName(string? Name, string? Base);

/// <summary>An <c>x:ThemeType</c> around a cursor, with what completion and hover read of its Theme.</summary>
/// <param name="Type">The type.</param>
/// <param name="Others">The Theme's other types, those <c>x:ThemeType</c> writes and those <c>x:Prop</c> alone sets.</param>
/// <param name="Set">
/// What the type already sets, as attributes name it, by an attribute, a property element or an <c>x:Prop</c> of the Theme;
/// the name being typed is left out.
/// </param>
internal sealed record ThemeTypeAt(ThemeTypeName Type, IReadOnlyList<ThemeTypeName> Others, IReadOnlySet<string> Set);

/// <summary>An item of a theme type.</summary>
/// <param name="AttributeName">The item as an attribute names it (<c>Colors.font_color</c>).</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Info">The theme override that gives its type and hint.</param>
internal sealed record ThemeItem(string AttributeName, XscnThemeItemKind Kind, GodotThemeOverrideInfo Info);

/// <summary>
/// The rules of <c>x:ThemeType</c> that completion and hover share: which class a type stands for and the items it
/// takes, those of that class's theme overrides, its ancestors' included.
/// </summary>
internal static class ThemeTypeRules
{
    /// <summary>The local name of the element, under the format's prefix.</summary>
    public const string Element = "ThemeType";

    private const string ThemeClass = "Theme";

    private const string OverridePrefix = "theme_override_";

    /// <summary>Whether a class is a Theme or inherits it, so its element holds theme types.</summary>
    /// <param name="metadata">The metadata.</param>
    /// <param name="cls">The class, or null when unknown.</param>
    public static bool IsTheme(GodotMetadata metadata, GodotClassInfo? cls) => cls is not null && metadata.Inherits(cls, ThemeClass);

    /// <summary>The <c>x:ThemeType</c> that starts last before an offset, or null when there is none.</summary>
    /// <param name="text">The document's text, broken or not.</param>
    /// <param name="offset">An offset in the element, past its start: the start of the name being typed, if any.</param>
    /// <param name="formatPrefix">The prefix the root binds to the format.</param>
    public static ThemeTypeAt? At(string text, int offset, string formatPrefix)
    {
        SyntaxNode document = Parser.ParseText(text);
        IXmlElementSyntax? found = Types(document, formatPrefix).Where(e => e.AsNode.SpanStart < offset).MaxBy(e => e.AsNode.SpanStart);
        if (found is null)
        {
            return null;
        }

        SyntaxNode theme = ThemeOf(found) ?? document;
        List<FlatItem> flat = [.. FlatItems(theme, formatPrefix)];
        ThemeTypeName type = WithFlatBase(Read(found), flat);
        List<ThemeTypeName> others = OtherTypes(theme, new FoundType(found, type, flat), formatPrefix);
        return new ThemeTypeAt(type, others, SetBy(found, new SetSource(formatPrefix, offset), flat.Where(f => f.Name == type.Name)));
    }

    /// <summary>
    /// The class a type stands for: the one its name names, else the one its base names, a base that names another type of
    /// the Theme followed on to that type's base.
    /// </summary>
    /// <param name="metadata">The metadata.</param>
    /// <param name="at">The type and its Theme's others.</param>
    /// <returns>The class, or null for a type without one, a ring of bases included.</returns>
    public static GodotClassInfo? ClassOf(GodotMetadata metadata, ThemeTypeAt at)
    {
        if (Named(metadata, at.Type.Name) is { } own)
        {
            return own;
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        if (at.Type.Name is { } name)
        {
            seen.Add(name);
        }

        string? next = at.Type.Base;
        while (next is not null && Named(metadata, next) is null && seen.Add(next))
        {
            next = at.Others.FirstOrDefault(t => t.Name == next)?.Base;
        }

        return Named(metadata, next);
    }

    /// <summary>The items a type takes; none for a type without a class.</summary>
    /// <param name="metadata">The metadata.</param>
    /// <param name="at">The type and its Theme's others.</param>
    public static IEnumerable<ThemeItem> ItemsOf(GodotMetadata metadata, ThemeTypeAt at) =>
        ClassOf(metadata, at) is { } cls ? ItemsOf(metadata, cls) : [];

    /// <summary>The item of a type an attribute or property element names, or null for one it does not take.</summary>
    /// <param name="metadata">The metadata.</param>
    /// <param name="at">The type and its Theme's others.</param>
    /// <param name="attributeName">The item's name (<c>Styles.normal</c>).</param>
    public static ThemeItem? FindItem(GodotMetadata metadata, ThemeTypeAt at, string attributeName) =>
        ItemsOf(metadata, at).FirstOrDefault(i => i.AttributeName == attributeName);

    /// <summary>The engine classes that have theme items, their own or an ancestor's.</summary>
    /// <param name="metadata">The metadata.</param>
    public static IEnumerable<GodotClassInfo> Classes(GodotMetadata metadata) => metadata.Classes.Where(c => ItemsOf(metadata, c).Any());

    // The Theme is the nearest element that is no part of a type: an unclosed type can hold the ones after it.
    private static SyntaxNode? ThemeOf(IXmlElementSyntax type)
    {
        SyntaxNode? theme = type.AsNode.ParentElement?.AsNode;
        while (theme is IXmlElementSyntax parent && parent.NameNode?.LocalName?.StartsWith(Element, StringComparison.Ordinal) == true)
        {
            theme = parent.AsNode.ParentElement?.AsNode;
        }

        return theme;
    }

    private static GodotClassInfo? Named(GodotMetadata metadata, string? godotName) => godotName is null ? null : metadata.FindClass(godotName);

    private static IEnumerable<ThemeItem> ItemsOf(GodotMetadata metadata, GodotClassInfo cls) =>
        metadata.AncestorsOf(cls).SelectMany(c => c.ThemeOverrides).DistinctBy(t => t.Name).Select(Item).OfType<ThemeItem>();

    // theme_override_colors/font_color is the item Colors.font_color; a name x:ThemeType cannot say is none.
    private static ThemeItem? Item(GodotThemeOverrideInfo info)
    {
        if (
            !info.Name.StartsWith(OverridePrefix, StringComparison.Ordinal)
            || info.Name[OverridePrefix.Length..].Split('/') is not [var family, var item]
            || XscnThemeItemNames.Kinds.FirstOrDefault(k => k.GodotName == family) is not { } kind
        )
        {
            return null;
        }

        string attribute = XscnThemeItemNames.AttributeName(kind, item);
        return XscnThemeItemNames.SplitAttribute(attribute) is null ? null : new ThemeItem(attribute, kind, info);
    }

    private static IEnumerable<IXmlElementSyntax> Types(SyntaxNode root, string formatPrefix) =>
        Elements(root).Where(e => e.NameNode?.Prefix == formatPrefix && e.NameNode.LocalName == Element);

    private static IEnumerable<IXmlElementSyntax> Elements(SyntaxNode root)
    {
        Stack<SyntaxNode> pending = new([root]);
        while (pending.TryPop(out SyntaxNode? node))
        {
            if (node is IXmlElementSyntax element)
            {
                yield return element;
            }

            foreach (SyntaxNode child in node.ChildNodes)
            {
                pending.Push(child);
            }
        }
    }

    private static ThemeTypeName Read(IXmlElementSyntax element) => new(Value(element, "Name"), Value(element, "Base"));

    private static string? Value(IXmlElementSyntax element, string name) =>
        element.AttributesNode.OfType<XmlAttributeSyntax>().FirstOrDefault(a => a.NameNode?.FullName == name)?.Value is { } value
            ? XmlText.DecodeAttribute(value)
            : null;

    // The Theme's types other than one: those x:ThemeType writes, then those x:Prop alone sets.
    private static List<ThemeTypeName> OtherTypes(SyntaxNode theme, FoundType found, string formatPrefix)
    {
        List<ThemeTypeName> written =
        [
            .. Types(theme, formatPrefix)
                .Where(e => e.AsNode.SpanStart != found.Element.AsNode.SpanStart)
                .Select(e => WithFlatBase(Read(e), found.Flat)),
        ];
        IEnumerable<ThemeTypeName> flatOnly = found
            .Flat.Select(f => f.Name)
            .Distinct()
            .Where(name => name != found.Type.Name && written.All(t => t.Name != name))
            .Select(name => WithFlatBase(new ThemeTypeName(name, null), found.Flat));
        return [.. written, .. flatOnly];
    }

    // What a type's own attributes, its own property elements and the Theme's x:Prop set; a type whose tag is open holds the
    // types after it, whose property elements are theirs.
    private static HashSet<string> SetBy(IXmlElementSyntax type, SetSource source, IEnumerable<FlatItem> flat)
    {
        string owner = Element + ".";
        IEnumerable<string?> attributes = type
            .AttributesNode.OfType<XmlAttributeSyntax>()
            .Where(a => a.NameNode?.SpanStart != source.Typed)
            .Select(a => a.NameNode?.FullName);
        IEnumerable<string> elements = Elements(type.AsNode)
            .Where(e => e.NameNode?.Prefix == source.FormatPrefix && e.NameNode.LocalName?.StartsWith(owner, StringComparison.Ordinal) == true)
            .Where(e => e.NameNode.SpanStart != source.Typed && TypeOf(e, source.FormatPrefix)?.SpanStart == type.AsNode.SpanStart)
            .Select(e => e.NameNode.LocalName[owner.Length..]);
        return [.. attributes.OfType<string>(), .. elements, .. flat.Select(f => XscnThemeItemNames.AttributeName(f.Kind, f.Item))];
    }

    // The nearest x:ThemeType around an element.
    private static SyntaxNode? TypeOf(IXmlElementSyntax element, string formatPrefix)
    {
        SyntaxNode? current = element.AsNode.ParentElement?.AsNode;
        while (current is IXmlElementSyntax parent && !(parent.NameNode?.Prefix == formatPrefix && parent.NameNode.LocalName == Element))
        {
            current = parent.AsNode.ParentElement?.AsNode;
        }

        return current;
    }

    // The items the Theme's own x:Prop elements set, by the type they name.
    private static IEnumerable<FlatItem> FlatItems(SyntaxNode theme, string formatPrefix)
    {
        foreach (IXmlElementSyntax prop in Elements(theme).Where(e => e.NameNode?.Prefix == formatPrefix && e.NameNode.LocalName == "Prop"))
        {
            if (ThemeOf(prop)?.SpanStart == theme.SpanStart && Value(prop, "Name") is { } name && XscnThemeItemNames.Split(name) is { } split)
            {
                yield return new FlatItem(split.Type, split.Kind, split.Item, Value(prop, "Value"));
            }
        }
    }

    // A type that writes no Base takes the base_type the Theme sets for it.
    private static ThemeTypeName WithFlatBase(ThemeTypeName type, List<FlatItem> flat) =>
        type.Base is not null
            ? type
            : type with
            {
                Base = flat.Where(f => f.Name == type.Name && f.Kind == XscnThemeItemNames.Base).Select(f => BaseName(f.Value)).FirstOrDefault(),
            };

    // The name Godot value text holds, or null for a text that holds none, such as one half typed.
    private static string? BaseName(string? text)
    {
        if (text is null)
        {
            return null;
        }

        try
        {
            return GodotValueReader.Read(text) switch
            {
                GodotStringName name => name.Value,
                GodotString plain => plain.Value,
                _ => null,
            };
        }
        catch (GodotValueParseException)
        {
            // Text being typed is often no value yet; the document's diagnostics report it.
            return null;
        }
    }

    private readonly record struct SetSource(string FormatPrefix, int Typed);

    // The type at the cursor, and the Theme's x:Prop items.
    private sealed record FoundType(IXmlElementSyntax Element, ThemeTypeName Type, List<FlatItem> Flat);

    // An item an x:Prop of the Theme sets, by the type it names, with its value text.
    private sealed record FlatItem(string Name, XscnThemeItemKind Kind, string Item, string? Value);
}
