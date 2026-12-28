using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Values;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

public sealed class XscnParserTests
{
    private const string X = "xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\"";
    private static readonly GodotMetadata Real = GodotMetadata.Load(RepoFiles.PathOf("metadata", "godot-4.7.json"));
    private static readonly GodotMetadata Bundled48 = GodotMetadata.LoadBundled("4.8");

    [Fact]
    public void TheRootDeclaresItsSceneNamespaces()
    {
        XscnDocument document = Parse($"""<Control {X} xmlns:c="res://ui/" xmlns:res="res://" Name="Root" />""");

        Assert.Equal([new XscnNamespace("c", "res://ui/"), new XscnNamespace("res", "res://")], document.Namespaces);
        XscnNode root = Assert.IsType<XscnNode>(document.Root);
        Assert.Equal("Control", Assert.IsType<XscnClassType>(root.Type).Class.Name);
        Assert.Equal("Root", root.Name);
        Assert.Empty(root.Properties);
    }

    [Fact]
    public void TheUidTableListsEachFileAndItsUid()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <x:Uids>
                <x:Uid Path="res://ui/Modal.tscn" Value="uid://abc" />
                <x:Uid Path="res://art/frame.png" Value="uid://def" />
              </x:Uids>
            </Control>
            """
        );

        Assert.Equal([new XscnUid("res://ui/Modal.tscn", "uid://abc"), new XscnUid("res://art/frame.png", "uid://def")], document.Uids);
        Assert.Empty(Assert.IsType<XscnNode>(document.Root).Children);
    }

    [Fact]
    public void AResourceTableEntryHasAKeyThatAnAttributeRefersTo()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <x:Resources>
                <StyleBoxFlat x:Key="Panel" BgColor="1, 0, 0, 1" />
              </x:Resources>
              <PanelContainer Name="P" ThemeOverrideStyles.panel="{"{Panel}"}" />
            </Control>
            """
        );

        XscnResource resource = Assert.Single(document.Resources);
        Assert.Equal("Panel", resource.Key);
        Assert.Equal("StyleBoxFlat", Assert.IsType<XscnClassType>(resource.Type).Class.Name);
        XscnProperty color = Assert.Single(resource.Properties);
        Assert.Equal("bg_color", color.GodotName);
        GodotReal real = Assert.IsType<GodotReal>(Assert.IsType<XscnScalar>(color.Value).Value);
        Assert.Equal([1f, 0f, 0f, 1f], real.Components);
        XscnNode panel = ChildNode(document.Root, 0);
        Assert.Equal(new XscnProperty("theme_override_styles/panel", new XscnKeyRef("Panel")), Assert.Single(panel.Properties));
    }

    [Fact]
    public void ASceneTagResolvesThroughItsNamespaceAndTheUidTable()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} xmlns:c="res://ui/" Name="Root">
              <x:Uids>
                <x:Uid Path="res://ui/Modal.tscn" Value="uid://abc" />
              </x:Uids>
              <c:Modal Name="Confirm" />
              <c:Other Name="Other" />
            </Control>
            """
        );

        XscnNode modal = ChildNode(document.Root, 0);
        Assert.Equal(new XscnSceneType("res://ui/Modal.tscn"), modal.Type);
        Assert.Equal("Confirm", modal.Name);
        Assert.Equal(new XscnSceneType("res://ui/Other.xscn"), ChildNode(document.Root, 1).Type);
    }

    [Fact]
    public void AnOverrideInsideAnInstanceIsNamedByItsPath()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} xmlns:c="res://ui/" Name="Root">
              <c:Modal Name="Confirm" x:Editable="True" x:Index="2">
                <x:Override Path="Centre/Panel" Visible="False">
                  <Label Name="Added" />
                </x:Override>
              </c:Modal>
            </Control>
            """
        );

        XscnNode modal = ChildNode(document.Root, 0);
        Assert.True(modal.Editable);
        Assert.Equal(2, modal.Index);
        XscnOverride change = Assert.IsType<XscnOverride>(Assert.Single(modal.Children));
        Assert.Equal("Centre/Panel", change.Path);
        Assert.Equal(new XscnProperty("visible", new XscnScalar(new GodotBool(false))), Assert.Single(change.Properties));
        Assert.Equal("Added", Assert.IsType<XscnNode>(Assert.Single(change.Children)).Name);
    }

    [Fact]
    public void APropertyElementHoldsAnInlineResource()
    {
        XscnDocument document = Parse(
            $"""
            <PanelContainer {X} Name="Root">
              <PanelContainer.ThemeOverrideStyles.panel>
                <StyleBoxFlat CornerRadiusTopLeft="4" />
              </PanelContainer.ThemeOverrideStyles.panel>
            </PanelContainer>
            """
        );

        XscnProperty property = Assert.Single(Assert.IsType<XscnNode>(document.Root).Properties);
        Assert.Equal("theme_override_styles/panel", property.GodotName);
        XscnResource inline = Assert.IsType<XscnInline>(property.Value).Resource;
        Assert.Equal("StyleBoxFlat", Assert.IsType<XscnClassType>(inline.Type).Class.Name);
        Assert.Null(inline.Key);
        Assert.Equal(new XscnProperty("corner_radius_top_left", new XscnScalar(new GodotInt(4))), Assert.Single(inline.Properties));
    }

    [Fact]
    public void APropElementNamesThePropertyVerbatimAndHoldsGodotValueText()
    {
        XscnDocument document = Parse($"""<Control {X} Name="Root"><x:Prop Name="metadata/my key" Value="1" /></Control>""");

        XscnProperty property = Assert.Single(Assert.IsType<XscnNode>(document.Root).Properties);
        Assert.Equal(new XscnProperty("metadata/my key", new XscnScalar(new GodotInt(1))), property);
    }

    [Fact]
    public void AConnectElementCarriesTheReceiverFlagsAndBinds()
    {
        XscnDocument document = Parse(
            $"""<Button {X} Name="Root"><x:Connect Signal="Pressed" To="Panel" Method="Hide" Flags="Deferred, OneShot" Binds='[1, "a"]' /></Button>"""
        );

        XscnConnection connection = Assert.Single(Assert.IsType<XscnNode>(document.Root).Connections);
        Assert.Equal("pressed", connection.Signal);
        Assert.Equal("Panel", connection.To);
        Assert.Equal("Hide", connection.Method);
        Assert.Equal(1 | 2 | 4, connection.Flags);
        Assert.Equal([new GodotInt(1), new GodotString("a")], connection.Binds);
        Assert.Equal(0, connection.Unbinds);
    }

    [Fact]
    public void GodotSignalIsReadVerbatimOnAnInstance()
    {
        XscnDocument document = Parse(
            $"""<Control {X} Name="Root"><x:Instance Name="I" Scene="res://dialog.xscn">"""
                + """<x:Connect GodotSignal="Finished" To="Panel" Method="M" /></x:Instance></Control>"""
        );

        Assert.Equal("Finished", Assert.Single(ChildNode(document.Root, 0).Connections).Signal);
    }

    [Fact]
    public void GodotSignalIsReadVerbatimOnAKnownClass()
    {
        XscnDocument document = Parse(
            $"""<Control {X} Name="Root"><AudioStreamPlayer Name="Player">"""
                + """<x:Connect GodotSignal="Finished" To="Panel" Method="M" /></AudioStreamPlayer></Control>"""
        );

        Assert.Equal("Finished", Assert.Single(ChildNode(document.Root, 0).Connections).Signal);
    }

    [Fact]
    public void ASignalAttributeIsAConnectionToTheRootWithDefaultFlags()
    {
        XscnDocument document = Parse($"""<Control {X} Name="Root"><Button Name="Update" Pressed="on_x" /></Control>""");

        XscnNode button = ChildNode(document.Root, 0);
        Assert.Empty(button.Properties);
        XscnConnection connection = Assert.Single(button.Connections);
        Assert.Equal(("pressed", ".", "on_x", 2), (connection.Signal, connection.To, connection.Method, connection.Flags));
        Assert.Empty(connection.Binds);
    }

    // An element with no class of its own has no signal attributes, so an unprefixed attribute names a property.
    [Fact]
    public void ASignalNamedAttributeOnAnInstanceIsAProperty()
    {
        XscnParseResult result = XscnParser.Parse(
            $"""<Control {X} xmlns:c="res://ui/" Name="Root"><c:Modal Name="M" Pressed="OnPressed" /></Control>""",
            XscnDocumentKind.Scene,
            Real
        );

        XscnNode modal = ChildNode(result.Document.Root, 0);
        Assert.Empty(modal.Connections);
        // Pressed is also an agreed engine property name (pressed, a bool), so the text is not that property's value.
        Assert.Equal("pressed", Assert.Single(modal.Properties).GodotName);
    }

    [Fact]
    public void ASignalNamedAttributeOnAnXInstanceIsAProperty()
    {
        XscnParseResult result = XscnParser.Parse(
            $"""<Control {X} Name="Root"><x:Instance Scene="res://m.tscn" Name="M" Pressed="OnPressed" /></Control>""",
            XscnDocumentKind.Scene,
            Real
        );

        XscnNode instance = ChildNode(result.Document.Root, 0);
        Assert.Empty(instance.Connections);
        Assert.Equal("pressed", Assert.Single(instance.Properties).GodotName);
    }

    [Fact]
    public void ARootTaggedWithASceneInheritsIt()
    {
        XscnDocument document = Parse($"""<c:Base {X} xmlns:c="res://ui/" Name="Root" />""");

        XscnNode root = Assert.IsType<XscnNode>(document.Root);
        Assert.Equal(new XscnSceneType("res://ui/Base.xscn"), root.Type);
        Assert.Equal("Root", root.Name);
    }

    [Fact]
    public void AResourceDocumentsRootIsAResource()
    {
        XscnParseResult result = XscnParser.Parse("""<StyleBoxFlat BgColor="0, 0, 1, 1" />""", XscnDocumentKind.Resource, Real);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(XscnDocumentKind.Resource, result.Document.Kind);
        XscnResource root = Assert.IsType<XscnResource>(result.Document.Root);
        Assert.Equal("StyleBoxFlat", Assert.IsType<XscnClassType>(root.Type).Class.Name);
        Assert.Equal("bg_color", Assert.Single(root.Properties).GodotName);
    }

    [Fact]
    public void APercentMarksAUniqueName()
    {
        XscnNode root = Assert.IsType<XscnNode>(Parse("""<Button Name="%Press" />""").Root);

        Assert.Equal("Press", root.Name);
        Assert.True(root.Unique);
    }

    [Fact]
    public void ADottedAttributeIsAThemeOverride()
    {
        XscnNode root = Assert.IsType<XscnNode>(Parse("""<VBoxContainer Name="Root" ThemeOverrideConstants.separation="12" />""").Root);

        Assert.Equal(new XscnProperty("theme_override_constants/separation", new XscnScalar(new GodotInt(12))), Assert.Single(root.Properties));
    }

    [Fact]
    public void ACommentLeadsTheElementAfterItAndTrailsTheContentAtTheEnd()
    {
        XscnDocument document = Parse(
            $"""
            <!-- before root -->
            <Control {X} Name="Root">
              <!-- lead -->
              <Label Name="A" />
              <!-- tail -->
            </Control>
            """
        );

        XscnNode root = Assert.IsType<XscnNode>(document.Root);
        Assert.Equal([" before root "], root.LeadingComments);
        Assert.Equal([" lead "], ChildNode(root, 0).LeadingComments);
        Assert.Empty(ChildNode(root, 0).TrailingComments);
        Assert.Equal([" tail "], root.TrailingComments);
    }

    [Fact]
    public void ACommentBeforeAConnectStaysWithTheConnection()
    {
        XscnNode root = Assert.IsType<XscnNode>(
            Parse($"""<Button {X} Name="Root"><!-- c --><x:Connect Signal="Pressed" Method="Hide" /><Label Name="A" /></Button>""").Root
        );

        Assert.Equal([" c "], Assert.Single(root.Connections).LeadingComments);
        Assert.Empty(ChildNode(root, 0).LeadingComments);
    }

    [Fact]
    public void ACommentBeforeAPropStaysWithTheProperty()
    {
        XscnNode root = Assert.IsType<XscnNode>(
            Parse($"""<Control {X} Name="Root"><!-- p --><x:Prop Name="metadata/k" Value="1" /></Control>""").Root
        );

        Assert.Equal([" p "], Assert.Single(root.Properties).LeadingComments);
        Assert.Empty(root.TrailingComments);
    }

    [Fact]
    public void ACommentBeforeAPropertyElementStaysWithTheProperty()
    {
        XscnDocument document = Parse(
            $"""
            <PanelContainer {X} Name="Root">
              <!-- e -->
              <PanelContainer.ThemeOverrideStyles.panel>
                <StyleBoxFlat />
              </PanelContainer.ThemeOverrideStyles.panel>
            </PanelContainer>
            """
        );

        XscnNode root = Assert.IsType<XscnNode>(document.Root);
        XscnProperty property = Assert.Single(root.Properties);
        Assert.Equal([" e "], property.LeadingComments);
        Assert.Empty(Assert.IsType<XscnInline>(property.Value).Resource.LeadingComments);
        Assert.Empty(root.TrailingComments);
    }

    [Fact]
    public void ACommentBeforeAUidStaysWithTheUid()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <x:Uids>
                <!-- u -->
                <x:Uid Path="res://a.png" Value="uid://a" />
              </x:Uids>
            </Control>
            """
        );

        Assert.Equal([" u "], Assert.Single(document.Uids).LeadingComments);
        Assert.Empty(document.UidsTrailingComments);
    }

    [Fact]
    public void ACommentBeforeTheUidTableLeadsIt()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <!-- table -->
              <x:Uids>
                <x:Uid Path="res://a.png" Value="uid://a" />
              </x:Uids>
            </Control>
            """
        );

        Assert.Equal([" table "], document.UidsLeadingComments);
        Assert.Empty(Assert.IsType<XscnNode>(document.Root).TrailingComments);
    }

    [Fact]
    public void ACommentAfterTheLastUidTrailsTheTable()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <x:Uids>
                <x:Uid Path="res://a.png" Value="uid://a" />
                <!-- end -->
              </x:Uids>
            </Control>
            """
        );

        Assert.Equal([" end "], document.UidsTrailingComments);
        Assert.Empty(Assert.Single(document.Uids).LeadingComments);
    }

    [Fact]
    public void ACommentBeforeTheResourceTableLeadsIt()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <!-- table -->
              <x:Resources>
                <StyleBoxFlat x:Key="Panel" />
              </x:Resources>
            </Control>
            """
        );

        Assert.Equal([" table "], document.ResourcesLeadingComments);
        Assert.Empty(Assert.Single(document.Resources).LeadingComments);
        Assert.Empty(Assert.IsType<XscnNode>(document.Root).TrailingComments);
    }

    [Fact]
    public void ACommentAfterTheLastResourceTrailsTheTable()
    {
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <x:Resources>
                <StyleBoxFlat x:Key="Panel" />
                <!-- end -->
              </x:Resources>
            </Control>
            """
        );

        Assert.Equal([" end "], document.ResourcesTrailingComments);
        Assert.Empty(Assert.Single(document.Resources).TrailingComments);
    }

    [Fact]
    public void ACommentAfterTheHeldResourceTrailsTheProperty()
    {
        XscnNode root = Assert.IsType<XscnNode>(
            Parse($"""<Control {X} Name="Root"><Control.Theme><Theme /><!-- note --></Control.Theme></Control>""").Root
        );

        XscnProperty property = Assert.Single(root.Properties);
        Assert.Equal([" note "], property.TrailingComments);
        Assert.Empty(Assert.IsType<XscnInline>(property.Value).Resource.TrailingComments);
    }

    // XML 1.0 3.3.3, decoded by XmlText rather than the XML library: references are replaced once, whitespace in the value
    // becomes a space, and a bad reference is kept as written with the library's own error.
    [Theory]
    [InlineData("a&amp;b", "a&b", false)]
    [InlineData("&lt;&gt;", "<>", false)]
    [InlineData("&quot;x&quot;", "\"x\"", false)]
    [InlineData("\"x\"", "\"x\"", false)]
    [InlineData("&apos;", "'", false)]
    [InlineData("&#65;", "A", false)]
    [InlineData("&#x41;", "A", false)]
    [InlineData("&#x1F600;", "\U0001F600", false)]
    [InlineData("&amp;lt;", "&lt;", false)]
    [InlineData("a\tb", "a b", false)]
    [InlineData("a\nb", "a b", false)]
    [InlineData("a\rb", "a b", false)]
    [InlineData("a\r\nb", "a b", false)]
    [InlineData("&#9;", "\t", false)]
    [InlineData("&#10;", "\n", false)]
    [InlineData("&#13;", "\r", false)]
    [InlineData("&foo;", "&foo;", true)]
    [InlineData("&#xD800;", "&#xD800;", true)]
    public void ATextAttributeIsDecodedPerXml(string written, string expected, bool reported)
    {
        XscnParseResult result = XscnParser.Parse(
            $"<Control Name=\"Root\"><Label Name=\"L\" Text='{written}' /></Control>",
            XscnDocumentKind.Scene,
            Real
        );

        XscnProperty property = Assert.Single(ChildNode(result.Document.Root, 0).Properties);
        Assert.Equal(expected, Assert.IsType<GodotString>(Assert.IsType<XscnScalar>(property.Value).Value).Value);
        if (reported)
        {
            Assert.Equal("GX0001", Assert.Single(result.Diagnostics).Code);
        }
        else
        {
            Assert.Empty(result.Diagnostics);
        }
    }

    [Fact]
    public void RecordsWithoutCommentsEqualThemselvesWithEmptyCommentLists()
    {
        XscnDocument document = Parse(
            $"""
            <PanelContainer {X} Name="Root">
              <x:Uids>
                <x:Uid Path="res://a.png" Value="uid://a" />
              </x:Uids>
              <x:Resources>
                <StyleBoxFlat x:Key="Panel" />
              </x:Resources>
              <PanelContainer.ThemeOverrideStyles.panel><StyleBoxFlat /></PanelContainer.ThemeOverrideStyles.panel>
              <Button Name="B" Text="a" Pressed="OnPressed">
                <x:Connect Signal="Pressed" Method="M" />
              </Button>
              <x:Override Path="Centre/Panel" Visible="False" />
            </PanelContainer>
            """
        );

        XscnNode root = Assert.IsType<XscnNode>(document.Root);
        Assert.Equal(new XscnUid("res://a.png", "uid://a"), Assert.Single(document.Uids));
        XscnResource table = Assert.Single(document.Resources);
        Assert.Equal(table with { LeadingComments = [], TrailingComments = [] }, table);
        XscnResource inline = Assert.IsType<XscnInline>(Assert.Single(root.Properties).Value).Resource;
        Assert.Equal(inline with { LeadingComments = [], TrailingComments = [] }, inline);

        XscnNode button = ChildNode(root, 0);
        Assert.Equal(button with { LeadingComments = [], TrailingComments = [] }, button);
        Assert.Equal(new XscnProperty("text", new XscnScalar(new GodotString("a"))), Assert.Single(button.Properties));
        Assert.Contains(new XscnConnection("pressed", ".", "OnPressed", 2, [], 0, [], []), button.Connections);
        Assert.Contains(new XscnConnection("pressed", ".", "M", 2, [], 0, [], []), button.Connections);

        XscnOverride change = Assert.IsType<XscnOverride>(root.Children[1]);
        Assert.Equal(change with { LeadingComments = [], TrailingComments = [] }, change);

        XscnDocument emptied = document with
        {
            UidsLeadingComments = [],
            UidsTrailingComments = [],
            ResourcesLeadingComments = [],
            ResourcesTrailingComments = [],
        };
        Assert.Equal(emptied, document);
    }

    [Theory]
    [InlineData("4.7")]
    [InlineData("4.10")]
    [InlineData("5.0")]
    public void ARootMarkerIsReadIntoTheDocument(string version)
    {
        XscnDocument scene = Parse($"""<Control {X} xmlns:c="res://ui/" x:Godot="{version}" Name="Root" />""");
        XscnParseResult resource = XscnParser.Parse($"""<Gradient {X} x:Godot="{version}" />""", XscnDocumentKind.Resource, Real);

        Assert.Equal(version, scene.Godot);
        Assert.Empty(Assert.IsType<XscnNode>(scene.Root).Properties);
        Assert.Empty(resource.Diagnostics);
        Assert.Equal(version, resource.Document.Godot);
    }

    [Fact]
    public void AnUnmarkedFileReadsWithNoDiagnostic()
    {
        XscnDocument scene = Parse($"""<Control {X} Name="Root" />""");
        XscnParseResult resource = XscnParser.Parse($"""<Gradient {X} />""", XscnDocumentKind.Resource, Real);

        Assert.Null(scene.Godot);
        Assert.Empty(resource.Diagnostics);
        Assert.Null(resource.Document.Godot);
    }

    [Fact]
    public void ACSharpNameNoPropertyHasWarnsWithoutAScript()
    {
        const string Text = $"""<AnimationNodeBlendSpace2D {X} x:Godot="4.8" Triangles="PackedInt32Array(0, 1, 2)" />""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Resource, Bundled48);

        XscnDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(("GX0124", XscnSeverity.Warning), (diagnostic.Code, diagnostic.Severity));
        Assert.Equal("Triangles", Text.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        Assert.Equal(
            "Godot 4.8's AnimationNodeBlendSpace2D has no property Triangles, and the element has no script, so Godot ignores it.",
            diagnostic.Message
        );
        Assert.False(result.HasErrors);
        Assert.Equal("Triangles", Assert.Single(Assert.IsType<XscnResource>(result.Document.Root).Properties).GodotName);
    }

    [Theory]
    [InlineData("<Node2D " + X + " x:Godot=\"4.8\" Name=\"Root\" Triangles=\"1\" />", "Triangles")]
    [InlineData(
        "<Control "
            + X
            + " x:Godot=\"4.8\" Name=\"Root\"><x:Resources>"
            + "<AnimationNodeBlendSpace2D x:Key=\"Blend\" Triangles=\"PackedInt32Array(0, 1, 2)\" />"
            + "</x:Resources></Control>",
        "Triangles"
    )]
    [InlineData(
        "<PanelContainer "
            + X
            + " x:Godot=\"4.8\" Name=\"Root\"><PanelContainer.ThemeOverrideStyles.panel>"
            + "<StyleBoxFlat BogusProp=\"1\" /></PanelContainer.ThemeOverrideStyles.panel></PanelContainer>",
        "BogusProp"
    )]
    public void ACSharpNameNoPropertyOnEachElementKindWarns(string text, string name)
    {
        XscnParseResult result = XscnParser.Parse(text, XscnDocumentKind.Scene, Bundled48);

        XscnDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(("GX0124", XscnSeverity.Warning), (diagnostic.Code, diagnostic.Severity));
        Assert.Equal(name, text.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void APropertyElementNamingNoPropertyWarns()
    {
        const string Text =
            $"""<AnimationNodeBlendSpace2D {X} x:Godot="4.8" Name="Blend">"""
            + """<AnimationNodeBlendSpace2D.Triangles><Resource /></AnimationNodeBlendSpace2D.Triangles>"""
            + "</AnimationNodeBlendSpace2D>";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Scene, Bundled48);

        XscnDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(("GX0124", XscnSeverity.Warning), (diagnostic.Code, diagnostic.Severity));
        Assert.Equal("AnimationNodeBlendSpace2D.Triangles", Text.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        XscnProperty property = Assert.Single(Assert.IsType<XscnNode>(result.Document.Root).Properties);
        Assert.Equal("Triangles", property.GodotName);
        Assert.IsType<XscnInline>(property.Value);
    }

    [Fact]
    public void AScriptAttributeSilencesACSharpNameNoProperty()
    {
        const string Text = $"""<AnimationNodeBlendSpace2D {X} x:Godot="4.8" Script="res://s.gd" Triangles="PackedInt32Array(0, 1, 2)" />""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Resource, Bundled48);

        Assert.Empty(result.Diagnostics);
        Assert.Contains(Assert.IsType<XscnResource>(result.Document.Root).Properties, p => p.GodotName == "Triangles");
    }

    [Fact]
    public void AnOlderVersionWithThePropertyIsSilent()
    {
        const string Text = $"""<AnimationNodeBlendSpace2D {X} x:Godot="4.7" Triangles="PackedInt32Array(0, 1, 2)" />""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Resource, Real);

        Assert.Empty(result.Diagnostics);
        Assert.Equal("triangles", Assert.Single(Assert.IsType<XscnResource>(result.Document.Root).Properties).GodotName);
    }

    [Fact]
    public void ALowercaseNameIsSilent()
    {
        const string Text = $"""<AnimationNodeBlendSpace2D {X} x:Godot="4.8" triangles="PackedInt32Array(0, 1, 2)" />""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Resource, Bundled48);

        Assert.Empty(result.Diagnostics);
        Assert.Equal("triangles", Assert.Single(Assert.IsType<XscnResource>(result.Document.Root).Properties).GodotName);
    }

    [Fact]
    public void APropChildSettingScriptSilencesACSharpNameNoProperty()
    {
        const string Text =
            $"""<AnimationNodeBlendSpace2D {X} x:Godot="4.8" Name="Blend" Triangles="PackedInt32Array(0, 1, 2)">"""
            + """<x:Prop Name="script" Value='Resource("res://s.gd")' /></AnimationNodeBlendSpace2D>""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Scene, Bundled48);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AScriptPropertyElementSilencesACSharpNameNoProperty()
    {
        const string Text =
            $"""<AnimationNodeBlendSpace2D {X} x:Godot="4.8" Name="Blend" Triangles="PackedInt32Array(0, 1, 2)">"""
            + """<AnimationNodeBlendSpace2D.script><GDScript /></AnimationNodeBlendSpace2D.script>"""
            + "</AnimationNodeBlendSpace2D>";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Scene, Bundled48);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AnUnknownClassIsSilent()
    {
        const string Text = $"""<Control {X} x:Godot="4.8" Name="Root"><GdextClass Name="Child" Triangles="1" /></Control>""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Scene, Bundled48);

        Assert.DoesNotContain(result.Diagnostics, d => d.Code == XscnCodes.UnnamedProperty);
        Assert.Contains(result.Diagnostics, d => d.Code == XscnCodes.UnknownClass);
    }

    [Fact]
    public void AnInstanceIsSilent()
    {
        const string Text =
            $"""<Control {X} x:Godot="4.8" Name="Root"><x:Instance Name="I" Scene="res://modal.xscn" """
            + """Triangles="PackedInt32Array(0, 1, 2)" /></Control>""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Scene, Bundled48);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AnOverrideIsSilent()
    {
        const string Text =
            $"""<Control {X} x:Godot="4.8" Name="Root"><x:Instance Name="I" Scene="res://modal.xscn">"""
            + """<x:Override Path="Panel" Triangles="PackedInt32Array(0, 1, 2)" /></x:Instance></Control>""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Scene, Bundled48);

        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData(
        "<Control "
            + X
            + " Name=\"Root\"><InstancePlaceholder Name=\"Later\" x:InstancePlaceholder=\"res://enemy.tscn\""
            + " Speed=\"5.0\" /></Control>"
    )]
    [InlineData(
        "<Control "
            + X
            + " Name=\"Root\"><InstancePlaceholder Name=\"Later\" Speed=\"5.0\""
            + " x:InstancePlaceholder=\"res://enemy.tscn\" /></Control>"
    )]
    public void AnInstancePlaceholderIsSilentWhateverTheAttributeOrder(string text)
    {
        XscnParseResult result = XscnParser.Parse(text, XscnDocumentKind.Scene, Real);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ASignalNameOnAResourceIsSilent()
    {
        XscnParseResult result = XscnParser.Parse($"""<StyleBoxFlat {X} Changed="1" />""", XscnDocumentKind.Resource, Real);

        Assert.DoesNotContain(result.Diagnostics, d => d.Code == XscnCodes.UnnamedProperty);
    }

    [Fact]
    public void ASignalNameAsAPropertyElementIsSilent()
    {
        const string Text = $"""<Button {X} Name="Root"><Button.Pressed><Resource /></Button.Pressed></Button>""";
        XscnParseResult result = XscnParser.Parse(Text, XscnDocumentKind.Scene, Real);

        Assert.DoesNotContain(result.Diagnostics, d => d.Code == XscnCodes.UnnamedProperty);
    }

    [Theory]
    [InlineData("<Control " + X + " x:Godot=\"4.8\" Name=\"Root\" Visible=\"True\" />")]
    [InlineData("<Button " + X + " x:Godot=\"4.8\" Name=\"B\" Pressed=\"OnPressed\" />")]
    [InlineData("<Control " + X + " x:Godot=\"4.8\" Name=\"Root\" ThemeOverrideConstants.separation=\"12\" />")]
    [InlineData("<Node2D " + X + " x:Godot=\"4.8\" Name=\"N\" legacy_text=\"1\" />")]
    public void AResolvedSpecialOrLowercaseAttributeIsSilent(string text)
    {
        XscnParseResult result = XscnParser.Parse(text, XscnDocumentKind.Scene, Bundled48);

        Assert.Empty(result.Diagnostics);
    }

    // A Theme's items read the same grouped by type and flat.
    [Fact]
    public void AThemeTypeReadsAsItsFlatProperties()
    {
        XscnResource grouped = ParseTheme(
            """
            <x:ThemeType
                Name="0 A-B.é"
                Base="Label"
                Colors.0x="1, 0.5, 0, 1"
                Constants.gap="-2"
                FontSizes.size="20"
                Fonts.font="res://f.ttf"
                Icons.icon="{Icon}"
                Styles.normal="{x:Null}" />
            <x:ThemeType Name="T" Base="" />
            """
        );
        XscnResource flat = ParseTheme(
            """
            <x:Prop Name="0 A-B.é/base_type" Value='&amp;"Label"' />
            <x:Prop Name="0 A-B.é/colors/0x" Value="Color(1, 0.5, 0, 1)" />
            <x:Prop Name="0 A-B.é/constants/gap" Value="-2" />
            <x:Prop Name="0 A-B.é/font_sizes/size" Value="20" />
            <x:Prop Name="0 A-B.é/fonts/font" Value='Resource("res://f.ttf")' />
            <x:Prop Name="0 A-B.é/icons/icon" Value="{Icon}" />
            <x:Prop Name="0 A-B.é/styles/normal" Value="null" />
            <x:Prop Name="T/base_type" Value='&amp;""' />
            """
        );

        Assert.Equal(flat.Properties, grouped.Properties);
        Assert.Equal(["0 A-B.é", "T"], grouped.ThemeTypes.Select(type => type.Name));
        Assert.Empty(flat.ThemeTypes);
    }

    [Theory]
    [InlineData("Styles", "styles")]
    [InlineData("Fonts", "fonts")]
    [InlineData("Icons", "icons")]
    public void AThemeTypesPropertyElementHoldsAResource(string kind, string godotKind)
    {
        XscnResource theme = ParseTheme(
            $"""<x:ThemeType Name="T"><x:ThemeType.{kind}.a><StyleBoxFlat DrawCenter="False" /></x:ThemeType.{kind}.a></x:ThemeType>"""
        );

        XscnProperty item = Assert.Single(theme.Properties);
        Assert.Equal($"T/{godotKind}/a", item.GodotName);
        Assert.Equal("draw_center", Assert.Single(Assert.IsType<XscnInline>(item.Value).Resource.Properties).GodotName);
    }

    [Fact]
    public void AThemeTypesCommentsStayWhereTheyStand()
    {
        const string Text = """
            <!-- before type -->
            <x:ThemeType Name="T" Base="Label">
              <!-- before item -->
              <x:ThemeType.Styles.normal>
                <StyleBoxFlat />
                <!-- after resource -->
              </x:ThemeType.Styles.normal>
              <!-- end of type -->
            </x:ThemeType>
            <!-- before prop -->
            <x:Prop Name="U/constants/a" Value="1" />
            <!-- end of theme -->
            """;
        XscnResource theme = ParseTheme(Text);

        XscnThemeType type = Assert.Single(theme.ThemeTypes);
        Assert.Equal([" before type "], type.LeadingComments);
        Assert.Equal([" end of type "], type.TrailingComments);
        Assert.Equal(["T/base_type", "T/styles/normal", "U/constants/a"], theme.Properties.Select(p => p.GodotName));
        Assert.Equal([" before item "], theme.Properties[1].LeadingComments);
        Assert.Equal([" after resource "], theme.Properties[1].TrailingComments);
        Assert.Equal([" before prop "], theme.Properties[2].LeadingComments);
        Assert.Equal([" end of theme "], theme.TrailingComments);
        string source = ThemeText(Text);
        Assert.Equal(source.IndexOf("<x:ThemeType ", StringComparison.Ordinal), type.Span.Start);
        Assert.Equal(source.IndexOf("</x:ThemeType>\n", StringComparison.Ordinal) + "</x:ThemeType>".Length, type.Span.Start + type.Span.Length);
    }

    [Fact]
    public void AThemeTypeIsReadInATableEntryAndInAnInlineTheme()
    {
        const string Type = """<x:ThemeType Name="T" Constants.a="1" />""";
        XscnDocument document = Parse(
            $"""
            <Control {X} Name="Root">
              <x:Resources><Theme x:Key="K">{Type}</Theme></x:Resources>
              <Control.Theme><Theme>{Type}</Theme></Control.Theme>
            </Control>
            """
        );

        XscnValue inline = Assert.Single(Assert.IsType<XscnNode>(document.Root).Properties).Value;
        Assert.All(
            [Assert.Single(document.Resources), Assert.IsType<XscnInline>(inline).Resource],
            theme =>
            {
                Assert.Equal("T/constants/a", Assert.Single(theme.Properties).GodotName);
                Assert.Equal("T", Assert.Single(theme.ThemeTypes).Name);
            }
        );
    }

    [Fact]
    public void AThemeTypesSoundsAreReadWhereGodotHasThem()
    {
        XscnParseResult result = XscnParser.Parse(
            $"""<Theme {X}><x:ThemeType Name="T" Sounds.click="res://c.ogg" /></Theme>""",
            XscnDocumentKind.Resource,
            Bundled48
        );

        Assert.Empty(result.Diagnostics);
        Assert.Equal(new XscnProperty("T/sounds/click", new XscnFile("res://c.ogg")), Assert.Single(((XscnResource)result.Document.Root).Properties));
    }

    private static string ThemeText(string content) => $"<Theme {X}>\n{content}\n</Theme>";

    private static XscnResource ParseTheme(string content)
    {
        XscnParseResult result = XscnParser.Parse(ThemeText(content), XscnDocumentKind.Resource, Real);
        Assert.Empty(result.Diagnostics);
        return Assert.IsType<XscnResource>(result.Document.Root);
    }

    private static XscnDocument Parse(string text)
    {
        XscnParseResult result = XscnParser.Parse(text, XscnDocumentKind.Scene, Real);
        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
        return result.Document;
    }

    private static XscnNode ChildNode(XscnElement parent, int index) => Assert.IsType<XscnNode>(Assert.IsType<XscnNode>(parent).Children[index]);
}
