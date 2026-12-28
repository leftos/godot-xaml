namespace GodotXaml.Core.Xscn;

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

    /// <summary>The text that writes a property as the name it was read from.</summary>
    /// <param name="property">The property.</param>
    /// <param name="type">The type its text is read as.</param>
    /// <returns>The name in braces, or null for a property that is written as its value.</returns>
    public static string? TextOf(XscnProperty property, XscnValueType type) =>
        property.Reference is { } name && IsSlot(type) && TrySplit(name, out _, out _) ? "{" + name + "}" : null;
}
