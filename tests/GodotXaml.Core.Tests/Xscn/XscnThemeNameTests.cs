using System.Globalization;
using System.Text;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Values;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

// {Type.item} in a theme names one of the theme's own items: the property holds that item's value and keeps the name.
public sealed class XscnThemeNameTests
{
    private const string X = "xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\"";
    private const string Red = "#880000";
    private const string Blue = "#000088";
    private const string Blood = "Palette.blood";
    private const string BloodType = """<x:ThemeType Name="Palette" Colors.blood="#880000" />""";

    private static readonly GodotMetadata Metadata = GodotMetadata.LoadBundled("4.7");

    [Fact]
    public void AColorIsReadFromAnItemLaterInTheFile()
    {
        XscnResource theme = Clean(Theme("""<x:ThemeType Name="T" Colors.a="{Palette.blood}" />""" + BloodType));

        AssertNamed(theme, "T/colors/a", Color(Red), Blood);
    }

    [Theory]
    [InlineData("""<x:Prop Name="T/colors/a" Value="{Palette.blood}" />""", """<x:ThemeType Name="Palette" Colors.blood="#880000" />""")]
    [InlineData(
        """<x:ThemeType Name="T" Colors.a="{Palette.blood}" />""",
        """<x:Prop Name="Palette/colors/blood" Value="Color(0.53333336, 0, 0, 1)" />"""
    )]
    [InlineData(
        """<x:Prop Name="T/colors/a" Value="{Palette.blood}" />""",
        """<x:Prop Name="Palette/colors/blood" Value="Color(0.53333336, 0, 0, 1)" />"""
    )]
    public void AnXPropNamesAndIsNamed(string user, string target)
    {
        XscnResource theme = Clean(Theme(user + target));

        AssertNamed(theme, "T/colors/a", theme.Property("Palette/colors/blood").Value, Blood);
    }

    [Fact]
    public void AnItemLooksInItsOwnKind()
    {
        XscnResource theme = Clean(
            Theme(
                """
                <x:ThemeType Name="Sizes" FontSizes.big="30" Constants.big="4" />
                <x:ThemeType Name="T" FontSizes.a="{Sizes.big}" Constants.a="{Sizes.big}" />
                """
            )
        );

        AssertNamed(theme, "T/font_sizes/a", Int(30), "Sizes.big");
        AssertNamed(theme, "T/constants/a", Int(4), "Sizes.big");
    }

    [Fact]
    public void AStyleBoxInAThemeTypeNamesColorsAndConstants()
    {
        XscnResource theme = Clean(
            Theme(
                BloodType
                    + """
                    <x:ThemeType Name="Sizes" Constants.w="3" />
                    <x:ThemeType Name="T">
                      <x:ThemeType.Styles.normal>
                        <StyleBoxFlat BgColor="{Palette.blood}" BorderWidthTop="{Sizes.w}" />
                      </x:ThemeType.Styles.normal>
                    </x:ThemeType>
                    """
            )
        );

        XscnResource box = Inline(theme.Property("T/styles/normal"));
        AssertNamed(box, "bg_color", Color(Red), Blood);
        AssertNamed(box, "border_width_top", Int(3), "Sizes.w");
    }

    [Fact]
    public void AStyleBoxInTheTableOfARootThemeResolves()
    {
        XscnParseResult result = Parse(
            Theme("""<x:Resources><StyleBoxFlat x:Key="Box" BgColor="{Palette.blood}" /></x:Resources>""" + BloodType),
            XscnDocumentKind.Resource
        );

        Assert.Empty(result.Diagnostics);
        AssertNamed(Assert.Single(result.Document.Resources), "bg_color", Color(Red), Blood);
    }

    [Fact]
    public void TheDefaultFontSizeNamesAConstant()
    {
        XscnParseResult result = Parse(
            $$"""<Theme {{X}} x:Godot="4.7" DefaultFontSize="{Sizes.big}"><x:ThemeType Name="Sizes" Constants.big="24" /></Theme>""",
            XscnDocumentKind.Resource
        );

        Assert.Empty(result.Diagnostics);
        AssertNamed((XscnResource)result.Document.Root, "default_font_size", Int(24), "Sizes.big");
    }

    [Fact]
    public void AThemeInASceneResolvesAgainstItself()
    {
        const string Body =
            BloodType
            + """
                <x:ThemeType Name="T" Colors.a="{Palette.blood}">
                  <x:ThemeType.Styles.normal><StyleBoxFlat BgColor="{Palette.blood}" /></x:ThemeType.Styles.normal>
                </x:ThemeType>
                """;
        XscnParseResult result = Parse(
            $"""<Control {X} x:Godot="4.7" Name="R"><x:Resources><Theme x:Key="Table">{Body}</Theme></x:Resources>"""
                + $"""<Control.Theme><Theme>{Body}</Theme></Control.Theme></Control>""",
            XscnDocumentKind.Scene
        );

        Assert.Empty(result.Diagnostics);
        XscnResource[] themes = [Assert.Single(result.Document.Resources), Inline(((XscnNode)result.Document.Root).Properties.Single())];
        foreach (XscnResource theme in themes)
        {
            AssertNamed(theme, "T/colors/a", Color(Red), Blood);
            AssertNamed(Inline(theme.Property("T/styles/normal")), "bg_color", Color(Red), Blood);
        }
    }

    [Fact]
    public void ANameOutsideAThemeStaysAnInvalidValue()
    {
        XscnParseResult result = Parse(
            $$"""
            <Control {{X}} x:Godot="4.7" Name="R" Modulate="{Palette.blood}">
              <x:Resources>
                <Theme x:Key="T">{{BloodType}}</Theme>
                <StyleBoxFlat x:Key="Box" BgColor="{Palette.blood}" />
              </x:Resources>
              <Label Name="L" ThemeOverrideColors.font_color="{Palette.blood}" />
            </Control>
            """,
            XscnDocumentKind.Scene
        );

        Assert.Equal(["GX0105", "GX0105", "GX0105"], Codes(result));
        string message = Assert.IsType<XscnInvalid>(XscnValueText.Read("{Palette.blood}", new XscnValueType("Color", null))).Message;
        Assert.All(result.Diagnostics, diagnostic => Assert.StartsWith(message, diagnostic.Message, StringComparison.Ordinal));
        var root = (XscnNode)result.Document.Root;
        XscnProperty[] users =
        [
            root.Property("modulate"),
            result.Document.Resources[1].Property("bg_color"),
            ((XscnNode)root.Children.Single()).Property("theme_override_colors/font_color"),
        ];
        Assert.All(users, AssertUnnamedInvalid);
    }

    [Fact]
    public void AThemeInATableOfARootThemeHasItsOwnItems()
    {
        XscnParseResult result = Parse(
            Theme(
                BloodType
                    + """
                    <x:ThemeType Name="Only" Colors.root="#111111" />
                    <x:Resources>
                      <Theme x:Key="Inner">
                        <x:ThemeType Name="Palette" Colors.blood="#000088" />
                        <x:ThemeType Name="T" Colors.a="{Palette.blood}" Colors.b="{Only.root}" />
                      </Theme>
                    </x:Resources>
                    """
            ),
            XscnDocumentKind.Resource
        );

        Assert.Equal(["GX0129"], Codes(result));
        XscnResource inner = Assert.Single(result.Document.Resources);
        AssertNamed(inner, "T/colors/a", Color(Blue), Blood);
        AssertUnnamedInvalid(inner.Property("T/colors/b"));
    }

    [Fact]
    public void AChainOfThreeGivesTheEndValue()
    {
        XscnResource theme = Clean(Theme("""<x:ThemeType Name="T" Colors.a="{T.b}" Colors.b="{T.c}" Colors.c="{Palette.blood}" />""" + BloodType));

        AssertNamed(theme, "T/colors/a", Color(Red), "T.b");
        AssertNamed(theme, "T/colors/b", Color(Red), "T.c");
        AssertNamed(theme, "T/colors/c", Color(Red), Blood);
    }

    [Fact]
    public void AChainOfTwentyThousandGivesTheEndValue()
    {
        const int Length = 20_000;
        var body = new StringBuilder();
        for (int i = 0; i < Length; i++)
        {
            body.Append(CultureInfo.InvariantCulture, $"<x:Prop Name=\"T/constants/c{i}\" Value=\"{{T.c{i + 1}}}\" />\n");
        }

        body.Append(CultureInfo.InvariantCulture, $"<x:Prop Name=\"T/constants/c{Length}\" Value=\"7\" />");

        XscnResource theme = Clean(Theme(body.ToString()));

        Assert.Equal(Length + 1, theme.Properties.Length);
        for (int i = 0; i < Length; i++)
        {
            Assert.Equal(Int(7), theme.Properties[i].Value);
            Assert.Equal($"T.c{i + 1}", theme.Properties[i].Reference);
        }
    }

    [Theory]
    [InlineData("""Colors.a="{T.a}" """, "{T.a}", "a")]
    [InlineData("""Colors.a="{T.b}" Colors.b="{T.c}" Colors.c="{T.a}" """, "{T.b}", "a b c")]
    [InlineData("""Colors.u="{T.a}" Colors.a="{T.b}" Colors.b="{T.a}" """, "{T.b}", "u a b")]
    public void ARingIsOneErrorAtItsFirstMember(string attributes, string first, string items)
    {
        string text = Theme($"""<x:ThemeType Name="T" {attributes}/>""");

        XscnParseResult result = Parse(text, XscnDocumentKind.Resource);

        Assert.Equal(["GX0129"], Codes(result));
        Assert.Equal(SpanOf(text, first), result.Diagnostics.Single().Span);
        var theme = (XscnResource)result.Document.Root;
        Assert.All(items.Split(' '), item => AssertUnnamedInvalid(theme.Property($"T/colors/{item}")));
    }

    [Theory]
    [InlineData("{Palette.gone}", "Palette/colors/gone")]
    [InlineData("{Gone.blood}", "Gone/colors/blood")]
    [InlineData("{Sizes.big}", "Sizes/colors/big")]
    public void ANameOfNoItemIsAnError(string name, string target)
    {
        string text = Theme($"""<x:ThemeType Name="T" Colors.a="{name}" /><x:ThemeType Name="Sizes" Constants.big="1" />""" + BloodType);

        XscnParseResult result = Parse(text, XscnDocumentKind.Resource);

        AssertOneError(result, XscnCodes.UnresolvedThemeName, SpanOf(text, name), target);
        XscnInvalid invalid = Assert.IsType<XscnInvalid>(((XscnResource)result.Document.Root).Property("T/colors/a").Value);
        Assert.Equal(name, invalid.Text);
    }

    [Fact]
    public void ATargetOfAnotherTypeIsAnError()
    {
        string text = Theme("""<x:ThemeType Name="T" Colors.a="{Palette.blood}" /><x:Prop Name="Palette/colors/blood" Value='"red"' />""");

        XscnParseResult result = Parse(text, XscnDocumentKind.Resource);

        AssertOneError(result, XscnCodes.UnresolvedThemeName, SpanOf(text, "{Palette.blood}"), "Palette/colors/blood");
        AssertUnnamedInvalid(((XscnResource)result.Document.Root).Property("T/colors/a"));
    }

    [Fact]
    public void AnInvalidTargetIsReportedOnlyAtTheTarget()
    {
        string text = Theme("""<x:ThemeType Name="T" Colors.a="{Palette.blood}" /><x:ThemeType Name="Palette" Colors.blood="nope" />""");

        XscnParseResult result = Parse(text, XscnDocumentKind.Resource);

        Assert.Equal(["GX0105"], Codes(result));
        Assert.Equal(SpanOf(text, "nope"), result.Diagnostics.Single().Span);
        AssertUnnamedInvalid(((XscnResource)result.Document.Root).Property("T/colors/a"));
    }

    [Fact]
    public void ATypeNameMayHoldADot()
    {
        XscnResource theme = Clean(Theme("""<x:ThemeType Name="T" Colors.a="{A.B.c}" /><x:ThemeType Name="A.B" Colors.c="#880000" />"""));

        AssertNamed(theme, "T/colors/a", Color(Red), "A.B.c");
    }

    [Theory]
    [InlineData("{Palette.}")]
    [InlineData("{.blood}")]
    [InlineData("{Palette}")]
    [InlineData("{ Palette.blood }")]
    public void TextThatIsNoNameStaysAnInvalidValue(string value)
    {
        XscnParseResult result = Parse(Theme($"""<x:ThemeType Name="T" Colors.a="{value}" />""" + BloodType), XscnDocumentKind.Resource);

        Assert.Equal(["GX0105"], Codes(result));
        XscnProperty user = ((XscnResource)result.Document.Root).Property("T/colors/a");
        Assert.Equal(XscnValueText.Read(value, new XscnValueType("Color", null)), user.Value);
        Assert.Null(user.Reference);
    }

    [Fact]
    public void AnEnumSlotKeepsItsOwnError()
    {
        XscnParseResult result = Parse(
            Theme("""<x:Resources><StyleBoxTexture x:Key="Box" AxisStretchHorizontal="{Palette.blood}" /></x:Resources>""" + BloodType),
            XscnDocumentKind.Resource
        );

        Assert.Equal(["GX0106"], Codes(result));
        AssertUnnamedInvalid(Assert.Single(result.Document.Resources).Property("axis_stretch_horizontal"));
    }

    [Theory]
    [InlineData("""<x:ThemeType Name="T" Styles.normal="{Box.a}" />""")]
    [InlineData("""<x:Prop Name="T/styles/normal" Value="{Box.a}" />""")]
    public void AnObjectSlotKeepsItsKey(string user)
    {
        XscnParseResult result = Parse(Theme("""<x:Resources><StyleBoxFlat x:Key="Box.a" /></x:Resources>""" + user), XscnDocumentKind.Resource);

        Assert.Equal(["GX0128"], Codes(result));
        XscnProperty property = ((XscnResource)result.Document.Root).Property("T/styles/normal");
        Assert.Equal(new XscnKeyRef("Box.a"), property.Value);
        Assert.Null(property.Reference);
    }

    [Fact]
    public void AnXPropThatIsNoItemKeepsItsKey()
    {
        XscnParseResult result = Parse(
            Theme(
                BloodType
                    + """
                    <x:Prop Name="default_base_scale" Value="{Palette.blood}" />
                    <x:Resources>
                      <StyleBoxFlat x:Key="Box"><x:Prop Name="T/colors/a" Value="{Palette.blood}" /></StyleBoxFlat>
                    </x:Resources>
                    """
            ),
            XscnDocumentKind.Resource
        );
        XscnParseResult scene = Parse(
            $$"""<Node {{X}} x:Godot="4.7" Name="R"><x:Prop Name="T/colors/a" Value="{Palette.blood}" /></Node>""",
            XscnDocumentKind.Scene
        );

        Assert.Empty(result.Diagnostics);
        Assert.Empty(scene.Diagnostics);
        XscnProperty[] users =
        [
            ((XscnResource)result.Document.Root).Property("default_base_scale"),
            Assert.Single(result.Document.Resources).Property("T/colors/a"),
            ((XscnNode)scene.Document.Root).Property("T/colors/a"),
        ];
        Assert.All(
            users,
            user =>
            {
                Assert.Equal(new XscnKeyRef(Blood), user.Value);
                Assert.Null(user.Reference);
            }
        );
    }

    [Fact]
    public void TheLastXPropOfATargetWins()
    {
        XscnResource theme = Clean(
            Theme(
                """
                <x:ThemeType Name="T" Constants.a="{S.b}" />
                <x:Prop Name="S/constants/b" Value="1" />
                <x:Prop Name="S/constants/b" Value="2" />
                """
            )
        );

        AssertNamed(theme, "T/constants/a", Int(2), "S.b");
    }

    [Theory]
    [InlineData("""<x:ThemeType Name="T" Colors.a="#111111" /><x:Prop Name="T/colors/a" Value="{Palette.gone}" />""")]
    [InlineData("""<x:Prop Name="T/colors/a" Value="#111111" /><x:ThemeType Name="T" Colors.a="{Palette.gone}" />""")]
    [InlineData(
        """
            <x:ThemeType Name="T" Styles.a="{x:Null}" />
            <x:Prop Name="T/colors/a" Value="#111111" />
            <x:Prop Name="T/styles/a" Value="{Palette.gone}" />
            """
    )]
    public void ARefusedRepeatGetsNoSecondReport(string body)
    {
        XscnParseResult result = Parse(Theme(body), XscnDocumentKind.Resource);

        Assert.Equal(["GX0125"], Codes(result));
    }

    [Fact]
    public void ARefusedItemElementGetsNoSecondReportForTheNamesInIt()
    {
        XscnParseResult result = Parse(
            Theme(
                """
                <x:ThemeType Name="T" Styles.a="{x:Null}">
                  <x:ThemeType.Styles.a><StyleBoxFlat BgColor="{Palette.gone}" /></x:ThemeType.Styles.a>
                </x:ThemeType>
                """
            ),
            XscnDocumentKind.Resource
        );

        Assert.Equal(["GX0125"], Codes(result));
    }

    [Theory]
    [InlineData("""<x:ThemeType Colors.a="{Palette.blood}" />""", XscnCodes.MissingAttribute)]
    [InlineData("""<x:ThemeType Name="" Colors.a="{Palette.blood}" />""", XscnCodes.MissingAttribute)]
    [InlineData("""<x:ThemeType Name="a/b" Colors.a="{Palette.blood}" />""", XscnCodes.InvalidValue)]
    [InlineData("""<x:ThemeType Name="T" Constants.a="1" /><x:ThemeType Name="T" Colors.a="{Palette.blood}" />""", XscnCodes.RepeatedThemeItem)]
    [InlineData(
        """
            <x:ThemeType>
              <x:ThemeType.Styles.normal><StyleBoxFlat BgColor="{Palette.blood}" /></x:ThemeType.Styles.normal>
            </x:ThemeType>
            """,
        XscnCodes.MissingAttribute
    )]
    public void ARefusedThemeTypeGetsNoSecondReportForTheNamesInIt(string body, string code) => AssertOnly(code, body);

    [Fact]
    public void ARefusedPropertyElementThatNamesNoPropertyGetsNoSecondReportForTheNamesInIt() =>
        AssertOnly(XscnCodes.InvalidPropertyElement, """<Theme.Styles.><StyleBoxFlat BgColor="{Palette.blood}" /></Theme.Styles.>""");

    [Fact]
    public void ARefusedExtraResourceGetsNoSecondReportForTheNamesInIt() =>
        AssertOnly(
            XscnCodes.InvalidPropertyElement,
            """
            <x:ThemeType Name="T">
              <x:ThemeType.Styles.normal><StyleBoxFlat /><StyleBoxFlat BgColor="{Palette.blood}" /></x:ThemeType.Styles.normal>
            </x:ThemeType>
            """
        );

    [Fact]
    public void ARefusedItemNameGetsNoSecondReportForTheNamesInItsResource() =>
        AssertOnly(
            XscnCodes.InvalidPropertyElement,
            """
            <x:ThemeType Name="T">
              <x:ThemeType.Colors.a><StyleBoxFlat BgColor="{Palette.blood}" /></x:ThemeType.Colors.a>
            </x:ThemeType>
            """
        );

    [Theory]
    [InlineData("""<x:Resources><StyleBoxFlat x:Key="" BgColor="{Palette.blood}" /></x:Resources>""", XscnCodes.MissingAttribute)]
    [InlineData(
        """<x:Resources><StyleBoxFlat x:Key="Box" /><StyleBoxFlat x:Key="Box" BgColor="{Palette.blood}" /></x:Resources>""",
        XscnCodes.RepeatedKey
    )]
    public void ARefusedTableEntryGetsNoSecondReportForTheNamesInIt(string body, string code) => AssertOnly(code, body);

    [Theory]
    [InlineData("""x:Index="{Palette.blood}" """)]
    [InlineData("""Modulate="{Palette.blood}" """)]
    public void ANameKeptOutsideAThemeIsStillReported(string attribute)
    {
        XscnParseResult result = Parse($"""<Control {X} x:Godot="4.7" Name="R"><Control Name="C" {attribute}/></Control>""", XscnDocumentKind.Scene);

        Assert.Equal([XscnCodes.InvalidValue], Codes(result));
    }

    [Fact]
    public void ANamedPropertyKeepsItsComments()
    {
        XscnResource theme = Clean(Theme("""<!-- why --><x:Prop Name="T/colors/a" Value="{Palette.blood}" />""" + BloodType));

        Assert.Equal([" why "], theme.Property("T/colors/a").LeadingComments);
        AssertNamed(theme, "T/colors/a", Color(Red), Blood);
    }

    [Theory]
    [InlineData("""<x:ThemeType Name="Palette" Colors.blood="#880000" />""")]
    [InlineData("""<x:Prop Name="Palette/colors/blood" Value="Color(0.5, 0, 0, 1)" />""")]
    [InlineData("""<x:Prop Name="Palette/colors/blood" Value="0.5, 0, 0, 1" />""")]
    [InlineData("""<x:ThemeType Name="Palette" Colors.blood="0.5, 0, 0, 1" />""")]
    [InlineData("""<x:Prop Name="Palette/colors/blood" Value="#880000" />""")]
    public void ANameGivesTheValueAsWrittenOut(string target)
    {
        XscnParseResult result = Parse(Theme("""<x:ThemeType Name="T" Colors.a="{Palette.blood}" />""" + target), XscnDocumentKind.Resource);

        var theme = (XscnResource)result.Document.Root;
        XscnValue written = theme.Property("Palette/colors/blood").Value;
        if (written is XscnScalar)
        {
            Assert.Empty(result.Diagnostics);
            AssertNamed(theme, "T/colors/a", written, Blood);
        }
        else
        {
            AssertUnnamedInvalid(theme.Property("T/colors/a"));
        }
    }

    [Fact]
    public void ADocumentWithoutNamesHasNoReferences()
    {
        XscnResource theme = Clean(Theme(BloodType + """<x:ThemeType Name="T" Colors.a="#000088" />"""));

        Assert.All(theme.Properties, property => Assert.Null(property.Reference));
        Assert.Equal(Color(Blue), theme.Property("T/colors/a").Value);
    }

    [Fact]
    public void ANamedThemeConvertsAsOneWrittenOut()
    {
        const string Body = """
            <x:ThemeType Name="Sizes" Constants.w="3" />
            <x:ThemeType Name="Palette" Colors.blood="#880000" />
            <x:ThemeType Name="T" Colors.a="COLOR" Constants.b="WIDTH">
              <x:ThemeType.Styles.normal><StyleBoxFlat BgColor="COLOR" BorderWidthTop="WIDTH" /></x:ThemeType.Styles.normal>
            </x:ThemeType>
            """;
        string named = Body.Replace("COLOR", "{Palette.blood}", StringComparison.Ordinal).Replace("WIDTH", "{Sizes.w}", StringComparison.Ordinal);
        string written = Body.Replace("COLOR", Red, StringComparison.Ordinal).Replace("WIDTH", "3", StringComparison.Ordinal);

        Assert.Equal(Converted(Theme(written)), Converted(Theme(named)));
    }

    [Fact]
    public void TheNamedFixtureConvertsToValuesWrittenOut()
    {
        string tres = Converted(File.ReadAllText(RepoFiles.PathOf("tests", "fixtures", "xscn", "canonical", "theme-names.xres")));

        Assert.DoesNotContain("{Palette", tres, StringComparison.Ordinal);
        Assert.DoesNotContain("{Sizes", tres, StringComparison.Ordinal);
        Assert.Contains("Label/colors/font_color = Color(0.533333", tres, StringComparison.Ordinal);
        Assert.Contains("default_font_size = 24", tres, StringComparison.Ordinal);
    }

    // A theme that has the named item gives the one error and no other.
    private static void AssertOnly(string code, string body) =>
        Assert.Equal([code], Codes(Parse(Theme(body + BloodType), XscnDocumentKind.Resource)));

    private static string Converted(string text)
    {
        XscnParseResult parsed = Parse(text, XscnDocumentKind.Resource);
        Assert.Empty(parsed.Diagnostics);
        ConversionResult<TscnDocument> result = XscnToTscn.Convert(parsed.Document, Metadata, new ConversionOptions { Seed = 7 });
        Assert.Empty(result.Issues);
        return TscnWriter.Write(result.Document);
    }

    private static string Theme(string content) => $"<Theme {X} x:Godot=\"4.7\">\n{content}\n</Theme>\n";

    private static XscnParseResult Parse(string text, XscnDocumentKind kind) => XscnParser.Parse(text, kind, Metadata);

    private static XscnResource Clean(string text)
    {
        XscnParseResult result = Parse(text, XscnDocumentKind.Resource);
        Assert.Empty(result.Diagnostics);
        return (XscnResource)result.Document.Root;
    }

    private static string[] Codes(XscnParseResult result) => [.. result.Diagnostics.Select(diagnostic => diagnostic.Code)];

    // The span of the first place the text holds a value, which is where a diagnostic on it lies.
    private static TextSpan SpanOf(string text, string value) => new(text.IndexOf(value, StringComparison.Ordinal), value.Length);

    private static XscnValue Color(string hex) => XscnValueText.Read(hex, new XscnValueType("Color", null));

    private static XscnValue Int(int value) => XscnValueText.Read($"{value}", new XscnValueType("int", null));

    private static XscnResource Inline(XscnProperty property) => Assert.IsType<XscnInline>(property.Value).Resource;

    private static void AssertNamed(XscnResource resource, string godotName, XscnValue value, string reference)
    {
        XscnProperty property = resource.Property(godotName);
        Assert.Equal(value, property.Value);
        Assert.Equal(reference, property.Reference);
    }

    private static void AssertUnnamedInvalid(XscnProperty property)
    {
        Assert.IsType<XscnInvalid>(property.Value);
        Assert.Null(property.Reference);
    }

    private static void AssertOneError(XscnParseResult result, string code, TextSpan span, string target)
    {
        XscnDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(span, diagnostic.Span);
        Assert.Contains(target, diagnostic.Message, StringComparison.Ordinal);
    }
}

file static class XscnThemeNameProperties
{
    public static XscnProperty Property(this XscnResource resource, string godotName) =>
        resource.Properties.Single(property => property.GodotName == godotName);

    public static XscnProperty Property(this XscnNode node, string godotName) => node.Properties.Single(property => property.GodotName == godotName);
}
