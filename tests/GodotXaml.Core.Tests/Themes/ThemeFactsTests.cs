using System.Collections.Immutable;
using System.Text;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Values;
using GodotXaml.Core.Themes;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Themes;

// The theme types a document declares and names, read alike from both file forms.
public sealed class ThemeFactsTests
{
    private const string X = "xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\"";

    private static readonly GodotMetadata Metadata = GodotMetadata.LoadBundled("4.7");

    private static ThemeFacts Xscn(string text, XscnDocumentKind kind = XscnDocumentKind.Scene)
    {
        XscnParseResult result = XscnParser.Parse(text, kind, Metadata);
        Assert.Empty(result.Diagnostics);
        return XscnThemeFacts.Of(result.Document, text, Metadata);
    }

    private static ThemeFacts Tscn(string text) => TscnThemeFacts.Of(text, Metadata);

    private static (string, string?)[] Types(ThemeFacts facts) => [.. facts.Types.Select(type => (type.Name, type.Base))];

    private static (string, string?)[] Uses(ThemeFacts facts) => [.. facts.Uses.Select(use => (use.Name, use.NodeClass))];

    private static string[] Unused(string body)
    {
        ThemeFacts facts = Xscn($"<Theme {X}>{body}</Theme>", XscnDocumentKind.Resource);
        ImmutableArray<ThemeFinding> found = ThemeCheck.Of([new ThemeSource("a", facts, false)], new HashSet<string>(), Metadata);
        return [.. found.Where(f => f.Kind == ThemeFindingKind.UnusedType).Select(f => f.Name).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void ATypeUsedOnlyByNamesIsNotUnused()
    {
        const string Body = """
            <x:Resources><StyleBoxFlat x:Key="Box" BgColor="{ByEntry.a}" /></x:Resources>
            <x:ThemeType Name="ByItem" Colors.a="#880000" />
            <x:ThemeType Name="ByBox" Colors.a="#880000" />
            <x:ThemeType Name="ByEntry" Colors.a="#880000" />
            <x:ThemeType Name="User" Colors.x="{ByItem.a}">
              <x:ThemeType.Styles.normal><StyleBoxFlat BgColor="{ByBox.a}" /></x:ThemeType.Styles.normal>
            </x:ThemeType>
            """;

        Assert.Equal(["User"], Unused(Body));
    }

    [Fact]
    public void ATypeItsOwnItemNamesIsUsedAndOneNothingNamesIsNot() =>
        Assert.Equal(
            ["Spare"],
            Unused("""<x:ThemeType Name="Own" Colors.a="#880000" Colors.b="{Own.a}" /><x:ThemeType Name="Spare" Colors.a="#880000" />""")
        );

    [Fact]
    public void AThemeFileReadsAlikeInBothForms()
    {
        ThemeFacts xres = Xscn(
            $"""
            <Theme {X}>
              <x:ThemeType Name="Big" Base="Label" Colors.font_color="1, 0, 0, 1" />
              <x:ThemeType Name="Plain" Constants.a="1" />
            </Theme>
            """,
            XscnDocumentKind.Resource
        );
        ThemeFacts tres = Tscn(
            """
            [gd_resource type="Theme" format=3]

            [resource]
            Big/base_type = &"Label"
            Big/colors/font_color = Color(1, 0, 0, 1)
            Plain/constants/a = 1
            """
        );

        (string, string?)[] expected = [("Big", "Label"), ("Plain", null)];
        Assert.Equal(expected, Types(xres));
        Assert.Equal(expected, Types(tres));
    }

    [Fact]
    public void ASceneReadsAlikeInBothForms()
    {
        ThemeFacts xscn = Xscn(
            $"""
            <Control {X} Name="R" Theme="res://ui.tres">
              <Label Name="L" ThemeTypeVariation="Big" />
              <Button Name="B" ThemeTypeVariation="Flat" Theme="res://ui.tres" />
              <Control Name="I">
                <Control.Theme>
                  <Theme>
                    <x:ThemeType Name="Inner" Base="Button" />
                  </Theme>
                </Control.Theme>
              </Control>
            </Control>
            """
        );
        ThemeFacts tscn = Tscn(
            """
            [gd_scene format=3]

            [ext_resource type="Theme" path="res://ui.tres" id="1"]

            [sub_resource type="Theme" id="2"]
            Inner/base_type = &"Button"

            [node name="R" type="Control"]
            theme = ExtResource("1")

            [node name="L" type="Label" parent="."]
            theme_type_variation = &"Big"

            [node name="B" type="Button" parent="."]
            theme_type_variation = &"Flat"
            theme = ExtResource("1")

            [node name="I" type="Control" parent="."]
            theme = SubResource("2")
            """
        );

        foreach (ThemeFacts facts in new[] { xscn, tscn })
        {
            Assert.Equal([("Inner", "Button")], Types(facts));
            Assert.Equal([("Big", "Label"), ("Flat", "Button")], Uses(facts));
            Assert.Equal(["res://ui.tres"], facts.ThemeFiles);
        }
    }

    [Fact]
    public void FlatPropItemsMakeTheSameTypesAsThemeTypeElements()
    {
        ThemeFacts facts = Xscn(
            $"""
            <Theme {X}>
              <x:Prop Name="Big/base_type" Value="&amp;&quot;Label&quot;" />
              <x:Prop Name="Big/colors/font_color" Value="Color(1, 0, 0, 1)" />
            </Theme>
            """,
            XscnDocumentKind.Resource
        );

        ThemeTypeDeclaration big = Assert.Single(facts.Types);
        Assert.Equal(("Big", "Label", 1, 1), (big.Name, big.Base, big.Line, big.Column));
    }

    [Fact]
    public void AThemeInTheResourceTableDeclaresItsTypes()
    {
        ThemeFacts facts = Xscn(
            $"""
            <Control {X} Name="R">
              <x:Resources>
                <Theme x:Key="T">
                  <x:ThemeType Name="A" Base="Label" />
                  <x:ThemeType Name="B" Constants.a="1" />
                </Theme>
              </x:Resources>
            </Control>
            """
        );

        Assert.Equal([("A", "Label"), ("B", null)], Types(facts));
    }

    [Fact]
    public void AnInstanceAndAnOverrideHaveNoClass()
    {
        ThemeFacts xscn = Xscn(
            $"""
            <Control {X} Name="R">
              <x:Instance Name="I" Scene="res://d.xscn">
                <x:Override Path="P">
                  <x:Prop Name="theme_type_variation" Value="&amp;&quot;Over&quot;" />
                </x:Override>
              </x:Instance>
              <x:Instance Name="J" Scene="res://d.xscn">
                <x:Prop Name="theme_type_variation" Value="&amp;&quot;Inst&quot;" />
              </x:Instance>
            </Control>
            """
        );
        ThemeFacts tscn = Tscn(
            """
            [gd_scene format=3]

            [ext_resource type="PackedScene" path="res://d.tscn" id="1"]

            [node name="R" type="Control"]

            [node name="I" parent="." instance=ExtResource("1")]

            [node name="P" parent="I"]
            theme_type_variation = &"Over"

            [node name="J" parent="." instance=ExtResource("1")]
            theme_type_variation = &"Inst"
            """
        );

        (string, string?)[] expected = [("Over", null), ("Inst", null)];
        Assert.Equal(expected, Uses(xscn));
        Assert.Equal(expected, Uses(tscn));
    }

    [Fact]
    public void AnEmptyVariationIsNoUse()
    {
        Assert.Empty(Xscn($"""<Control {X} Name="R" ThemeTypeVariation="" />""").Uses);
        Assert.Empty(
            Tscn(
                """
                [gd_scene format=3]

                [node name="R" type="Control"]
                theme_type_variation = &""
                """
            ).Uses
        );
    }

    [Fact]
    public void AnEmptyOrUnnamedBaseIsNoBase()
    {
        ThemeFacts facts = Tscn(
            """
            [gd_resource type="Theme" format=3]

            [resource]
            A/base_type = &""
            B/base_type = 5
            C/base_type = "Label"
            C/colors/a.b = Color(1, 0, 0, 1)
            D/odd/x = 1
            """
        );

        Assert.Equal([("A", null), ("B", null), ("C", "Label")], Types(facts));
    }

    [Fact]
    public void OnlyAThemesResourceHoldsTypes()
    {
        ThemeFacts facts = Tscn(
            """
            [gd_resource type="StyleBoxFlat" format=3]

            [sub_resource type="Gradient" id="1"]
            A/constants/x = 1

            [resource]
            B/constants/x = 1
            """
        );

        Assert.Empty(facts.Types);
    }

    [Fact]
    public void ANodeOfAnExtensionClassNamesItInBothForms()
    {
        XscnParseResult parsed = XscnParser.Parse(
            $"""<Control {X} Name="R"><MyExt Name="E" ThemeTypeVariation="MyExt" /></Control>""",
            XscnDocumentKind.Scene,
            Metadata
        );
        ThemeFacts xscn = XscnThemeFacts.Of(
            parsed.Document,
            $"""<Control {X} Name="R"><MyExt Name="E" ThemeTypeVariation="MyExt" /></Control>""",
            Metadata
        );
        ThemeFacts tscn = Tscn(
            """
            [gd_scene format=3]

            [node name="R" type="Control"]

            [node name="E" type="MyExt" parent="."]
            theme_type_variation = &"MyExt"
            """
        );

        foreach (ThemeFacts facts in new[] { xscn, tscn })
        {
            Assert.Equal(["MyExt"], facts.Classes);
            Assert.Equal([("MyExt", "MyExt")], Uses(facts));
        }
    }

    [Fact]
    public void StringsAtAnyDepthAreHeldInBothForms()
    {
        ThemeFacts xscn = Xscn(
            $$"""
            <Control {{X}} Name="R" TooltipText="Plain">
              <Control.Theme>
                <Theme>
                  <x:ThemeType Name="Own" Base="Own" />
                </Theme>
              </Control.Theme>
              <x:Prop Name="metadata/kinds" Value="[&amp;&quot;InArray&quot;, {&quot;Key&quot;: &quot;InDictionary&quot;}]" />
              <x:Prop Name="metadata/packed" Value="PackedStringArray(&quot;InPacked&quot;)" />
              <x:Connect Signal="Ready" To="." Method="M" Binds="[&quot;Bound&quot;]" />
            </Control>
            """
        );
        ThemeFacts tscn = Tscn(
            """
            [gd_scene format=3]

            [sub_resource type="Theme" id="1"]
            Own/base_type = &"Own"

            [node name="R" type="Control"]
            tooltip_text = "Plain"
            theme = SubResource("1")
            metadata/kinds = [&"InArray", {"Key": "InDictionary"}]
            metadata/packed = PackedStringArray("InPacked")

            [connection signal="ready" from="." to="." method="M" binds= ["Bound"]]
            """
        );

        string[] expected = ["Bound", "InArray", "InDictionary", "InPacked", "Key", "Plain"];
        Assert.Equal(expected, xscn.Strings.Order(StringComparer.Ordinal));
        Assert.Equal(expected, tscn.Strings.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("x = 1\n")]
    [InlineData("[resource]\n")]
    public void ATextWithoutAHeaderThrows(string text) => Assert.Throws<TscnParseException>(() => Tscn(text));

    [Fact]
    public void ANodesThemeWrittenAsAPathValueIsAThemeFileInBothForms()
    {
        ThemeFacts xscn = Xscn(
            $"""
            <Control {X} Name="R">
              <x:Prop Name="theme" Value="Resource(&quot;uid://abc&quot;, &quot;res://ui.res&quot;)" />
              <Control Name="U">
                <x:Prop Name="theme" Value="Resource(&quot;uid://only&quot;)" />
              </Control>
            </Control>
            """
        );
        ThemeFacts tscn = Tscn(
            """
            [gd_scene format=3]

            [node name="R" type="Control"]
            theme = Resource("res://ui.res")

            [node name="U" type="Control" parent="."]
            theme = Resource("uid://only")
            """
        );

        Assert.Equal(["res://ui.res"], xscn.ThemeFiles);
        Assert.Equal(["res://ui.res"], tscn.ThemeFiles);
    }

    [Fact]
    public void EveryExternalThemeOfATextFileIsAThemeFileWhateverUsesIt()
    {
        ThemeFacts facts = Tscn(
            """
            [gd_scene format=3]

            [ext_resource type="Theme" path="res://dark.res" id="1"]
            [ext_resource type="Texture2D" path="res://icon.res" id="2"]

            [node name="R" type="Control"]
            metadata/skin = ExtResource("1")
            metadata/icon = ExtResource("2")
            """
        );

        Assert.Equal(["res://dark.res"], facts.ThemeFiles);
    }

    [Fact]
    public void AFileOnAPropertyTypedAsAThemeIsAThemeFileWhateverItsName()
    {
        // Control's Theme property under another Godot name, as no bundled class types a second one.
        string json = File.ReadAllText(RepoFiles.PathOf("metadata", "godot-4.7.json")).Replace("\"name\": \"theme\"", "\"name\": \"skin\"");
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var renamed = GodotMetadata.Load(stream);
        string text = $"""<Control {X} Name="R" Skin="res://dark.res" />""";

        XscnParseResult parsed = XscnParser.Parse(text, XscnDocumentKind.Scene, renamed);
        Assert.Equal("", string.Join(';', parsed.Diagnostics.Select(found => found.Message)));
        ThemeFacts facts = XscnThemeFacts.Of(parsed.Document, text, renamed);

        Assert.Equal(["res://dark.res"], facts.ThemeFiles);
    }

    [Fact]
    public void PositionsAreOneBased()
    {
        ThemeFacts xres = Xscn($"<Theme {X}>\n  <x:ThemeType Name=\"A\" Constants.a=\"1\" />\n</Theme>", XscnDocumentKind.Resource);
        ThemeFacts xscn = Xscn($"<Control {X} Name=\"R\">\n    <Label Name=\"L\" ThemeTypeVariation=\"A\" />\n</Control>");
        ThemeFacts tres = Tscn("[gd_resource type=\"Theme\" format=3]\n\n[resource]\nA/constants/a = 1\nA/base_type = &\"Label\"\n");
        ThemeFacts tscn = Tscn("[gd_scene format=3]\n\n[node name=\"R\" type=\"Control\"]\n  theme_type_variation = &\"A\"\n");

        Assert.Equal((2, 3), (xres.Types[0].Line, xres.Types[0].Column));
        Assert.Equal((2, 5), (xscn.Uses[0].Line, xscn.Uses[0].Column));
        Assert.Equal((4, 1), (tres.Types[0].Line, tres.Types[0].Column));
        Assert.Equal((4, 3), (tscn.Uses[0].Line, tscn.Uses[0].Column));
    }

    [Fact]
    public void ATextGodotCannotLoadThrows() => Assert.Throws<TscnParseException>(() => Tscn("[gd_scene format=3]\n\n[node name=\"R\"]\nx = )\n"));
}
