using GodotXaml.Core.Conversion;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Conversion;

// A forward conversion keeps the names of theme items ({Palette.blood}) of the document it replaces: a property keeps its
// name while it holds its old value or the named item's new one. Every saved text is parsed again here, so that a kept name
// that would stop the file from loading fails its test.
public sealed class PreviousNamesTests
{
    private const string X = "xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\"";
    private const string PaletteRed = "Palette/colors/blood = Color(1, 0, 0, 1)\n";
    private const string PaletteGreen = "Palette/colors/blood = Color(0, 1, 0, 1)\n";
    private const string FontRed = "Button/colors/font_color = Color(1, 0, 0, 1)";

    // A name on each place that may hold one: the Theme's own property, an entry, a type's item, an in-place StyleBox and a
    // commented x:Prop.
    private const string Look = $$"""
        <Theme
            {{X}}
            x:Godot="4.7"
            DefaultFontSize="{Sizes.big}">
          <x:Resources>
            <StyleBoxFlat x:Key="Shared" BgColor="{Palette.blood}" />
          </x:Resources>
          <x:ThemeType
              Name="Button"
              Colors.font_color="{Palette.blood}"
              Styles.hover="{Shared}"
              Styles.pressed="{Shared}">
            <x:ThemeType.Styles.normal>
              <StyleBoxFlat BgColor="{Palette.blood}" BorderWidthTop="{Sizes.line}" />
            </x:ThemeType.Styles.normal>
          </x:ThemeType>
          <!-- about Label -->
          <x:Prop Name="Label/colors/font_color" Value="{Palette.blood}" />
          <x:ThemeType Name="Palette" Colors.blood="#ff0000" />
          <x:ThemeType Name="Sizes" Constants.big="24" Constants.line="2" />
        </Theme>

        """;

    private const string GreenLookPalette = "Colors.blood=\"#00ff00\"";
    private const string RedLookPalette = "Colors.blood=\"#ff0000\"";

    private static readonly GodotMetadata Metadata = GodotMetadata.LoadBundled("4.7");

    private static readonly ConversionOptions Options = new();

    [Fact]
    public void EveryNameIsKeptWhenNothingChanged() => Assert.Equal(Look, Saved(Look));

    [Fact]
    public void UntouchedUsersFollowAChangedPaletteColor() =>
        Assert.Equal(Replaced(Look, (RedLookPalette, GreenLookPalette)), Saved(Look, (PaletteRed, PaletteGreen)));

    [Fact]
    public void AUserSetToAnotherColorAloneLosesItsName() =>
        Assert.Equal(
            Replaced(Look, ("Colors.font_color=\"{Palette.blood}\"", "Colors.font_color=\"#0000ff\"")),
            Saved(Look, (FontRed, "Button/colors/font_color = Color(0, 0, 1, 1)"))
        );

    [Fact]
    public void AUserSetToThePalettesNewColorKeepsItsName() =>
        Assert.Equal(
            Replaced(Look, (RedLookPalette, GreenLookPalette)),
            Saved(Look, (PaletteRed, PaletteGreen), (FontRed, "Button/colors/font_color = Color(0, 1, 0, 1)"))
        );

    [Fact]
    public void AUserSetToAColorThePaletteDoesNotHaveLosesItsName() =>
        Assert.Equal(
            Replaced(Look, (RedLookPalette, GreenLookPalette), ("Colors.font_color=\"{Palette.blood}\"", "Colors.font_color=\"#0000ff\"")),
            Saved(Look, (PaletteRed, PaletteGreen), (FontRed, "Button/colors/font_color = Color(0, 0, 1, 1)"))
        );

    // Gone, renamed, or an item of another type now: a name of it would stop the file from loading.
    [Theory]
    [InlineData("", "")]
    [InlineData("Palette/colors/gore = Color(1, 0, 0, 1)\n", "  <x:ThemeType Name=\"Palette\" Colors.gore=\"#ff0000\" />\n")]
    [InlineData("Palette/colors/blood = 3\n", "  <x:Prop Name=\"Palette/colors/blood\" Value=\"3\" />\n")]
    public void ANameOfAnItemThatIsNoSuchColorAnyMoreIsWrittenAsItsValue(string saved, string written) =>
        Assert.Equal(
            Replaced(
                Look,
                ("  <x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />\n", written),
                ("Value=\"{Palette.blood}\"", "Value=\"#ff0000\""),
                ("{Palette.blood}", "#ff0000")
            ),
            Saved(Look, (PaletteRed, saved))
        );

    // User names Mid.b, which names Palette.blood. A link is judged by what Godot saved for the item it names.
    [Theory]
    [InlineData("1, 0, 0", "1, 0, 0", "1, 0, 0", "{Mid.b}", "{Palette.blood}", "#ff0000")]
    [InlineData("1, 0, 0", "1, 0, 0", "0, 0, 1", "{Mid.b}", "{Palette.blood}", "#0000ff")]
    [InlineData("1, 0, 0", "0, 1, 0", "1, 0, 0", "{Mid.b}", "#00ff00", "#ff0000")]
    [InlineData("0, 1, 0", "0, 1, 0", "1, 0, 0", "{Mid.b}", "#00ff00", "#ff0000")]
    public void EachLinkOfAChainIsJudgedByTheItemItNames(string user, string middle, string end, string userText, string middleText, string endText)
    {
        string previous = Theme(
            "<x:ThemeType Name=\"Mid\" Colors.b=\"{Palette.blood}\" />",
            "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />",
            "<x:ThemeType Name=\"User\" Colors.a=\"{Mid.b}\" />"
        );

        string text = Save(
            previous,
            Tres("", $"Mid/colors/b = Color({middle}, 1)", $"Palette/colors/blood = Color({end}, 1)", $"User/colors/a = Color({user}, 1)")
        );

        Assert.Equal(
            Theme(
                $"<x:ThemeType Name=\"Mid\" Colors.b=\"{middleText}\" />",
                $"<x:ThemeType Name=\"Palette\" Colors.blood=\"{endText}\" />",
                $"<x:ThemeType Name=\"User\" Colors.a=\"{userText}\" />"
            ),
            text
        );
    }

    [Fact]
    public void OfTwoEqualColorsTheNameTheFileHadIsKept()
    {
        string previous = Theme(
            "<x:ThemeType Name=\"A\" Colors.a=\"{Palette.gore}\" Colors.b=\"{Palette.blood}\" />",
            "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" Colors.gore=\"#ff0000\" />"
        );

        Assert.Equal(previous, Saved(previous));
    }

    [Fact]
    public void AnItemThatHadNoNameGetsNone()
    {
        string previous = Theme("<x:ThemeType Name=\"A\" Colors.a=\"#ff0000\" />", "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />");

        Assert.Equal(previous, Saved(previous));
    }

    // An x:Prop with no comment joins its type's element.
    [Fact]
    public void AnItemThatMovesIntoItsTypesElementKeepsItsName()
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />";
        string previous = Theme("<x:Prop Name=\"A/colors/a\" Value=\"{Palette.blood}\" />", Palette);

        Assert.Equal(Theme("<x:ThemeType Name=\"A\" Colors.a=\"{Palette.blood}\" />", Palette), Saved(previous));
    }

    // An item set twice has no place in its type's element.
    [Fact]
    public void AnItemThatLeavesItsTypesElementKeepsItsName()
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />";
        string previous = Theme("<x:ThemeType Name=\"A\" Colors.a=\"{Palette.blood}\" />", Palette);

        string text = Save(previous, Tres("", "A/colors/a = Color(1, 0, 0, 1)", "A/colors/a = Color(0, 0, 1, 1)", PaletteRed));

        Assert.Equal(
            Theme("<x:Prop Name=\"A/colors/a\" Value=\"{Palette.blood}\" />", "<x:Prop Name=\"A/colors/a\" Value=\"#0000ff\" />", Palette),
            text
        );
    }

    // #999999 is a StyleBoxFlat's own bg_color, which Godot leaves out of what it saves.
    [Theory]
    [InlineData("#999999", "Color(0.6, 0.6, 0.6, 1)", " BgColor=\"{Palette.grey}\"")]
    [InlineData("#999999", "Color(0, 1, 0, 1)", " BgColor=\"{Palette.grey}\"")]
    [InlineData("#ff0000", "Color(0.6, 0.6, 0.6, 1)", " BgColor=\"{Palette.grey}\"")]
    [InlineData("#ff0000", "Color(1, 0, 0, 1)", "")]
    public void AStyleBoxColorGodotLeavesOutKeepsANameItsDefaultFits(string before, string after, string written)
    {
        string previous = BoxTheme(before, " BgColor=\"{Palette.grey}\"");

        string text = Save(
            previous,
            Tres(
                "[sub_resource type=\"StyleBoxFlat\" id=\"1\"]\ncorner_radius_top_left = 4\n",
                "Button/styles/normal = SubResource(\"1\")",
                $"Palette/colors/grey = {after}"
            )
        );

        string hex = after switch
        {
            "Color(0.6, 0.6, 0.6, 1)" => "#999999",
            "Color(0, 1, 0, 1)" => "#00ff00",
            _ => "#ff0000",
        };
        Assert.Equal(BoxTheme(hex, written), text);
    }

    [Theory]
    [InlineData(-1, "\n    {X}\n    x:Godot=\"4.7\"\n    DefaultFontSize=\"{Sizes.big}\"")]
    [InlineData(24, " {X} x:Godot=\"4.7\"")]
    public void ADefaultFontSizeGodotLeavesOutKeepsANameItsDefaultFits(int size, string attributes)
    {
        string sizes = $"<x:ThemeType Name=\"Sizes\" Constants.big=\"{size}\" />";
        string previous = $"<Theme {X} x:Godot=\"4.7\" DefaultFontSize=\"{{Sizes.big}}\">\n  {sizes}\n</Theme>\n";

        Assert.Equal(
            $"<Theme{attributes.Replace("{X}", X, StringComparison.Ordinal)}>\n  {sizes}\n</Theme>\n",
            Save(previous, Tres("", $"Sizes/constants/big = {size}"))
        );
    }

    [Fact]
    public void AStyleBoxASecondItemUsesNowKeepsItsNames()
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />";
        string previous = Theme(InPlaceBox("Label", "BgColor=\"{Palette.blood}\""), Palette);

        string text = Save(
            previous,
            Tres(RedBox, "Button/styles/normal = SubResource(\"1\")", "Label/styles/normal = SubResource(\"1\")", PaletteRed)
        );

        Assert.Equal(
            Theme(
                "<x:Resources>\n    <StyleBoxFlat x:Key=\"StyleBoxFlat1\" BgColor=\"{Palette.blood}\" />\n  </x:Resources>",
                "<x:ThemeType Name=\"Button\" Styles.normal=\"{StyleBoxFlat1}\" />",
                "<x:ThemeType Name=\"Label\" Styles.normal=\"{StyleBoxFlat1}\" />",
                Palette
            ),
            text
        );
    }

    // Each of the two items had a StyleBox of its own: the first in the new Theme's order gives its names.
    [Fact]
    public void OfTwoStyleBoxesThatBecameOneTheFirstItemsGivesTheNames()
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" Colors.gore=\"#ff0000\" />";
        string previous = Theme(InPlaceBox("Button", "BgColor=\"{Palette.gore}\""), InPlaceBox("Label", "BgColor=\"{Palette.blood}\""), Palette);

        string text = Save(
            previous,
            Tres(
                RedBox,
                "Button/styles/normal = SubResource(\"1\")",
                "Label/styles/normal = SubResource(\"1\")",
                PaletteRed,
                "Palette/colors/gore = Color(1, 0, 0, 1)"
            )
        );

        Assert.Contains("<StyleBoxFlat x:Key=\"StyleBoxFlat1\" BgColor=\"{Palette.gore}\" />", text, StringComparison.Ordinal);
    }

    // The table of a scene is outside its Theme, so a name there would stop the file from loading.
    [Fact]
    public void AStyleBoxOfAScenesThemeThatGoesIntoTheTableIsWrittenWithItsValues()
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />";
        string previous = InPlaceTheme("", InPlaceBox("Button", "BgColor=\"{Palette.blood}\""), Palette);

        string text = Save(
            previous,
            $"""
            [gd_scene format=3]

            {RedBox}
            [sub_resource type="Theme" id="2"]
            Button/styles/normal = SubResource("1")
            Label/styles/normal = SubResource("1")
            {PaletteRed}
            [node name="Root" type="Control"]
            theme = SubResource("2")
            """,
            XscnDocumentKind.Scene
        );

        Assert.Equal(
            InPlaceTheme(
                "  <x:Resources>\n    <StyleBoxFlat x:Key=\"StyleBoxFlat1\" BgColor=\"#ff0000\" />\n  </x:Resources>\n",
                "<x:ThemeType Name=\"Button\" Styles.normal=\"{StyleBoxFlat1}\" />",
                "<x:ThemeType Name=\"Label\" Styles.normal=\"{StyleBoxFlat1}\" />",
                Palette
            ),
            text
        );
    }

    [Fact]
    public void AnEntryThatGoesInPlaceKeepsItsNames()
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />";
        string previous = Theme(
            "<x:Resources>\n    <StyleBoxFlat x:Key=\"Box\" BgColor=\"{Palette.blood}\" />\n  </x:Resources>",
            "<x:ThemeType Name=\"Button\" Styles.hover=\"{Box}\" Styles.normal=\"{Box}\" />",
            Palette
        );

        string text = Save(previous, Tres(RedBox, "Button/styles/normal = SubResource(\"1\")", PaletteRed));

        Assert.Equal(Theme(InPlaceBox("Button", "BgColor=\"{Palette.blood}\""), Palette), text);
    }

    [Fact]
    public void TheThemesOfASceneKeepTheirNames()
    {
        string scene = InPlaceTheme(
            """
              <x:Resources>
                <Theme x:Key="Table">
                  <x:ThemeType Name="A" Colors.a="{Ink.blue}">
                    <x:ThemeType.Styles.normal>
                      <StyleBoxFlat BgColor="{Ink.blue}" />
                    </x:ThemeType.Styles.normal>
                  </x:ThemeType>
                  <x:ThemeType Name="Ink" Colors.blue="#0000ff" />
                </Theme>
              </x:Resources>

            """,
            "<x:ThemeType Name=\"A\" Colors.a=\"{Palette.blood}\" />",
            InPlaceBox("Button", "BgColor=\"{Palette.blood}\""),
            "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />"
        );
        string previous = Replaced(
            scene,
            ("</Control>\n", "  <Label Name=\"L\" Theme=\"{Table}\" />\n  <Label Name=\"M\" Theme=\"{Table}\" />\n</Control>\n")
        );

        Assert.Equal(previous, SavedScene(previous));
        Assert.Equal(
            Replaced(previous, ("#ff0000", "#00ff00"), ("#0000ff", "#ffff00")),
            SavedScene(previous, (PaletteRed, PaletteGreen), ("Ink/colors/blue = Color(0, 0, 1, 1)", "Ink/colors/blue = Color(1, 1, 0, 1)"))
        );
    }

    // The entry equals no saved resource, so its id alone pairs it.
    [Fact]
    public void AStyleBoxPairedByItsIdKeepsTheNamesTheTestAllows()
    {
        string previous = Theme(
            "<x:Resources>\n    <StyleBoxFlat x:Key=\"Box\" BgColor=\"{Palette.blood}\" BorderWidthTop=\"{Sizes.line}\" />\n  </x:Resources>",
            "<x:ThemeType Name=\"Button\" Styles.hover=\"{Box}\" Styles.normal=\"{Box}\" />",
            "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />",
            "<x:ThemeType Name=\"Sizes\" Constants.line=\"2\" />"
        );

        Assert.Equal(
            Replaced(previous, ("BorderWidthTop=\"{Sizes.line}\"", "BorderWidthTop=\"5\"")),
            Saved(previous, ("border_width_top = 2", "border_width_top = 5"))
        );
    }

    [Theory]
    [InlineData("Button/colors/font_color", "Button/colors/font_hover_color", "Name=\"Button\" Colors.font_hover_color")]
    [InlineData("Button/colors/font_color", "Knob/colors/font_color", "Name=\"Knob\" Colors.font_color")]
    public void ARenamedItemOrTypeIsWrittenWithItsValue(string name, string renamed, string written)
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />";
        string previous = Theme("<x:ThemeType Name=\"Button\" Colors.font_color=\"{Palette.blood}\" />", Palette);

        Assert.Equal(Theme($"<x:ThemeType {written}=\"#ff0000\" />", Palette), Saved(previous, (name, renamed)));
    }

    [Fact]
    public void WithoutAPreviousDocumentOfItsKindNothingIsNamed()
    {
        const string Palette = "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />";
        TscnDocument saved = TscnReader.Read(Tres("", "A/colors/a = Color(1, 0, 0, 1)", PaletteRed));
        XscnDocument scene = Parsed(InPlaceTheme("", "<x:ThemeType Name=\"A\" Colors.a=\"{Palette.blood}\" />", Palette), XscnDocumentKind.Scene);

        string plain = Theme("<x:ThemeType Name=\"A\" Colors.a=\"#ff0000\" />", Palette);
        Assert.Equal(plain, Written(TscnToXscn.Convert(saved, Metadata, Options)));
        Assert.Equal(plain, Written(Converted(scene, saved)));
    }

    [Fact]
    public void TheIdsNameTheResourcesOfTheReturnedDocument()
    {
        XscnDocument previous = Parsed(Look, XscnDocumentKind.Resource);
        XscnDocument plain = Parsed(
            Replaced(
                Look,
                ("Value=\"{Palette.blood}\"", "Value=\"#ff0000\""),
                ("{Palette.blood}", "#ff0000"),
                ("{Sizes.big}", "24"),
                ("{Sizes.line}", "2")
            ),
            XscnDocumentKind.Resource
        );
        TscnDocument saved = XscnToTscn.Convert(previous, Metadata, Options).Document;

        ConversionResult<XscnDocument> named = Converted(previous, saved);

        Assert.Equal("Palette.blood", Property(Assert.Single(named.Document.Resources), "bg_color").Reference);
        Assert.Equal("Palette.blood", Property(InPlace(named), "bg_color").Reference);
        (string? Entry, string? InPlace) ids = IdsOf(named);
        Assert.NotNull(ids.Entry);
        Assert.NotNull(ids.InPlace);
        Assert.Equal(IdsOf(Converted(plain, saved)), ids);

        static XscnResource InPlace(ConversionResult<XscnDocument> result) =>
            Assert.IsType<XscnInline>(Property((XscnResource)result.Document.Root, "Button/styles/normal").Value).Resource;

        static (string? Entry, string? InPlace) IdsOf(ConversionResult<XscnDocument> result) =>
            (result.Ids!.SubIdOf(Assert.Single(result.Document.Resources)), result.Ids.SubIdOf(InPlace(result)));
    }

    [Fact]
    public void OfAnItemSetTwiceTheNthKeepsItsOwnName()
    {
        string previous = Theme(
            "<x:Prop Name=\"A/colors/a\" Value=\"#ff0000\" />",
            "<x:Prop Name=\"A/colors/a\" Value=\"{Palette.blood}\" />",
            "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />"
        );

        string text = Save(previous, Tres("", "A/colors/a = Color(1, 0, 0, 1)", "A/colors/a = Color(1, 0, 0, 1)", PaletteRed));

        Assert.Equal(previous, text);
    }

    // The first A/colors/a named B's item, which names A's last one. With one of the two left, both names would lead back to
    // themselves, which no file may hold.
    [Fact]
    public void NamesThatWouldLeadBackToThemselvesAreNotAllKept()
    {
        string previous = Theme(
            "<x:Prop Name=\"A/colors/a\" Value=\"{B.b}\" />",
            "<x:Prop Name=\"A/colors/a\" Value=\"#ff0000\" />",
            "<x:ThemeType Name=\"B\" Colors.b=\"{A.a}\" />"
        );

        string text = Save(previous, Tres("", "A/colors/a = Color(1, 0, 0, 1)", "B/colors/b = Color(1, 0, 0, 1)"));

        Assert.Equal(Theme("<x:ThemeType Name=\"A\" Colors.a=\"#ff0000\" />", "<x:ThemeType Name=\"B\" Colors.b=\"{A.a}\" />"), text);
    }

    [Fact]
    public void CommentsAndNamesAreBothKept()
    {
        string previous = Theme(
            "<!-- about Button -->",
            """
            <x:ThemeType Name="Button" Colors.font_color="{Palette.blood}">
                <!-- about normal -->
                <x:ThemeType.Styles.normal>
                  <!-- about the box -->
                  <StyleBoxFlat BgColor="{Palette.blood}">
                    <!-- about the corner -->
                    <x:Prop Name="corner_radius_top_left" Value="4" />
                  </StyleBoxFlat>
                </x:ThemeType.Styles.normal>
              </x:ThemeType>
            """,
            "<!-- about blood -->",
            "<x:Prop Name=\"Palette/colors/blood\" Value=\"#ff0000\" />"
        );

        Assert.Equal(Replaced(previous, ("Value=\"#ff0000\"", "Value=\"#00ff00\"")), Saved(previous, (PaletteRed, PaletteGreen)));
    }

    [Fact]
    public void TheUsersOfAChangedColorAreListedWithItsNewValue() =>
        Assert.Equal(
            [
                "Button/colors/font_color = Color(0, 1, 0, 1)",
                "Button/styles/normal > bg_color = Color(0, 1, 0, 1)",
                "Label/colors/font_color = Color(0, 1, 0, 1)",
                "{Shared} > bg_color = Color(0, 1, 0, 1)",
            ],
            Followers(Look, (PaletteRed, PaletteGreen))
        );

    [Fact]
    public void AUserThatHoldsTheNewColorOrAnotherOneIsNotListed() =>
        Assert.Equal(
            ["Button/styles/normal > bg_color = Color(0, 1, 0, 1)", "{Shared} > bg_color = Color(0, 1, 0, 1)"],
            Followers(
                Look,
                (PaletteRed, PaletteGreen),
                (FontRed, "Button/colors/font_color = Color(0, 1, 0, 1)"),
                ("Label/colors/font_color = Color(1, 0, 0, 1)", "Label/colors/font_color = Color(0, 0, 1, 1)")
            )
        );

    [Fact]
    public void ADefaultFontSizeThatFollowsIsListedOnTheTheme() =>
        Assert.Equal(["default_font_size = 30"], Followers(Look, ("Sizes/constants/big = 24", "Sizes/constants/big = 30")));

    [Fact]
    public void EachLinkOfAChainIsListedWithTheValueAtItsEnd()
    {
        string previous = Theme(
            "<x:ThemeType Name=\"Mid\" Colors.b=\"{Palette.blood}\" />",
            "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />",
            "<x:ThemeType Name=\"User\" Colors.a=\"{Mid.b}\" />"
        );

        Assert.Equal(["Mid/colors/b = Color(0, 1, 0, 1)", "User/colors/a = Color(0, 1, 0, 1)"], Followers(previous, (PaletteRed, PaletteGreen)));
    }

    [Fact]
    public void NothingIsListedWhenNothingFollows()
    {
        Assert.Empty(Followers(Look));
        Assert.Empty(Followers(Look, (FontRed, "Button/colors/font_color = Color(0, 0, 1, 1)")));
        Assert.Empty(TscnToXscn.Convert(TscnReader.Read(Tres("", FontRed, PaletteGreen)), Metadata, Options).Followers);
    }

    // #999999 is a StyleBoxFlat's own bg_color, which Godot leaves out of what it saves.
    [Theory]
    [InlineData("#999999", "Color(0, 1, 0, 1)", "Button/styles/normal > bg_color = Color(0, 1, 0, 1)")]
    [InlineData("#999999", "Color(0.6, 0.6, 0.6, 1)", null)]
    [InlineData("#ff0000", "Color(0.6, 0.6, 0.6, 1)", null)]
    [InlineData("#ff0000", "Color(1, 0, 0, 1)", null)]
    public void AStyleBoxColorGodotLeavesOutIsListedWhenItsNameGivesAnother(string before, string after, string? listed)
    {
        TscnDocument saved = TscnReader.Read(
            Tres(
                "[sub_resource type=\"StyleBoxFlat\" id=\"1\"]\ncorner_radius_top_left = 4\n",
                "Button/styles/normal = SubResource(\"1\")",
                $"Palette/colors/grey = {after}"
            )
        );

        XscnDocument previous = Parsed(BoxTheme(before, " BgColor=\"{Palette.grey}\""), XscnDocumentKind.Resource);

        Assert.Equal(listed is null ? [] : [listed], Followers(Converted(previous, saved)));
    }

    [Fact]
    public void ADefaultFontSizeGodotLeavesOutIsListedWhenItsNameGivesAnother()
    {
        string previous =
            $"<Theme {X} x:Godot=\"4.7\" DefaultFontSize=\"{{Sizes.big}}\">\n  <x:ThemeType Name=\"Sizes\" Constants.big=\"-1\" />\n</Theme>\n";

        ConversionResult<XscnDocument> saved = Converted(
            Parsed(previous, XscnDocumentKind.Resource),
            TscnReader.Read(Tres("", "Sizes/constants/big = 30"))
        );

        Assert.Equal(["default_font_size = 30"], Followers(saved));
    }

    [Fact]
    public void TheFollowersOfAScenesThemeAreListedOnThatTheme()
    {
        string previous = InPlaceTheme(
            "",
            "<x:ThemeType Name=\"A\" Colors.a=\"{Palette.blood}\" />",
            InPlaceBox("Button", "BgColor=\"{Palette.blood}\""),
            "<x:ThemeType Name=\"Palette\" Colors.blood=\"#ff0000\" />"
        );
        XscnDocument scene = Parsed(previous, XscnDocumentKind.Scene);

        ConversionResult<XscnDocument> saved = Converted(
            scene,
            TscnReader.Read(Loaded(previous, XscnDocumentKind.Scene, [(PaletteRed, PaletteGreen)]))
        );

        Assert.Equal(["theme > A/colors/a = Color(0, 1, 0, 1)", "theme > Button/styles/normal > bg_color = Color(0, 1, 0, 1)"], Followers(saved));
    }

    private const string RedBox = "[sub_resource type=\"StyleBoxFlat\" id=\"1\"]\nbg_color = Color(1, 0, 0, 1)\n";

    private static XscnProperty Property(XscnResource resource, string godotName) =>
        resource.Properties.Single(property => property.GodotName == godotName);

    private static string Theme(params string[] elements) =>
        $"<Theme {X} x:Godot=\"4.7\">\n{string.Concat(elements.Select(element => $"  {element}\n"))}</Theme>\n";

    // A scene whose root holds a Theme in place, below the elements given.
    private static string InPlaceTheme(string before, params string[] elements) =>
        $"<Control {X} x:Godot=\"4.7\" Name=\"Root\">\n{before}  <Control.Theme>\n    <Theme>\n"
        + string.Concat(elements.Select(element => $"      {element.Replace("\n", "\n    ", StringComparison.Ordinal)}\n"))
        + "    </Theme>\n  </Control.Theme>\n</Control>\n";

    private static string InPlaceBox(string type, string attributes) =>
        $"<x:ThemeType Name=\"{type}\">\n    <x:ThemeType.Styles.normal>\n      <StyleBoxFlat {attributes} />\n"
        + "    </x:ThemeType.Styles.normal>\n  </x:ThemeType>";

    private static string BoxTheme(string grey, string background) =>
        Theme(
            $"<x:ThemeType Name=\"Button\">\n    <x:ThemeType.Styles.normal>\n      <StyleBoxFlat{background} CornerRadiusTopLeft=\"4\" />\n"
                + "    </x:ThemeType.Styles.normal>\n  </x:ThemeType>",
            $"<x:ThemeType Name=\"Palette\" Colors.grey=\"{grey}\" />"
        );

    private static string Tres(string sections, params string[] properties) =>
        $"[gd_resource type=\"Theme\" format=3]\n\n{sections}\n[resource]\n{string.Concat(properties.Select(property => property.TrimEnd() + "\n"))}";

    private static string Replaced(string text, params (string Old, string New)[] changes)
    {
        foreach ((string old, string changed) in changes)
        {
            Assert.Contains(old, text, StringComparison.Ordinal);
            text = text.Replace(old, changed, StringComparison.Ordinal);
        }

        return text;
    }

    // The text of a save over the previous document, of what Godot loaded from it with the changes made to its text.
    private static string Saved(string previous, params (string Old, string New)[] changes) =>
        Save(previous, Loaded(previous, XscnDocumentKind.Resource, changes));

    private static string SavedScene(string previous, params (string Old, string New)[] changes) =>
        Save(previous, Loaded(previous, XscnDocumentKind.Scene, changes), XscnDocumentKind.Scene);

    private static string Loaded(string previous, XscnDocumentKind kind, (string Old, string New)[] changes) =>
        Replaced(TscnWriter.Write(XscnToTscn.Convert(Parsed(previous, kind), Metadata, Options).Document), changes);

    private static string Save(string previous, string saved, XscnDocumentKind kind = XscnDocumentKind.Resource)
    {
        ConversionResult<XscnDocument> forward = Converted(Parsed(previous, kind), TscnReader.Read(saved));
        Assert.Empty(forward.Issues);
        return Written(forward);
    }

    private static ConversionResult<XscnDocument> Converted(XscnDocument previous, TscnDocument saved) =>
        TscnToXscn.Convert(saved, Metadata, Options with { Previous = new PreviousDocument(previous, Metadata) });

    private static string[] Followers(string previous, params (string Old, string New)[] changes) =>
        Followers(Converted(Parsed(previous, XscnDocumentKind.Resource), TscnReader.Read(Loaded(previous, XscnDocumentKind.Resource, changes))));

    // Each follower as the place of its resource in the returned document, its Godot name and its value, sorted. The ids name
    // every such resource but the root.
    private static string[] Followers(ConversionResult<XscnDocument> forward)
    {
        Dictionary<XscnResource, string> places = new(ReferenceEqualityComparer.Instance);
        foreach (XscnResource entry in forward.Document.Resources)
        {
            Place(entry, $"{{{entry.Key}}} > ");
        }

        if (forward.Document.Root is XscnResource root)
        {
            Place(root, "");
        }
        else
        {
            PlaceHeld(((XscnNodeElement)forward.Document.Root).Properties, "");
        }

        Assert.All(
            forward.Followers,
            follower => Assert.Equal(ReferenceEquals(follower.Resource, forward.Document.Root), forward.Ids!.SubIdOf(follower.Resource) is null)
        );
        return
        [
            .. forward
                .Followers.Select(follower =>
                    $"{places[follower.Resource]}{follower.GodotName} = {GodotValueWriter.Write(follower.Value, ValueWriteOptions.Default)}"
                )
                .Order(StringComparer.Ordinal),
        ];

        void Place(XscnResource resource, string place)
        {
            places[resource] = place;
            PlaceHeld(resource.Properties, place);
        }

        void PlaceHeld(IEnumerable<XscnProperty> properties, string place)
        {
            foreach (XscnProperty property in properties)
            {
                if (property.Value is XscnInline { Resource: var held })
                {
                    Place(held, $"{place}{property.GodotName} > ");
                }
            }
        }
    }

    private static string Written(ConversionResult<XscnDocument> forward)
    {
        string text = XscnWriter.Write(forward.Document, Metadata);
        Parsed(text, forward.Document.Kind);
        return text;
    }

    private static XscnDocument Parsed(string text, XscnDocumentKind kind)
    {
        XscnParseResult parsed = XscnParser.Parse(text, kind, Metadata);
        Assert.DoesNotContain(parsed.Diagnostics, diagnostic => diagnostic.Severity == XscnSeverity.Error);
        return parsed.Document;
    }
}
