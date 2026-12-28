using GodotXaml.Core.Metadata;
using GodotXaml.Core.Values;

namespace GodotXaml.Core.Xscn;

/// <summary>A resource whose properties may name items of a Theme.</summary>
/// <param name="Resource">The resource.</param>
/// <param name="Scope">The Theme whose items a name there names.</param>
/// <param name="IsTheme">Whether the resource is that Theme.</param>
internal sealed record XscnThemeReach(XscnResource Resource, XscnThemeScope Scope, bool IsTheme);

/// <summary>A Theme's items by Godot name, the last of a repeated one, built at the first look-up.</summary>
/// <param name="theme">The Theme.</param>
internal sealed class XscnThemeScope(XscnResource theme)
{
    private Dictionary<string, XscnProperty>? items;

    /// <summary>The Theme's property of a Godot name.</summary>
    /// <param name="godotName">The Godot name.</param>
    /// <returns>The property, or null when the Theme has none.</returns>
    public XscnProperty? Find(string godotName)
    {
        if (items is null)
        {
            items = new Dictionary<string, XscnProperty>(StringComparer.Ordinal);
            foreach (XscnProperty property in theme.Properties)
            {
                items[property.GodotName] = property;
            }
        }

        return items.GetValueOrDefault(godotName);
    }
}

/// <summary>
/// Follows names of theme items to the value at the end of each chain, with a loop and a memo: a chain may be as long as a
/// theme.
/// </summary>
/// <typeparam name="T">What stands for one name on a chain; two are the same when they are the same object.</typeparam>
/// <param name="step">The next name after one, or the value its chain ends in; neither when the name has no value.</param>
/// <param name="ring">Called with each ring of names that lead back to themselves, which have no value.</param>
internal sealed class XscnThemeNameChains<T>(Func<T, (T? Next, XscnValue? End)> step, Action<List<T>> ring)
    where T : class
{
    private readonly Dictionary<T, XscnValue?> ends = new(ReferenceEqualityComparer.Instance);

    /// <summary>The value a name gives.</summary>
    /// <param name="first">The name.</param>
    /// <returns>The value at the end of its chain, or null when it has none.</returns>
    public XscnValue? EndOf(T first)
    {
        List<T> path = [];
        HashSet<T> onPath = new(ReferenceEqualityComparer.Instance);
        T? next = first;
        XscnValue? end = null;
        while (next is { } current && !ends.TryGetValue(current, out end))
        {
            if (!onPath.Add(current))
            {
                ring(path[path.FindIndex(member => ReferenceEquals(member, current))..]);
                break;
            }

            path.Add(current);
            (next, end) = step(current);
        }

        foreach (T member in path)
        {
            ends[member] = end;
        }

        return end;
    }
}

/// <summary>What a name of a theme item (<c>{Palette.blood}</c>) is, for the reader and the writer alike.</summary>
internal static class XscnThemeNames
{
    /// <summary>The theme type and the item a name is made of.</summary>
    /// <param name="name">The name, without braces.</param>
    /// <param name="type">The theme type, the name up to its last dot.</param>
    /// <param name="item">The item, the name after its last dot.</param>
    /// <returns>Whether the text is a name: one the <c>{Key}</c> form holds, with both parts not empty.</returns>
    public static bool TrySplit(string name, out string type, out string item)
    {
        // An Object slot reads the {Key} form as a key; a name is that form.
        int dot = name.LastIndexOf('.');
        bool isName =
            dot > 0
            && dot < name.Length - 1
            && XscnValueText.Read("{" + name + "}", XscnTreeReader.ObjectType) is XscnKeyRef { Key: var key }
            && key == name;
        type = isName ? name[..dot] : "";
        item = isName ? name[(dot + 1)..] : "";
        return isName;
    }

    /// <summary>Whether a value of a type may be a name: a color, or an int with no enum or flag names.</summary>
    /// <param name="type">The type the value is read or written as.</param>
    public static bool IsSlot(XscnValueType type) => type.VariantType == "Color" || (type.VariantType == "int" && type.Names is null);

    /// <summary>
    /// The kind of item a name in a property's value names: an item of the three kinds that hold colors and whole numbers looks
    /// in its own kind, any other Color or int property in colors or constants.
    /// </summary>
    /// <param name="godotName">The property's Godot name.</param>
    /// <param name="type">The type its text is read as.</param>
    /// <param name="onTheme">Whether the property is a Theme's own.</param>
    /// <returns>The kind, or null where no name is read.</returns>
    public static XscnThemeItemKind? KindAt(string godotName, XscnValueType type, bool onTheme)
    {
        if (onTheme && XscnThemeItemNames.Split(godotName) is { } item && item.Kind.Type.VariantType is "Color" or "int")
        {
            return item.Kind;
        }

        return IsSlot(type) ? KindNamed(type.VariantType == "Color" ? "colors" : "constants") : null;
    }

    /// <summary>Whether a value is one an item of a kind of colors or whole numbers holds.</summary>
    /// <param name="value">The value.</param>
    /// <param name="kind">The kind.</param>
    public static bool IsOfKind(XscnValue value, XscnThemeItemKind kind) =>
        value is XscnScalar scalar
        && (kind.Type.VariantType == "Color" ? scalar.Value is GodotReal { Kind: GodotRealKind.Color } : scalar.Value is GodotInt);

    /// <summary>
    /// Every resource of a document that a Theme reaches: each Theme, and what is in place inside it, by the nearest Theme that
    /// encloses it. An <c>x:Resources</c> entry is inside the root when the root is a Theme.
    /// </summary>
    /// <param name="root">The document's root.</param>
    /// <param name="entries">The document's <c>x:Resources</c> entries.</param>
    /// <param name="metadata">The engine classes.</param>
    /// <returns>The resources, each with its Theme; those of the root come first.</returns>
    public static List<XscnThemeReach> Reached(XscnElement root, IEnumerable<XscnResource> entries, GodotMetadata metadata)
    {
        List<XscnThemeReach> reached = [];
        if (root is XscnNodeElement node)
        {
            Reach(node, metadata, reached);
        }
        else
        {
            Reach((XscnResource)root, null, metadata, reached);
        }

        // The root comes first of what it reaches, so a Theme's own scope is there to take.
        XscnThemeScope? rootScope =
            root is XscnResource && reached is [{ IsTheme: true } first, ..] && ReferenceEquals(first.Resource, root) ? first.Scope : null;
        foreach (XscnResource entry in entries)
        {
            Reach(entry, rootScope, metadata, reached);
        }

        return reached;
    }

    private static void Reach(XscnNodeElement node, GodotMetadata metadata, List<XscnThemeReach> reached)
    {
        ReachInPlace(node.Properties, null, metadata, reached);
        foreach (XscnNodeElement child in node.Children)
        {
            Reach(child, metadata, reached);
        }
    }

    private static void Reach(XscnResource resource, XscnThemeScope? outer, GodotMetadata metadata, List<XscnThemeReach> reached)
    {
        bool isTheme = XscnThemeLayout.IsTheme(metadata, resource.Type);
        XscnThemeScope? scope = isTheme ? new XscnThemeScope(resource) : outer;
        if (scope is not null)
        {
            reached.Add(new XscnThemeReach(resource, scope, isTheme));
        }

        ReachInPlace(resource.Properties, scope, metadata, reached);
    }

    private static void ReachInPlace(
        IEnumerable<XscnProperty> properties,
        XscnThemeScope? scope,
        GodotMetadata metadata,
        List<XscnThemeReach> reached
    )
    {
        foreach (XscnInline inline in properties.Select(property => property.Value).OfType<XscnInline>())
        {
            Reach(inline.Resource, scope, metadata, reached);
        }
    }

    private static XscnThemeItemKind KindNamed(string godotName) => XscnThemeItemNames.Kinds.First(kind => kind.GodotName == godotName);

    /// <summary>The text that writes a property as the name it was read from.</summary>
    /// <param name="property">The property.</param>
    /// <param name="type">The type its text is read as.</param>
    /// <returns>The name in braces, or null for a property that is written as its value.</returns>
    public static string? TextOf(XscnProperty property, XscnValueType type) =>
        property.Reference is { } name && IsSlot(type) && TrySplit(name, out _, out _) ? "{" + name + "}" : null;
}
