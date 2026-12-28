using System.Collections.Immutable;

namespace GodotXaml.Core.Xscn;

/// <summary>A Theme's elements: an <c>x:ThemeType</c> per theme type, among those of the properties no such element holds.</summary>
public static partial class XscnWriter
{
    private const string ThemeTypeTag = FormatPrefix + ":ThemeType";

    /// <summary>A Theme's properties, parted by what writes them.</summary>
    /// <param name="Types">Each theme type written and the items its element holds.</param>
    /// <param name="Flat">The items no element holds, though it could name them, in model order; each is an <c>x:Prop</c>.</param>
    /// <param name="Rest">The properties no <c>x:ThemeType</c> can name, in model order.</param>
    private sealed record ThemeParts(
        IReadOnlyDictionary<string, List<XscnProperty>> Types,
        IReadOnlyList<XscnProperty> Flat,
        ImmutableArray<XscnProperty> Rest
    );

    /// <summary>One of a Theme's elements with the comments around it, and what orders it.</summary>
    /// <param name="Group">The Godot name's text before its first slash: a theme type's name, or a property's of the Theme itself.</param>
    /// <param name="GodotName">The property's Godot name; null for an <c>x:ThemeType</c>, which comes first in its group.</param>
    /// <param name="Items">The element and its comments.</param>
    private sealed record ThemeElement(string Group, string? GodotName, IReadOnlyList<XmlItem> Items);

    private sealed partial class Session
    {
        // A type with a record is written even when no property is grouped in it, so that formatting a file never deletes it.
        private static ThemeParts SplitTheme(XscnResource theme, IReadOnlyDictionary<string, XscnThemeType> records)
        {
            HashSet<string> repeated = XscnThemeLayout.RepeatedNames(theme.Properties.Select(property => property.GodotName));
            var types = records.Keys.ToDictionary(name => name, _ => new List<XscnProperty>(), StringComparer.Ordinal);
            List<XscnProperty> flat = [];
            ImmutableArray<XscnProperty>.Builder rest = ImmutableArray.CreateBuilder<XscnProperty>();
            foreach (XscnProperty property in theme.Properties)
            {
                if (XscnThemeItemNames.Split(property.GodotName) is not { Type: var type })
                {
                    rest.Add(property);
                    continue;
                }

                if (!XscnThemeLayout.IsGrouped(property, repeated.Contains(property.GodotName)))
                {
                    flat.Add(property);
                    continue;
                }

                if (!types.TryGetValue(type, out List<XscnProperty>? items))
                {
                    items = [];
                    types.Add(type, items);
                }

                items.Add(property);
            }

            return new ThemeParts(types, flat, rest.ToImmutable());
        }

        // An item outside its type's element is always an x:Prop, so that one name is never written two ways.
        private static PropertyOut FlatItem(string tag, XscnProperty property) =>
            property.Value is XscnInline
                ? throw new ArgumentException(
                    $"The theme item '{property.GodotName}' holds an inline resource, which no <{ThemeTypeTag}> can hold there; "
                        + "put the resource in x:Resources."
                )
                : PropForm(tag, property, FlatText(property));

        // An item's x:Prop takes its name as the reader takes it there, by the type of the item's kind.
        private static string FlatText(XscnProperty property) =>
            (XscnThemeItemNames.Split(property.GodotName) is { } name ? XscnThemeNames.TextOf(property, name.Kind.Type) : null)
            ?? UntypedText(property.Value);

        private static Dictionary<string, XscnThemeType> ThemeRecords(XscnResource theme)
        {
            Dictionary<string, XscnThemeType> records = new(StringComparer.Ordinal);
            foreach (XscnThemeType record in theme.ThemeTypes)
            {
                if (!records.TryAdd(record.Name, record))
                {
                    throw new ArgumentException($"A Theme has two <{ThemeTypeTag}> records named '{record.Name}'; a type has one element.");
                }
            }

            return records;
        }

        // A grouped property's name, which an x:ThemeType can say.
        private static XscnThemeItemName ItemName(XscnProperty property) =>
            XscnThemeItemNames.Split(property.GodotName)
            ?? throw new InvalidOperationException($"'{property.GodotName}' is grouped but names no theme item.");

        // The Theme's elements by name, ordinal; properties of one name keep their order.
        private IEnumerable<XmlItem> ThemeElements(
            IReadOnlyDictionary<string, List<XscnProperty>> types,
            IReadOnlyDictionary<string, XscnThemeType> records,
            List<PropertyOut> rest
        ) =>
            types
                .Select(type => new ThemeElement(type.Key, null, ThemeTypeItems(type.Key, records.GetValueOrDefault(type.Key), type.Value)))
                .Concat(
                    rest.Where(property => property.Attribute is null)
                        .Select(property => new ThemeElement(property.GodotName.Split('/', 2)[0], property.GodotName, property.Element))
                )
                .OrderBy(element => element.Group, StringComparer.Ordinal)
                .ThenBy(element => element.GodotName is not null)
                .ThenBy(element => element.GodotName, StringComparer.Ordinal)
                .SelectMany(element => element.Items);

        // An x:ThemeType and the comments before it: an attribute per item, and a property element per resource held in place.
        private IReadOnlyList<XmlItem> ThemeTypeItems(string name, XscnThemeType? record, List<XscnProperty> items)
        {
            List<XmlAttr> attributes = [];
            List<XmlItem> content = [];
            foreach (XscnProperty property in items.OrderBy(property => property.GodotName, StringComparer.Ordinal))
            {
                XscnThemeItemName item = ItemName(property);
                string attribute = XscnThemeItemNames.AttributeName(item.Kind, item.Item);
                if (property.Value is XscnInline inline)
                {
                    content.AddRange(InlineElement(ThemeTypeTag + "." + attribute, property, inline.Resource));
                }
                else
                {
                    attributes.Add(new XmlAttr(attribute, XscnThemeLayout.AttributeText(property, repeated: false)!));
                }
            }

            content.AddRange(Comments(record?.TrailingComments ?? []));
            attributes.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            return [.. Comments(record?.LeadingComments ?? []), new XmlTag(ThemeTypeTag, [new XmlAttr("Name", name), .. attributes], content)];
        }
    }
}
