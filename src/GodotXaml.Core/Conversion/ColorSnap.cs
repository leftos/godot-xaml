using System.Collections.Immutable;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Conversion;

/// <summary>A color that is not exactly hex: moved onto a hex color, or left as it is.</summary>
/// <param name="Span">The owning element's source; an `x:ThemeType`'s for an item that element can say.</param>
/// <param name="Property">The property's Godot name, or `Binds` for a connection's bound argument.</param>
/// <param name="Old">The color the document holds.</param>
/// <param name="New">The hex color it moved onto, or null for a left one.</param>
public sealed record ColorSnapEntry(TextSpan Span, string Property, GodotReal Old, GodotReal? New);

/// <summary>What <see cref="ColorSnap.Of"/> gives.</summary>
/// <param name="Document">The document with its near-hex colors moved; the input document is not changed.</param>
/// <param name="Moved">The colors moved, in document order.</param>
/// <param name="Left">The colors no hex color is close enough to, in document order.</param>
public sealed record ColorSnapResult(XscnDocument Document, ImmutableArray<ColorSnapEntry> Moved, ImmutableArray<ColorSnapEntry> Left)
{
    /// <summary>The moved and the left colors together, in document order.</summary>
    public ImmutableArray<ColorSnapEntry> Entries { get; init; } = [];
}

/// <summary>
/// Moves colors that are within rounding of a hex color onto it, so the writer writes them as hex: every property of the
/// root, the nodes, the `x:Resources` table and inline resources at any depth, and connection binds, containers and
/// `Object(…)` values entered. A PackedColorArray, a string and unparsed text are left alone.
/// </summary>
public static class ColorSnap
{
    // How far a red, green or blue may lie from a step of 255 and still be that step written with six decimals: a millionth,
    // and the rounding of the two floats compared, since the float nearest 0.999999 lies a little farther from 1.
    private const float Rounding = 0.0000011f;

    /// <summary>Moves every near-hex color of a document.</summary>
    /// <param name="document">The document; it is not changed.</param>
    /// <returns>The document with the colors moved, and what was moved and left.</returns>
    public static ColorSnapResult Of(XscnDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new Session().Run(document);
    }

    // The color with red, green, blue and opacity each on a step of 255, or null when it may not move.
    private static GodotReal? Snapped(GodotReal color)
    {
        ImmutableArray<float> old = color.Components;
        float alpha = old[3];
        bool near = old.Take(3).All(channel => MathF.Abs(channel - Step(channel)) <= Rounding && Step(channel) is >= 0f and <= 1f);
        return near && alpha is >= 0f and <= 1f ? new GodotReal(GodotRealKind.Color, [Step(old[0]), Step(old[1]), Step(old[2]), Step(alpha)]) : null;
    }

    // The nearest step of 255, divided in float as Color::html does.
    private static float Step(float component) => MathF.Round(component * 255f, MidpointRounding.AwayFromZero) / 255f;

    // The array itself when the map keeps every item, so an element with nothing to move stays the same instance.
    private static ImmutableArray<T> Map<T>(ImmutableArray<T> items, Func<T, T> map)
        where T : class
    {
        ImmutableArray<T> mapped = [.. items.Select(map)];
        return mapped.Zip(items).All(pair => ReferenceEquals(pair.First, pair.Second)) ? items : mapped;
    }

    // Where a value sits, as an entry names it.
    private readonly record struct Site(TextSpan Span, string Property);

    // One walk of a document, collecting each color that is not hex; a left one has no new color.
    private sealed class Session
    {
        private readonly List<ColorSnapEntry> found = [];

        public ColorSnapResult Run(XscnDocument document)
        {
            ImmutableArray<XscnResource> resources = Map(document.Resources, Resource);
            XscnElement root = document.Root switch
            {
                XscnNodeElement node => Node(node),
                XscnResource resource => Resource(resource),
                _ => throw new ArgumentException($"The root is a {document.Root.GetType().Name}, not a node or a resource.", nameof(document)),
            };
            XscnDocument moved =
                resources == document.Resources && ReferenceEquals(root, document.Root)
                    ? document
                    : document with
                    {
                        Resources = resources,
                        Root = root,
                    };
            // The order by place is stable, so the colors of one element keep the order they were met in.
            ImmutableArray<ColorSnapEntry> entries = [.. found.OrderBy(entry => entry.Span.Start)];
            return new ColorSnapResult(moved, [.. entries.Where(entry => entry.New is not null)], [.. entries.Where(entry => entry.New is null)])
            {
                Entries = entries,
            };
        }

        private XscnNodeElement Node(XscnNodeElement element)
        {
            ImmutableArray<XscnProperty> properties = Map(element.Properties, property => Property(property, element.Span));
            ImmutableArray<XscnConnection> connections = Map(element.Connections, connection => Connection(connection, element.Span));
            ImmutableArray<XscnNodeElement> children = Map(element.Children, Node);
            return properties == element.Properties && connections == element.Connections && children == element.Children
                ? element
                : element with
                {
                    Properties = properties,
                    Connections = connections,
                    Children = children,
                };
        }

        private XscnResource Resource(XscnResource resource)
        {
            ImmutableArray<XscnProperty> properties = Map(resource.Properties, property => Property(property, SpanOf(resource, property)));
            return properties == resource.Properties ? resource : resource with { Properties = properties };
        }

        // A Theme's item is where its x:ThemeType is, when it has one.
        private static TextSpan SpanOf(XscnResource resource, XscnProperty property) =>
            XscnThemeItemNames.Split(property.GodotName) is { } item
            && resource.ThemeTypes.FirstOrDefault(type => type.Name == item.Type) is { } themeType
                ? themeType.Span
                : resource.Span;

        private XscnConnection Connection(XscnConnection connection, TextSpan span)
        {
            ImmutableArray<GodotValue> binds = Map(connection.Binds, bind => Value(bind, new Site(span, "Binds")));
            return binds == connection.Binds ? connection : connection with { Binds = binds };
        }

        private XscnProperty Property(XscnProperty property, TextSpan span)
        {
            if (property.Reference is not null)
            {
                return Named(property);
            }

            XscnValue value = property.Value switch
            {
                XscnScalar scalar => Scalar(scalar, new Site(span, property.GodotName)),
                XscnInline inline => Inline(inline),
                var other => other,
            };
            return ReferenceEquals(value, property.Value) ? property : property with { Value = value };
        }

        // The writer writes the value where no name fits, as in an x:Prop, so it moves as its named item does. It is not
        // listed: the named item's entry stands for it.
        private static XscnProperty Named(XscnProperty property) =>
            property.Value is XscnScalar { Value: GodotReal { Kind: GodotRealKind.Color } color }
            && GodotColorHex.Write(color) is null
            && Snapped(color) is { } moved
                ? property with
                {
                    Value = new XscnScalar(moved),
                }
                : property;

        private XscnScalar Scalar(XscnScalar scalar, Site site)
        {
            GodotValue value = Value(scalar.Value, site);
            return ReferenceEquals(value, scalar.Value) ? scalar : new XscnScalar(value);
        }

        private XscnInline Inline(XscnInline inline)
        {
            XscnResource resource = Resource(inline.Resource);
            return ReferenceEquals(resource, inline.Resource) ? inline : inline with { Resource = resource };
        }

        private GodotValue Value(GodotValue value, Site site) =>
            value switch
            {
                GodotReal { Kind: GodotRealKind.Color } color => Color(color, site),
                GodotArray array => Array(array, site),
                GodotDictionary dictionary => Dictionary(dictionary, site),
                GodotObject instance => Object(instance, site),
                _ => value,
            };

        private GodotReal Color(GodotReal color, Site site)
        {
            if (GodotColorHex.Write(color) is not null)
            {
                return color;
            }

            GodotReal? snapped = Snapped(color);
            found.Add(new ColorSnapEntry(site.Span, site.Property, color, snapped));
            return snapped ?? color;
        }

        private GodotArray Array(GodotArray array, Site site)
        {
            ImmutableArray<GodotValue> items = Map(array.Items, item => Value(item, site));
            return items == array.Items ? array : new GodotArray(items, array.ElementType);
        }

        private GodotObject Object(GodotObject instance, Site site)
        {
            ImmutableArray<GodotProperty> properties = Map(instance.Properties, property => Member(property, site));
            return properties == instance.Properties ? instance : new GodotObject(instance.ClassName, properties);
        }

        private GodotProperty Member(GodotProperty property, Site site)
        {
            GodotValue value = Value(property.Value, site);
            return ReferenceEquals(value, property.Value) ? property : property with { Value = value };
        }

        private GodotDictionary Dictionary(GodotDictionary dictionary, Site site)
        {
            List<Range> inKeys = [];
            ImmutableArray<GodotEntry> entries = Map(dictionary.Entries, entry => Entry(entry, site, inKeys));
            if (entries == dictionary.Entries)
            {
                return dictionary;
            }

            var moved = new GodotDictionary(entries, dictionary.KeyType, dictionary.ValueType);
            if (moved.Entries.Length == entries.Length)
            {
                return moved;
            }

            // Two keys would be one, so every key stays and its colors are left.
            inKeys.ForEach(Leave);
            ImmutableArray<GodotEntry> kept = [.. entries.Zip(dictionary.Entries, (entry, old) => entry with { Key = old.Key })];
            return new GodotDictionary(kept, dictionary.KeyType, dictionary.ValueType);
        }

        // inKeys collects where the colors of each key were recorded.
        private GodotEntry Entry(GodotEntry entry, Site site, List<Range> inKeys)
        {
            int first = found.Count;
            GodotValue key = Value(entry.Key, site);
            inKeys.Add(first..found.Count);
            GodotValue value = Value(entry.Value, site);
            return ReferenceEquals(key, entry.Key) && ReferenceEquals(value, entry.Value) ? entry : new GodotEntry(key, value);
        }

        private void Leave(Range range)
        {
            for (int index = range.Start.Value; index < range.End.Value; index++)
            {
                found[index] = found[index] with { New = null };
            }
        }
    }
}
