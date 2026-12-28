using System.Collections.Immutable;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Conversion;

// Moving near-hex colors onto their hex value: which colors move, every place a document holds one, and what stays.
public sealed class ColorSnapTests
{
    private const string X = BackHelpers.X;
    private const string Near = "Color(0.352941, 0, 0, 1)";

    [Theory]
    [InlineData("0.352941, 0, 0, 1", "#5a0000")]
    [InlineData("0, 0.352941, 0.352941, 1", "#005a5a")]
    [InlineData("0, 0, 0, 0.92", "#000000eb")]
    [InlineData("1, 1, 1, 0.5", "#ffffff80")]
    [InlineData("1.0000001, 0, 0, 1", "#ff0000")]
    [InlineData("0.999999, 1, 1, 1", "#ffffff")]
    public void ANearColorMoves(string components, string hex)
    {
        ColorSnapResult result = Snap(Modulate(components));

        ColorSnapEntry entry = Assert.Single(result.Moved);
        Assert.Empty(result.Left);
        Assert.Equal(hex, GodotColorHex.Write(entry.New!));
        Assert.Equal(("modulate", entry.New), (entry.Property, ColorOf(result.Document.Root)));
    }

    [Theory]
    [InlineData("0.5, 0, 0, 1")]
    [InlineData("0.352941, 0.5, 0, 0.92")]
    [InlineData("1.5, 0, 0, 1")]
    [InlineData("-0.1, 0, 0, 1")]
    [InlineData("0, nan, 0, 1")]
    [InlineData("0, 0, inf, 1")]
    [InlineData("0.352941, 0, 0, 1.5")]
    [InlineData("0.352941, 0, 0, -0.1")]
    [InlineData("0.352941, 0, 0, nan")]
    public void AColorNoHexColorIsCloseToIsLeftWhole(string components)
    {
        XscnDocument document = Parse(Modulate(components));

        ColorSnapResult result = ColorSnap.Of(document);

        Assert.Empty(result.Moved);
        ColorSnapEntry entry = Assert.Single(result.Left);
        Assert.Null(entry.New);
        Assert.Equal(ColorOf(document.Root), entry.Old);
        Assert.Same(document, result.Document);
    }

    [Theory]
    [InlineData("#5a0000")]
    [InlineData("1, 0, 0, 1")]
    [InlineData("0, 0, 0, 0")]
    public void AColorThatIsHexAlreadyIsNeitherMovedNorLeft(string components)
    {
        XscnDocument document = Parse(Modulate(components));

        ColorSnapResult result = ColorSnap.Of(document);

        Assert.Empty(result.Entries);
        Assert.Same(document, result.Document);
    }

    [Fact]
    public void MovesTheRootsNodesAndOverridesProperties()
    {
        ColorSnapResult result = Snap(
            $"""
            <Control {X} xmlns:c="res://ui/" Name="Root" Modulate="0.352941, 0, 0, 1">
              <Panel Name="P" SelfModulate="0.352941, 0, 0, 1" />
              <c:Modal Name="M">
                <x:Override Path="Centre">
                  <x:Prop Name="modulate" Value="Color(0.352941, 0, 0, 1)" />
                </x:Override>
              </c:Modal>
            </Control>
            """
        );

        Assert.Equal(["modulate", "self_modulate", "modulate"], result.Moved.Select(entry => entry.Property));
        AssertNoNearColor(result.Document);
    }

    [Fact]
    public void MovesTableAndInlineResourcesAtAnyDepth()
    {
        ColorSnapResult result = Snap(
            $"""
            <PanelContainer {X} Name="Root">
              <x:Resources>
                <StyleBoxFlat x:Key="Table" BgColor="0.352941, 0, 0, 1" />
              </x:Resources>
              <PanelContainer.ThemeOverrideStyles.panel>
                <StyleBoxTexture>
                  <StyleBoxTexture.Texture>
                    <CanvasTexture SpecularColor="0.352941, 0, 0, 1" />
                  </StyleBoxTexture.Texture>
                </StyleBoxTexture>
              </PanelContainer.ThemeOverrideStyles.panel>
            </PanelContainer>
            """
        );

        Assert.Equal(["bg_color", "specular_color"], result.Moved.Select(entry => entry.Property));
        AssertNoNearColor(result.Document);
    }

    [Fact]
    public void AThemeItemIsAtItsThemeTypesElement()
    {
        ColorSnapResult result = Snap(
            $"""
            <Control {X} Name="Root">
              <Control.Theme>
                <Theme>
                  <x:ThemeType Name="Label" Colors.font_color="0.352941, 0, 0, 1" />
                </Theme>
              </Control.Theme>
            </Control>
            """
        );

        ColorSnapEntry entry = Assert.Single(result.Moved);
        XscnResource theme = Assert.IsType<XscnInline>(Assert.Single(((XscnNode)result.Document.Root).Properties).Value).Resource;
        Assert.Equal("Label/colors/font_color", entry.Property);
        Assert.Equal(Assert.Single(theme.ThemeTypes).Span, entry.Span);
        Assert.NotEqual(theme.Span, entry.Span);
    }

    [Fact]
    public void MovesAResourceRoot()
    {
        XscnDocument document = Parse($"""<StyleBoxFlat {X} BgColor="0.352941, 0, 0, 1" />""", XscnDocumentKind.Resource);

        ColorSnapResult result = ColorSnap.Of(document);

        Assert.Equal("bg_color", Assert.Single(result.Moved).Property);
        Assert.Equal(document.Root.Span, result.Moved[0].Span);
    }

    [Fact]
    public void MovesAConnectionsBinds()
    {
        ColorSnapResult result = Snap($"""<Button {X} Name="Root"><x:Connect Signal="Pressed" Method="M" Binds="[{Near}, 5]" /></Button>""");

        Assert.Equal("Binds", Assert.Single(result.Moved).Property);
        Assert.Contains("Binds=\"[#5a0000]", Write(result.Document).Replace(", 5", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[{0}, 1]", "[#5a0000, 1]")]
    [InlineData("Array[Color]([{0}])", "Array[Color]([#5a0000])")]
    [InlineData("[[{0}]]", "[[#5a0000]]")]
    [InlineData("Object(Node,\"modulate\":{0},\"list\":[{0}])", "Object(Node,\"modulate\":#5a0000,\"list\":[#5a0000])")]
    public void MovesColorsInsideAValue(string godotText, string expected)
    {
        var value = new XscnScalar(GodotValueReader.Read(godotText.Replace("{0}", Near, StringComparison.Ordinal)));
        XscnDocument document = WithMetadata(value);

        ColorSnapResult result = ColorSnap.Of(document);

        XscnValue moved = ((XscnNode)result.Document.Root).Properties[0].Value;
        Assert.Equal(
            new XscnScalar(GodotValueReader.Read(expected.Replace("#5a0000", "Color(0.3529412, 0, 0, 1)", StringComparison.Ordinal))),
            moved
        );
        Assert.Empty(result.Left);
    }

    [Fact]
    public void MovesADictionarysKeysAndValues()
    {
        XscnDocument document = WithMetadata(new XscnScalar(GodotValueReader.Read($"{{{Near}: {Near}}}")));

        ColorSnapResult result = ColorSnap.Of(document);

        GodotEntry entry = Assert.Single(EntriesOf(result.Document));
        Assert.Equal("#5a0000", GodotColorHex.Write((GodotReal)entry.Key));
        Assert.Equal("#5a0000", GodotColorHex.Write((GodotReal)entry.Value));
        Assert.Equal(2, result.Moved.Length);
    }

    [Fact]
    public void KeysThatWouldBecomeEqualAllStayAndTheirValuesStillMove()
    {
        // #5a0000 and the near color beside it would be one key.
        string text = $"{{{Near}: {Near}, Color(0.35294119, 0, 0, 1): 2, Color(0, 0.352941, 0, 1): 3}}";
        XscnDocument document = WithMetadata(new XscnScalar(GodotValueReader.Read(text)));

        ColorSnapResult result = ColorSnap.Of(document);

        Assert.Equal(EntriesOf(document).Select(entry => entry.Key), EntriesOf(result.Document).Select(entry => entry.Key));
        Assert.Equal("#5a0000", GodotColorHex.Write((GodotReal)EntriesOf(result.Document)[0].Value));
        Assert.Single(result.Moved);
        Assert.Equal(2, result.Left.Length);
    }

    [Fact]
    public void APackedColorArrayIsNeitherMovedNorNamed()
    {
        XscnDocument document = WithMetadata(new XscnScalar(GodotValueReader.Read("[PackedColorArray(0.352941, 0, 0, 1)]")));

        ColorSnapResult result = ColorSnap.Of(document);

        Assert.Empty(result.Entries);
        Assert.Same(document, result.Document);
    }

    [Fact]
    public void ASecondRunMovesNothing()
    {
        XscnDocument first = Snap(Modulate("0.352941, 0, 0, 0.92")).Document;

        ColorSnapResult second = ColorSnap.Of(Parse(Write(first)));

        Assert.Empty(second.Entries);
    }

    [Fact]
    public void ADocumentWithNoNearColorComesBackTheSame()
    {
        XscnDocument document = Parse(
            $"""<Control {X} Name="Root" Modulate="#336699"><Panel Name="P" /><x:Prop Name="metadata/a" Value="[1]" /></Control>"""
        );

        Assert.Same(document, ColorSnap.Of(document).Document);
    }

    [Fact]
    public void CommentsOrderAndSpansStayAndEntriesAreInDocumentOrder()
    {
        string source = $"""
            <Control {X} Name="Root">
              <!-- the first -->
              <Panel Name="A" Modulate="0.5, 0, 0, 1" SelfModulate="0.352941, 0, 0, 1" />
              <Panel Name="B" Modulate="0.352941, 0, 0, 1" />
            </Control>
            """;

        ColorSnapResult result = Snap(source);

        Assert.Equal(["modulate", "self_modulate", "modulate"], result.Entries.Select(entry => entry.Property));
        string expected = source.Replace("0.352941, 0, 0, 1", "#5a0000", StringComparison.Ordinal);
        Assert.Equal(Write(Parse(expected)), Write(result.Document));
        var before = (XscnNode)Parse(source).Root;
        Assert.Equal(before.Children.Select(child => child.Span), ((XscnNode)result.Document.Root).Children.Select(child => child.Span));
    }

    // A StyleBox property set twice is written as x:Prop elements, which take a color and no name.
    [Fact]
    public void ANamedValueTheWriterWritesOutMovesWithItsItem()
    {
        ColorSnapResult result = ColorSnap.Of(Palette("0.352941, 0, 0, 1", """<x:Prop Name="bg_color" Value="Color(0, 0, 0, 1)" />"""));

        Assert.Equal("Palette/colors/blood", Assert.Single(result.Entries).Property);
        string written = Write(result.Document);
        Assert.DoesNotContain("0.352941", written, StringComparison.Ordinal);
        Assert.Empty(ColorSnap.Of(Parse(written, XscnDocumentKind.Resource)).Entries);
    }

    [Fact]
    public void ANamedUserWrittenAsAnAttributeKeepsItsName()
    {
        ColorSnapResult result = ColorSnap.Of(Palette("0.352941, 0, 0, 1", ""));

        Assert.Contains("BgColor=\"{Palette.blood}\"", Write(result.Document), StringComparison.Ordinal);
    }

    [Fact]
    public void ANamedColorThatIsLeftIsListedOnceForItsItem()
    {
        ColorSnapResult result = ColorSnap.Of(Palette("0.5, 0, 0, 1", ""));

        Assert.Empty(result.Moved);
        Assert.Equal("Palette/colors/blood", Assert.Single(result.Left).Property);
    }

    // A theme with one palette color and a style box that takes it by name.
    private static XscnDocument Palette(string blood, string more) =>
        Parse(
            $$"""
            <Theme {{X}}>
              <x:Resources>
                <StyleBoxFlat x:Key="Box" BgColor="{Palette.blood}">{{more}}</StyleBoxFlat>
              </x:Resources>
              <x:ThemeType Name="Palette" Colors.blood="{{blood}}" />
            </Theme>
            """,
            XscnDocumentKind.Resource
        );

    private static string Modulate(string components) => $"""<Control {X} Name="Root" Modulate="{components}" />""";

    private static ColorSnapResult Snap(string text) => ColorSnap.Of(Parse(text));

    private static XscnDocument Parse(string text, XscnDocumentKind kind = XscnDocumentKind.Scene)
    {
        XscnParseResult parsed = XscnParser.Parse(text, kind, BackHelpers.TestMetadata);
        Assert.Empty(parsed.Diagnostics);
        return parsed.Document;
    }

    private static string Write(XscnDocument document) => XscnWriter.Write(document, BackHelpers.TestMetadata);

    private static XscnDocument WithMetadata(XscnValue value)
    {
        XscnDocument document = Parse($"""<Control {X} Name="Root" />""");
        return document with { Root = (XscnNode)document.Root with { Properties = [new XscnProperty("metadata/a", value)] } };
    }

    private static GodotReal ColorOf(XscnElement root) => (GodotReal)((XscnScalar)((XscnNode)root).Properties[0].Value).Value;

    private static ImmutableArray<GodotEntry> EntriesOf(XscnDocument document) =>
        ((GodotDictionary)((XscnScalar)((XscnNode)document.Root).Properties[0].Value).Value).Entries;

    private static void AssertNoNearColor(XscnDocument document) => Assert.DoesNotContain("0.352941", Write(document), StringComparison.Ordinal);
}
