using System.Collections.Immutable;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;
using Microsoft.Language.Xml;
using TextSpan = GodotXaml.Core.Diagnostics.TextSpan;

namespace GodotXaml.LanguageServer;

/// <summary>An item of a Theme that a name can say.</summary>
/// <param name="Name">The name, without braces (<c>Palette.blood</c>).</param>
/// <param name="Value">The item's resolved value, as an attribute writes it.</param>
/// <param name="Reference">The name the item is itself written as, or null for a value written out.</param>
internal sealed record ThemeNameItem(string Name, string Value, string? Reference);

/// <summary>A value that may name a theme item, with the items it may name.</summary>
/// <param name="Kind">The kind of item the value looks in.</param>
/// <param name="Theme">The span of the Theme the value looks in.</param>
/// <param name="Items">The Theme's items of the slot's kind, by name.</param>
/// <param name="Own">The name of the item the value sets, or null for a value that sets none.</param>
internal sealed record ThemeNameSlot(XscnThemeItemKind Kind, TextSpan Theme, IReadOnlyDictionary<string, ThemeNameItem> Items, string? Own)
{
    /// <summary>Whether the items are colors, else whole numbers.</summary>
    public bool IsColor => Kind.Type.VariantType == "Color";

    /// <summary>Whether an item is the one the value sets, or leads to it by its own chain of names.</summary>
    /// <param name="item">The item.</param>
    public bool MakesRing(ThemeNameItem item)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        string? next = item.Name;
        while (Own is not null && next is not null && seen.Add(next))
        {
            if (next == Own)
            {
                return true;
            }

            next = Items.GetValueOrDefault(next)?.Reference;
        }

        return false;
    }
}

/// <summary>
/// The rules of a theme item's name (<c>{Palette.blood}</c>) that completion, hover and definition share, the reader's own: which
/// values may be names, which Theme they look in and which kind of item.
/// </summary>
internal static class ThemeNameRules
{
    private const string PropElement = "Prop";

    /// <summary>The slot of a cursor in an attribute's value.</summary>
    /// <param name="metadata">The metadata.</param>
    /// <param name="text">The document's text, broken or not.</param>
    /// <param name="document">The document's parse.</param>
    /// <param name="context">The value's context.</param>
    /// <returns>The slot, or null where the value takes no name or no Theme encloses it.</returns>
    public static ThemeNameSlot? At(GodotMetadata metadata, string text, XscnDocument document, XscnCursorContext context)
    {
        if (ThemeAt(metadata, document, context.Replace.Start, text.Length) is not { } theme)
        {
            return null;
        }

        return SlotOf(metadata, text, document.FormatPrefix, context) is { } slot
            ? new ThemeNameSlot(slot.Kind, theme.Span, ItemsOf(theme, slot.Kind), slot.Own)
            : null;
    }

    // The nearest Theme that holds the offset: a root Theme holds its x:Resources entries too.
    private static XscnResource? ThemeAt(GodotMetadata metadata, XscnDocument document, int offset, int textLength) =>
        document
            .Resources.Prepend<XscnElement>(document.Root)
            .SelectMany(ResourcesUnder)
            .Where(r => XscnThemeLayout.IsTheme(metadata, r.Type) && Holds(r.Span, offset, textLength))
            .MaxBy(r => r.Span.Start);

    // An element still unclosed where the text ends has its span end at the cursor typing it, so it holds that offset.
    private static bool Holds(TextSpan span, int offset, int textLength) =>
        span.Start <= offset && (offset < span.End || (offset == span.End && span.End == textLength));

    // The element itself when it is a resource, and every resource written inline in it or in its child nodes.
    private static IEnumerable<XscnResource> ResourcesUnder(XscnElement element)
    {
        Stack<XscnElement> pending = new([element]);
        while (pending.TryPop(out XscnElement? next))
        {
            if (next is XscnResource resource)
            {
                yield return resource;
            }

            foreach (XscnElement child in ChildrenOf(next))
            {
                pending.Push(child);
            }
        }
    }

    private static IEnumerable<XscnElement> ChildrenOf(XscnElement element)
    {
        ImmutableArray<XscnProperty> properties = element switch
        {
            XscnResource resource => resource.Properties,
            XscnNodeElement node => node.Properties,
            _ => [],
        };
        IEnumerable<XscnElement> inline = properties.Select(p => p.Value).OfType<XscnInline>().Select(i => i.Resource);
        return element is XscnNodeElement parent ? inline.Concat(parent.Children) : inline;
    }

    // An item of the three kinds looks in its own kind; any other Color or int property in colors or constants.
    private static Slot? SlotOf(GodotMetadata metadata, string text, string? formatPrefix, XscnCursorContext context)
    {
        if (formatPrefix is not null && context.ElementPrefix == formatPrefix)
        {
            return context.ElementName switch
            {
                ThemeTypeRules.Element => TypeAttributeSlot(text, context),
                PropElement => PropValueSlot(metadata, text, context),
                _ => null,
            };
        }

        if (NameRules.PropertyOf(metadata, context) is not { } property)
        {
            return null;
        }

        XscnValueType type = XscnParser.NamesOf(metadata).TypeOf(property);
        return XscnThemeNames.IsSlot(type) ? new Slot(KindNamed(type.VariantType == "Color" ? "colors" : "constants"), null) : null;
    }

    private static Slot? TypeAttributeSlot(string text, XscnCursorContext context)
    {
        if (context.AttributeName is not { } attribute || XscnThemeItemNames.SplitAttribute(attribute) is not { } split || !Named(split.Kind))
        {
            return null;
        }

        string? type = ThemeTypeRules.At(text, context.Replace.Start, context.ElementPrefix!)?.Type.Name;
        return new Slot(split.Kind, type is null ? null : $"{type}.{split.Item}");
    }

    // The Value of an x:Prop of a Theme that sets an item of the three kinds.
    private static Slot? PropValueSlot(GodotMetadata metadata, string text, XscnCursorContext context)
    {
        if (context.AttributeName != "Value" || context.Ancestors is not [.., { } parent] || !ThemeTypeRules.IsTheme(metadata, parent.Class))
        {
            return null;
        }

        return PropName(text, context.Replace.Start) is { } name && XscnThemeItemNames.Split(name) is { } split && Named(split.Kind)
            ? new Slot(split.Kind, $"{split.Type}.{split.Item}")
            : null;
    }

    // The Name of the element whose start tag holds the offset: the deepest one that starts before it.
    private static string? PropName(string text, int offset)
    {
        SyntaxNode? node = Parser.ParseText(text);
        IXmlElementSyntax? found = null;
        while (node is not null)
        {
            found = node as IXmlElementSyntax ?? found;
            node = node.ChildNodes.LastOrDefault(c => c.SpanStart < offset);
            if (node is XmlNameSyntax or XmlAttributeSyntax)
            {
                break;
            }
        }

        XmlAttributeSyntax? name = found?.AttributesNode.OfType<XmlAttributeSyntax>().FirstOrDefault(a => a.NameNode?.FullName == "Name");
        return name?.Value is { } value ? XmlText.DecodeAttribute(value) : null;
    }

    // Whether items of a kind can be named: colors and whole numbers.
    private static bool Named(XscnThemeItemKind kind) => kind.Type.VariantType is "Color" or "int";

    private static XscnThemeItemKind KindNamed(string godotName) => XscnThemeItemNames.Kinds.First(k => k.GodotName == godotName);

    // The last of an item set twice counts; one whose value is not of the kind's type, or that no name can say, is none.
    private static Dictionary<string, ThemeNameItem> ItemsOf(XscnResource theme, XscnThemeItemKind kind)
    {
        Dictionary<string, XscnProperty> set = new(StringComparer.Ordinal);
        foreach (XscnProperty property in theme.Properties)
        {
            if (XscnThemeItemNames.Split(property.GodotName) is { } item && item.Kind == kind)
            {
                set[$"{item.Type}.{item.Item}"] = property;
            }
        }

        return set.Where(entry => XscnThemeNames.TrySplit(entry.Key, out _, out _) && IsOfKind(entry.Value.Value, kind))
            .ToDictionary(entry => entry.Key, entry => Item(entry.Key, entry.Value, kind), StringComparer.Ordinal);
    }

    private static bool IsOfKind(XscnValue value, XscnThemeItemKind kind) =>
        value is XscnScalar scalar
        && (kind.Type.VariantType == "Color" ? scalar.Value is GodotReal { Kind: GodotRealKind.Color } : scalar.Value is GodotInt);

    private static ThemeNameItem Item(string name, XscnProperty property, XscnThemeItemKind kind)
    {
        XscnWriteResult written = XscnValueText.Write(property.Value, kind.Type);
        string value = written is XscnAttributeText attribute ? attribute.Text : ((XscnNeedsProp)written).GodotText;
        return new ThemeNameItem(name, value, property.Reference);
    }

    // The kind of item a value looks in, and the name of the item it sets.
    private sealed record Slot(XscnThemeItemKind Kind, string? Own);
}
