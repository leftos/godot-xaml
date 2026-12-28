using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

// The names an x:ThemeType can say, and how a Theme's Godot names and the element's attributes map to one another.
public sealed class XscnThemeItemNamesTests
{
    [Theory]
    [InlineData("Button/base_type", "Button", "Base")]
    [InlineData("Button/colors/font_color", "Button", "Colors.font_color")]
    [InlineData("Button/constants/separation", "Button", "Constants.separation")]
    [InlineData("Button/font_sizes/font_size", "Button", "FontSizes.font_size")]
    [InlineData("Button/fonts/font", "Button", "Fonts.font")]
    [InlineData("Button/icons/icon", "Button", "Icons.icon")]
    [InlineData("Button/styles/normal", "Button", "Styles.normal")]
    [InlineData("Button/sounds/click", "Button", "Sounds.click")]
    [InlineData("0/colors/x", "0", "Colors.x")]
    [InlineData("My Type/colors/x", "My Type", "Colors.x")]
    [InlineData("A-B/colors/x", "A-B", "Colors.x")]
    [InlineData("A.B/colors/x", "A.B", "Colors.x")]
    [InlineData("Größe/base_type", "Größe", "Base")]
    [InlineData("T/colors/0x", "T", "Colors.0x")]
    [InlineData("T/colors/é", "T", "Colors.é")]
    [InlineData("T/colors/a-b", "T", "Colors.a-b")]
    [InlineData("base_type/base_type", "base_type", "Base")]
    public void ASayableNameMapsToItsAttributeAndBack(string godotName, string type, string attribute)
    {
        Assert.True(XscnThemeItemNames.IsSayable(godotName));
        XscnThemeItemName name = Assert.NotNull(XscnThemeItemNames.Split(godotName));
        Assert.Equal(type, name.Type);
        Assert.Equal(attribute, XscnThemeItemNames.AttributeName(name.Kind, name.Item));
        Assert.Equal((name.Kind, name.Item), XscnThemeItemNames.SplitAttribute(attribute));
        Assert.Equal(godotName, XscnThemeItemNames.Compose(name.Type, name.Kind, name.Item));
    }

    [Theory]
    [InlineData("")]
    [InlineData("T")]
    [InlineData("/colors/x")]
    [InlineData("/base_type")]
    [InlineData("T/colors")]
    [InlineData("T/colors/x/y")]
    [InlineData("T/bogus/x")]
    [InlineData("T/Colors/x")]
    [InlineData("T/base_type/x")]
    [InlineData("T/colors/")]
    [InlineData("T/colors/a.b")]
    [InlineData("T/colors/a b")]
    [InlineData("T/colors/a:b")]
    public void AnUnsayableNameHasNoParts(string godotName)
    {
        Assert.False(XscnThemeItemNames.IsSayable(godotName));
        Assert.Null(XscnThemeItemNames.Split(godotName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Name")]
    [InlineData("Colors")]
    [InlineData("Colors.")]
    [InlineData(".x")]
    [InlineData("Foo.x")]
    [InlineData("colors.x")]
    [InlineData("Base.x")]
    [InlineData("Colors.a.b")]
    public void AnAttributeThatIsNoItemHasNoParts(string attribute) => Assert.Null(XscnThemeItemNames.SplitAttribute(attribute));

    [Theory]
    [InlineData("Base", "StringName")]
    [InlineData("Colors", "Color")]
    [InlineData("Constants", "int")]
    [InlineData("FontSizes", "int")]
    [InlineData("Fonts", "Object")]
    [InlineData("Icons", "Object")]
    [InlineData("Styles", "Object")]
    [InlineData("Sounds", "Object")]
    public void AKindHasAFixedType(string attribute, string type) =>
        Assert.Equal(type, Assert.Single(XscnThemeItemNames.Kinds, kind => kind.AttributeName == attribute).Type.VariantType);
}
