using System.Collections.Immutable;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Conversion;

/// <summary>
/// A property that keeps the name of a theme item (<c>{Palette.blood}</c>) while the document it was converted from holds
/// another value than the name gives.
/// </summary>
/// <param name="Resource">The resource that holds the property, as the converted document holds it.</param>
/// <param name="GodotName">The property's Godot name.</param>
/// <param name="Value">The color or whole number the name gives, which a load of the converted document sets.</param>
public sealed record ThemeNameFollower(XscnResource Resource, string GodotName, GodotValue Value);

/// <summary>A converted document and the issues met on the way.</summary>
/// <typeparam name="T">The target document's type.</typeparam>
/// <param name="Document">The converted document; with an error issue it is not the whole source.</param>
/// <param name="Issues">The issues, in the order they were found.</param>
public sealed record ConversionResult<T>(T Document, ImmutableArray<ConversionIssue> Issues)
{
    /// <summary>
    /// The ids of the sections: from <see cref="TscnToXscn"/> the ones the source had, for
    /// <see cref="ConversionOptions.KeepIds"/>; from <see cref="XscnToTscn"/> the ones the converted document got.
    /// </summary>
    public ConversionIds? Ids { get; init; }

    /// <summary>
    /// From <see cref="TscnToXscn"/>, the properties whose kept name gives another value than the source held: what the items
    /// that follow a changed palette take at the next load. Empty when there are none, and from <see cref="XscnToTscn"/>.
    /// </summary>
    public ImmutableArray<ThemeNameFollower> Followers { get; init; } = [];
}
