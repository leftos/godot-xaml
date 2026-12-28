using GodotXaml.Core.Metadata;

namespace GodotXaml.Core.Xscn;

/// <summary>
/// Which of a Theme's properties its <c>x:ThemeType</c> elements hold. The writer lays a Theme out by it, and the conversion
/// decides by it which sub_resources go in place and which types keep their comments, so the two never disagree.
/// </summary>
internal static class XscnThemeLayout
{
    // The class whose resources, and those of every class inheriting it, hold theme types.
    private const string ThemeClass = "Theme";

    /// <summary>Whether a class's resources are Themes.</summary>
    /// <param name="metadata">The engine classes.</param>
    /// <param name="cls">The class, or null when it is not known; one the metadata does not have is never a Theme.</param>
    public static bool IsTheme(GodotMetadata metadata, GodotClassInfo? cls) =>
        cls is not null && metadata.FindClass(cls.Name) is { } known && metadata.Inherits(known, ThemeClass);

    /// <summary>Whether a resource's type is a Theme.</summary>
    /// <param name="metadata">The engine classes.</param>
    /// <param name="type">The resource's type.</param>
    public static bool IsTheme(GodotMetadata metadata, XscnType type) => IsTheme(metadata, (type as XscnClassType)?.Class);

    /// <summary>The names a resource sets more than once.</summary>
    /// <param name="godotNames">The Godot name of each of its properties.</param>
    /// <returns>Each name that occurs again.</returns>
    public static HashSet<string> RepeatedNames(IEnumerable<string> godotNames)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        return godotNames.Where(name => !seen.Add(name)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether an <c>x:ThemeType</c> can hold a resource in place for an item.</summary>
    /// <param name="godotName">The item's Godot name.</param>
    /// <param name="repeated">Whether the Theme sets the name more than once.</param>
    public static bool CanHoldInline(string godotName, bool repeated) =>
        !repeated && XscnThemeItemNames.Split(godotName) is { } name && name.Kind.Type == XscnTreeReader.ObjectType;

    /// <summary>The theme types whose <c>x:ThemeType</c> elements hold at least one of a Theme's properties.</summary>
    /// <param name="properties">The Theme's properties.</param>
    /// <returns>The types' names.</returns>
    public static HashSet<string> GroupedTypes(IReadOnlyCollection<XscnProperty> properties)
    {
        HashSet<string> repeated = RepeatedNames(properties.Select(property => property.GodotName));
        return properties
            .Where(property => IsGrouped(property, repeated.Contains(property.GodotName)))
            .Select(property => XscnThemeItemNames.Split(property.GodotName)!.Value.Type)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether an <c>x:ThemeType</c> holds a property; any other stays an element or attribute of the Theme's own.</summary>
    /// <param name="property">The Theme's property.</param>
    /// <param name="repeated">Whether the Theme sets its name more than once.</param>
    public static bool IsGrouped(XscnProperty property, bool repeated) =>
        property.Value is XscnInline ? CanHoldInline(property.GodotName, repeated) : AttributeText(property, repeated) is not null;

    /// <summary>The attribute text of an item that holds no resource in place.</summary>
    /// <param name="property">The Theme's property, its value no <see cref="XscnInline"/>.</param>
    /// <param name="repeated">Whether the Theme sets its name more than once.</param>
    /// <returns>
    /// The text: the name the property was read from, else one that reads back as the same value; null for a property no
    /// <c>x:ThemeType</c> holds: one it cannot name, a value not of its kind's type, and one with comments, which a start tag
    /// has no room for.
    /// </returns>
    public static string? AttributeText(XscnProperty property, bool repeated) =>
        FitsStartTag(property, repeated) && XscnThemeItemNames.Split(property.GodotName) is { } name ? TextAs(property, name.Kind.Type) : null;

    private static bool FitsStartTag(XscnProperty property, bool repeated) =>
        !repeated && property.Value is not XscnInvalid && property.LeadingComments.IsEmpty && property.TrailingComments.IsEmpty;

    private static string? TextAs(XscnProperty property, XscnValueType type)
    {
        string? text = XscnThemeNames.TextOf(property, type) ?? (XscnValueText.Write(property.Value, type) as XscnAttributeText)?.Text;
        return text is not null && XscnWriter.FirstForbidden(text) < 0 ? text : null;
    }
}
