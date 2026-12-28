using System.Collections.Immutable;
using System.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Conversion;

/// <summary>
/// The names of theme items (<c>{Palette.blood}</c>) a previous document's properties were written with, for the converted
/// document's properties that match them. Godot saves values alone, so the comment carry notes each match and the names are
/// judged once the document is whole: a property keeps its name while a name is read where it stands, the item it names holds
/// a value of its kind, and the property holds its old value or that item's. Any other property is left with its value.
/// </summary>
/// <param name="metadata">The metadata the conversion ran with.</param>
internal sealed class PreviousNames(GodotMetadata metadata)
{
    private readonly XscnPropertyNames attributeNames = XscnParser.NamesOf(metadata);

    // Each new property to the named one it matches.
    private readonly Dictionary<XscnProperty, XscnProperty> earlier = new(ReferenceEqualityComparer.Instance);

    // The named properties of the resource each new one matches that the new one does not set.
    private readonly Dictionary<XscnResource, List<XscnProperty>> leftOut = new(ReferenceEqualityComparer.Instance);

    // The properties that keep a name, each with the name and the item it names.
    private readonly Dictionary<XscnProperty, KeptName> kept = new(ReferenceEqualityComparer.Instance);

    // The properties each resource gets back, each of them in kept too.
    private readonly Dictionary<XscnResource, List<XscnProperty>> added = new(ReferenceEqualityComparer.Instance);

    /// <summary>Notes a property that matches a previous one; the first note of a property counts.</summary>
    /// <param name="before">The previous document's property.</param>
    /// <param name="after">The property, as the carried document holds it.</param>
    public void Note(XscnProperty before, XscnProperty after)
    {
        if (before.Reference is not null)
        {
            earlier.TryAdd(after, before);
        }
    }

    /// <summary>
    /// Notes the named properties of a previous resource that the resource matching it does not set; the first note of a
    /// resource counts.
    /// </summary>
    /// <param name="before">The previous document's resource.</param>
    /// <param name="after">The resource, as the carried document holds it.</param>
    public void NoteLeftOut(XscnResource before, XscnResource after)
    {
        if (before.Properties.All(property => property.Reference is null))
        {
            return;
        }

        var present = after.Properties.Select(property => property.GodotName).ToHashSet(StringComparer.Ordinal);
        List<XscnProperty> missing =
        [
            .. before
                .Properties.GroupBy(property => property.GodotName, StringComparer.Ordinal)
                .Select(sameName => sameName.Last())
                .Where(property => property.Reference is not null && !present.Contains(property.GodotName)),
        ];
        if (missing.Count > 0)
        {
            leftOut.TryAdd(after, missing);
        }
    }

    /// <summary>The carried document with the noted names its properties may keep.</summary>
    /// <param name="carried">The document whose properties and resources were noted.</param>
    /// <param name="copies">Each resource of the conversion the carry rebuilt, to the one <paramref name="carried"/> holds.</param>
    /// <returns>The document, and <paramref name="copies"/> to the resources the returned document holds.</returns>
    public CarriedDocument Apply(XscnDocument carried, IReadOnlyDictionary<XscnResource, XscnResource> copies)
    {
        if (earlier.Count == 0 && leftOut.Count == 0)
        {
            return new CarriedDocument(carried, copies, []);
        }

        foreach (XscnThemeReach reach in XscnThemeNames.Reached(carried.Root, carried.Resources, metadata))
        {
            JudgeMatched(reach);
            JudgeLeftOut(reach);
        }

        BreakRings();
        return kept.Count == 0 ? new CarriedDocument(carried, copies, []) : Named(carried, copies);
    }

    private CarriedDocument Named(XscnDocument carried, IReadOnlyDictionary<XscnResource, XscnResource> copies)
    {
        Dictionary<XscnResource, XscnResource> rebuilt = new(ReferenceEqualityComparer.Instance);
        XscnDocument named = carried with
        {
            Resources = [.. carried.Resources.Select(entry => Rewrite(entry, rebuilt))],
            Root = carried.Root is XscnNodeElement node ? Rewrite(node, rebuilt) : Rewrite((XscnResource)carried.Root, rebuilt),
        };
        Dictionary<XscnResource, XscnResource> returned = new(ReferenceEqualityComparer.Instance);
        foreach ((XscnResource converted, XscnResource copy) in copies)
        {
            returned[converted] = rebuilt.GetValueOrDefault(copy) ?? copy;
        }

        return new CarriedDocument(named, returned, Followers(rebuilt));
    }

    // The properties whose name gives another value than they hold, each by its resource in the document returned.
    private ImmutableArray<ThemeNameFollower> Followers(Dictionary<XscnResource, XscnResource> rebuilt)
    {
        var chains = new XscnThemeNameChains<XscnProperty>(
            property => kept.TryGetValue(property, out KeptName? name) ? (name.Item, null) : (null, property.Value),
            _ => throw new UnreachableException("Names that lead back to themselves were kept.")
        );
        ImmutableArray<ThemeNameFollower>.Builder followers = ImmutableArray.CreateBuilder<ThemeNameFollower>();
        foreach ((XscnProperty property, KeptName name) in kept)
        {
            if (chains.EndOf(property) is XscnScalar end && property.Value != end)
            {
                followers.Add(new ThemeNameFollower(rebuilt[name.Holder], property.GodotName, end.Value));
            }
        }

        return followers.ToImmutable();
    }

    private void JudgeMatched(XscnThemeReach reach)
    {
        foreach (XscnProperty property in reach.Resource.Properties)
        {
            if (earlier.TryGetValue(property, out XscnProperty? before) && NamedItem(reach, property, before) is { } item)
            {
                kept[property] = new KeptName(before.Reference!, item, reach.Resource);
            }
        }
    }

    // Godot saves no property that holds its class's default. A theme item has no default, so one that is gone stays gone.
    private void JudgeLeftOut(XscnThemeReach reach)
    {
        List<XscnProperty> back = [];
        foreach (XscnProperty before in leftOut.GetValueOrDefault(reach.Resource) ?? [])
        {
            if (Default(reach.Resource, before.GodotName) is { } property && NamedItem(reach, property, before) is { } item)
            {
                kept[property] = new KeptName(before.Reference!, item, reach.Resource);
                back.Add(property);
            }
        }

        if (back.Count > 0)
        {
            added[reach.Resource] = back;
        }
    }

    private XscnProperty? Default(XscnResource resource, string godotName) =>
        resource.Type is XscnClassType { Class: var cls } && metadata.FindDefault(cls, godotName) is { } known
            ? new XscnProperty(godotName, new XscnScalar(known.Value))
            : null;

    // The item a property's old name names, or null when the property may not keep the name.
    private XscnProperty? NamedItem(XscnThemeReach reach, XscnProperty property, XscnProperty before)
    {
        if (
            XscnThemeNames.KindAt(property.GodotName, TypeOf(reach.Resource, property.GodotName), reach.IsTheme) is not { } kind
            || !XscnThemeNames.TrySplit(before.Reference!, out string type, out string itemName)
        )
        {
            return null;
        }

        XscnProperty? item = reach.Scope.Find(XscnThemeItemNames.Compose(type, kind, itemName));
        return item is not null && XscnThemeNames.IsOfKind(item.Value, kind) && (property.Value == before.Value || property.Value == item.Value)
            ? item
            : null;
    }

    // The type a property's attribute is read as; one that only an x:Prop can set is read as no type.
    private XscnValueType TypeOf(XscnResource resource, string godotName)
    {
        GodotClassInfo? cls = (resource.Type as XscnClassType)?.Class;
        return attributeNames.AttributeName(cls, godotName) is { } name ? attributeNames.Resolve(cls, name).Type : XscnValueType.Unknown;
    }

    // A name names the last of an item set more than once, so when Godot saved fewer of them than the file had, names that led
    // to a value may lead back to themselves. One name of each such ring gives way to its value.
    private void BreakRings()
    {
        HashSet<XscnProperty> settled = new(ReferenceEqualityComparer.Instance);
        foreach (XscnProperty first in kept.Keys.ToList())
        {
            HashSet<XscnProperty> path = new(ReferenceEqualityComparer.Instance);
            XscnProperty current = first;
            while (!settled.Contains(current) && kept.TryGetValue(current, out KeptName? name))
            {
                if (!path.Add(current))
                {
                    kept.Remove(current);
                    break;
                }

                current = name.Item;
            }

            settled.UnionWith(path);
        }
    }

    private XscnNodeElement Rewrite(XscnNodeElement node, Dictionary<XscnResource, XscnResource> rebuilt) =>
        node with
        {
            Properties = Rewrite(node.Properties, rebuilt),
            Children = [.. node.Children.Select(child => Rewrite(child, rebuilt))],
        };

    private XscnResource Rewrite(XscnResource resource, Dictionary<XscnResource, XscnResource> rebuilt)
    {
        XscnResource copy = resource with { Properties = Rewrite([.. resource.Properties, .. added.GetValueOrDefault(resource) ?? []], rebuilt) };
        rebuilt[resource] = copy;
        return copy;
    }

    private ImmutableArray<XscnProperty> Rewrite(ImmutableArray<XscnProperty> properties, Dictionary<XscnResource, XscnResource> rebuilt) =>
        [.. properties.Select(property => Rewrite(property, rebuilt))];

    private XscnProperty Rewrite(XscnProperty property, Dictionary<XscnResource, XscnResource> rebuilt)
    {
        if (property.Value is XscnInline inline)
        {
            return property with { Value = new XscnInline(Rewrite(inline.Resource, rebuilt)) };
        }

        return kept.TryGetValue(property, out KeptName? name) ? property with { Reference = name.Name } : property;
    }

    /// <summary>A name a property keeps.</summary>
    /// <param name="Name">The name, without braces.</param>
    /// <param name="Item">The Theme's property it names.</param>
    /// <param name="Holder">The resource that holds the property that keeps the name.</param>
    private sealed record KeptName(string Name, XscnProperty Item, XscnResource Holder);
}
