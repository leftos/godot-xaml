using GodotXaml.Core.Metadata;

namespace GodotXaml.Core.Conversion;

/// <summary>
/// The property names a Godot class adds in its <c>_get_property_list</c> instead of ClassDB, which the metadata dump does not
/// list, so a name one of a class's families covers is a property the class has even when its metadata lacks it.
/// </summary>
public static class DynamicProperties
{
    /// <summary>
    /// Whether a class, or one of its ancestors in the metadata, lists a property name dynamically, by the same match the
    /// property order makes: a prefix family matches every name it starts, and an exact family only the name it names.
    /// </summary>
    /// <param name="metadata">The metadata holding the class hierarchy.</param>
    /// <param name="cls">The class whose dynamic families, and its ancestors', are tried.</param>
    /// <param name="godotName">The property's Godot name.</param>
    /// <returns>Whether a family of the class or one of its ancestors names the property, by its prefix or its exact name.</returns>
    public static bool Lists(GodotMetadata metadata, GodotClassInfo cls, string godotName) =>
        metadata.AncestorsOf(cls).SelectMany(ancestor => DynamicPropertyFamilies.Of(ancestor.Name)).Any(family => Matches(family, godotName));

    private static bool Matches(DynamicPropertyFamilies.DynamicFamily family, string godotName) =>
        family.Literal is { } literal ? PropertyOrder.MatchesLiteral(literal, godotName) : family.Pattern.IsMatch(godotName);
}
