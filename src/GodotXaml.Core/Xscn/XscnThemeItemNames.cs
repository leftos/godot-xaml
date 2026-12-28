using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Xml;

namespace GodotXaml.Core.Xscn;

/// <summary>A kind of item a theme type holds.</summary>
/// <param name="GodotName">The kind's segment of a Godot property name (<c>font_sizes</c>).</param>
/// <param name="AttributeName">The kind's name in the format (<c>FontSizes</c>).</param>
/// <param name="Type">The type every item of the kind has.</param>
internal sealed record XscnThemeItemKind(string GodotName, string AttributeName, XscnValueType Type);

/// <summary>The parts of a Theme property's Godot name.</summary>
/// <param name="Type">The theme type.</param>
/// <param name="Kind">The item's kind.</param>
/// <param name="Item">The item; empty for <see cref="XscnThemeItemNames.Base"/>, which has none.</param>
internal readonly record struct XscnThemeItemName(string Type, XscnThemeItemKind Kind, string Item);

/// <summary>
/// The names of a Theme's items: <c>type/kind/item</c> and <c>type/base_type</c> in Godot (scene/resources/theme.cpp,
/// <c>Theme::_get_property_list</c>), and the attributes of an <c>x:ThemeType</c> (<c>Colors.font_color</c>, <c>Base</c>).
/// </summary>
internal static class XscnThemeItemNames
{
    /// <summary>The type's variation base, which is one property of the type and names no item.</summary>
    public static readonly XscnThemeItemKind Base = new("base_type", "Base", new XscnValueType("StringName", null));

    /// <summary>The sounds, which Godot has from 4.8 on.</summary>
    public static readonly XscnThemeItemKind Sounds = new("sounds", "Sounds", XscnTreeReader.ObjectType);

    /// <summary>Every kind; no other is part of the format.</summary>
    public static ImmutableArray<XscnThemeItemKind> Kinds { get; } =
    [
        Base,
        new("colors", "Colors", new XscnValueType("Color", null)),
        new("constants", "Constants", new XscnValueType("int", null)),
        new("font_sizes", "FontSizes", new XscnValueType("int", null)),
        new("fonts", "Fonts", XscnTreeReader.ObjectType),
        new("icons", "Icons", XscnTreeReader.ObjectType),
        new("styles", "Styles", XscnTreeReader.ObjectType),
        Sounds,
    ];

    // The kinds that hold items, by each of their names.
    private static readonly FrozenDictionary<string, XscnThemeItemKind> ByGodotName = ItemKinds(kind => kind.GodotName);
    private static readonly FrozenDictionary<string, XscnThemeItemKind> ByAttributeName = ItemKinds(kind => kind.AttributeName);

    /// <summary>The Godot name of a type's item.</summary>
    /// <param name="type">The theme type.</param>
    /// <param name="kind">The item's kind.</param>
    /// <param name="item">The item; not used for <see cref="Base"/>.</param>
    /// <returns>The name, such as <c>Button/colors/font_color</c>.</returns>
    public static string Compose(string type, XscnThemeItemKind kind, string item) =>
        kind == Base ? $"{type}/{kind.GodotName}" : $"{type}/{kind.GodotName}/{item}";

    /// <summary>The attribute of <c>x:ThemeType</c> that sets an item.</summary>
    /// <param name="kind">The item's kind.</param>
    /// <param name="item">The item; not used for <see cref="Base"/>.</param>
    /// <returns>The name, such as <c>Colors.font_color</c>.</returns>
    public static string AttributeName(XscnThemeItemKind kind, string item) => kind == Base ? kind.AttributeName : $"{kind.AttributeName}.{item}";

    /// <summary>The parts of a Godot name an <c>x:ThemeType</c> can say.</summary>
    /// <param name="godotName">The property's Godot name.</param>
    /// <returns>The parts, which <see cref="Compose"/> joins to the same name, or null for a name only <c>x:Prop</c> can say.</returns>
    public static XscnThemeItemName? Split(string godotName) =>
        godotName.Split('/') switch
        {
            [{ Length: > 0 } type, "base_type"] => new XscnThemeItemName(type, Base, ""),
            [{ Length: > 0 } type, var kindName, var item] when ByGodotName.TryGetValue(kindName, out XscnThemeItemKind? kind) && IsItem(item) =>
                new XscnThemeItemName(type, kind, item),
            _ => null,
        };

    /// <summary>The kind and the item an attribute of <c>x:ThemeType</c> names.</summary>
    /// <param name="attributeName">The attribute's name, without a prefix.</param>
    /// <returns>The kind and the item, or null for a name that is no item's.</returns>
    public static (XscnThemeItemKind Kind, string Item)? SplitAttribute(string attributeName)
    {
        if (attributeName == Base.AttributeName)
        {
            return (Base, "");
        }

        int dot = attributeName.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && ByAttributeName.TryGetValue(attributeName[..dot], out XscnThemeItemKind? kind) && IsItem(attributeName[(dot + 1)..])
            ? (kind, attributeName[(dot + 1)..])
            : null;
    }

    /// <summary>Whether an <c>x:ThemeType</c> can say a Godot name; any other stays an <c>x:Prop</c>.</summary>
    /// <param name="godotName">The property's Godot name.</param>
    public static bool IsSayable(string godotName) => Split(godotName) is not null;

    // Kind.item is an XML name when every character of the item may follow a name's first; a dot would read as another item.
    private static bool IsItem(string item) => item.Length > 0 && item.All(c => c != '.' && XmlConvert.IsNCNameChar(c));

    private static FrozenDictionary<string, XscnThemeItemKind> ItemKinds(Func<XscnThemeItemKind, string> name) =>
        Kinds.Where(kind => kind != Base).ToFrozenDictionary(name, StringComparer.Ordinal);
}
