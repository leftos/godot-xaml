using System.Text;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Values;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Conversion;

// .tscn to .xscn and back: through the model with the forward ids kept, which must write Godot's bytes again, and through
// the .xscn text with new ids, which must write the same scene but for its ids and property order.
public sealed class SceneRoundTripTests
{
    private const string Nested = """[ext_resource type="PackedScene" path="res://cases/nested.tscn" id="1_n3st3"]""";

    private static readonly GodotMetadata Metadata = GodotMetadata.Load(RepoFiles.PathOf("metadata", "godot-4.7.json"));

    private static readonly GodotMetadata Metadata48 = GodotMetadata.LoadBundled("4.8");

    private static readonly ConversionOptions Options = new() { Seed = 7 };

    public static TheoryData<string> Fixtures =>
        new(
            "animation_player_library",
            "bone_chain_settings",
            "connections",
            "ext_resource",
            "groups",
            "gui_item_arrays",
            "gui_tabs_graph",
            "inherited",
            "instanced",
            "instanced_order",
            "lone_root",
            "multiline",
            "nested",
            "order_inner",
            "physics_bones",
            "placeholder",
            "placeholder_order",
            "property_order",
            "script_node",
            "shader_parameters",
            "skeleton_bones",
            "skeleton_modification_chains",
            "stored_defaults",
            "sub_resources",
            "tile_map_grid_map",
            "two_bone_ik_modifiers",
            "unique_name"
        );

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void ConvertsGodotSceneThereAndBackByteIdentical(string fixture)
    {
        string text = ReadFixture(FixtureFolder(fixture), fixture + ".tscn");

        Assert.Equal(text, ThroughModel(text, XscnDocumentKind.Scene, Metadata));
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void ConvertsGodotSceneThroughXscnTextAndBack(string fixture)
    {
        string text = ReadFixture(FixtureFolder(fixture), fixture + ".tscn");

        Assert.Equal(Comparable(TscnReader.Read(text)), Comparable(ThroughText(text, XscnDocumentKind.Scene, Metadata)));
    }

    // Godot 4.8's saves of a scene's own properties, of scenes embedded in PackedScene sub-resources and of the dynamic
    // property families it added.
    public static TheoryData<string> Fixtures48 =>
        new(
            "scene_meta",
            "embedded_scene",
            "embedded_only",
            "embedded_empty",
            "embedded_target",
            "embedded_instance",
            "popup_indeterminate",
            "bone_modifiers_48"
        );

    [Theory]
    [MemberData(nameof(Fixtures48))]
    public void ConvertsAFourEightSceneThereAndBackByteIdentical(string fixture)
    {
        string text = ReadFixture("tscn48", fixture + ".tscn");

        Assert.Equal(text, ThroughModel(text, XscnDocumentKind.Scene, Metadata48));
    }

    [Theory]
    [MemberData(nameof(Fixtures48))]
    public void ConvertsAFourEightSceneThroughXscnTextAndBack(string fixture)
    {
        string text = ReadFixture("tscn48", fixture + ".tscn");

        Assert.Equal(Comparable(TscnReader.Read(text)), Comparable(ThroughText(text, XscnDocumentKind.Scene, Metadata48)));
    }

    [Fact]
    public void UidsOnTheHeaderAndAnExtResourceRoundTrip() =>
        AssertRoundTrips(
            """
            [gd_scene format=3 uid="uid://b1x2y3"]

            [ext_resource type="Texture2D" uid="uid://c4d5e6" path="res://icon.png" id="1_ic0n5"]

            [node name="Root" type="Sprite2D" unique_id=1]
            texture = ExtResource("1_ic0n5")

            """
        );

    // Godot writes each section on one line, longer than the source line limit allows.
    private const string IdPathNode =
        "[node name=\"Child\" type=\"Node\" parent=\".\" parent_id_path=PackedInt32Array(1) owner=\"Inst\" "
        + "owner_uid_path=PackedInt32Array(1, 2) unique_id=3]";

    private const string IdPathConnection =
        "[connection signal=\"ready\" from=\"Inst\" to=\".\" method=\"update_configuration_warnings\" "
        + "from_uid_path=PackedInt32Array(2, 5) to_uid_path=PackedInt32Array(1)]";

    [Fact]
    public void IdPathsRoundTrip() =>
        AssertRoundTrips(
            $"""
            [gd_scene format=3]

            {Nested}

            [node name="Root" type="Node" unique_id=1]

            [node name="Inst" parent="." unique_id=2 instance=ExtResource("1_n3st3")]

            {IdPathNode}

            {IdPathConnection}

            """
        );

    [Fact]
    public void Format4ContentRoundTrips() =>
        AssertRoundTrips(
            """
            [gd_scene format=4]

            [node name="Root" type="Node" unique_id=1]
            metadata/points = PackedVector4Array(1, 2, 3, 4, 0.5, 0, 0, 1)

            """
        );

    [Fact]
    public void NestedInlineResourcesRoundTrip() =>
        AssertRoundTrips(
            """
            [gd_scene format=3]

            [sub_resource type="Gradient" id="Gradient_gr4d1"]
            colors = PackedColorArray(1, 0, 0, 1, 0, 0, 1, 1)

            [sub_resource type="GradientTexture2D" id="GradientTexture2D_0n3us"]
            gradient = SubResource("Gradient_gr4d1")
            width = 8

            [node name="Root" type="Sprite2D" unique_id=1]
            texture = SubResource("GradientTexture2D_0n3us")

            """
        );

    [Fact]
    public void ResourceSharedInsideAnArrayRoundTrips() =>
        AssertRoundTrips(
            """
            [gd_scene format=3]

            [sub_resource type="StyleBoxFlat" id="StyleBoxFlat_a1b2c"]
            bg_color = Color(1, 0, 0, 1)

            [node name="Root" type="Node" unique_id=1]
            metadata/styles = [SubResource("StyleBoxFlat_a1b2c"), SubResource("StyleBoxFlat_a1b2c")]

            [node name="Panel" type="Panel" parent="." unique_id=2]
            theme_override_styles/panel = SubResource("StyleBoxFlat_a1b2c")

            """
        );

    [Fact]
    public void SubResourceUsedTwiceRoundTrips() =>
        AssertRoundTrips(
            """
            [gd_scene format=3]

            [sub_resource type="CanvasItemMaterial" id="CanvasItemMaterial_sh4r3"]
            light_mode = 1

            [node name="Root" type="Node2D" unique_id=1]

            [node name="One" type="Sprite2D" parent="." unique_id=2]
            material = SubResource("CanvasItemMaterial_sh4r3")

            [node name="Two" type="Sprite2D" parent="." unique_id=3]
            material = SubResource("CanvasItemMaterial_sh4r3")

            """
        );

    [Fact]
    public void ExtResourceInsideADictionaryRoundTrips() =>
        AssertRoundTrips(
            """
            [gd_scene format=3]

            [ext_resource type="Texture2D" path="res://icon.png" id="1_ic0n5"]

            [node name="Root" type="Node" unique_id=1]
            metadata/icons = {
            "main": ExtResource("1_ic0n5")
            }

            """
        );

    [Fact]
    public void ConnectionFromInsideAnInstanceRoundTrips() =>
        AssertRoundTrips(
            $"""
            [gd_scene format=3]

            {Nested}

            [node name="Root" type="Node" unique_id=1]

            [node name="Inst" parent="." unique_id=2 instance=ExtResource("1_n3st3")]

            [connection signal="ready" from="Inst/A" to="." method="update_configuration_warnings"]

            """
        );

    [Fact]
    public void EditableInstanceWithAnAddedNodeRoundTrips() =>
        AssertRoundTrips(
            $"""
            [gd_scene format=3]

            {Nested}

            [node name="Root" type="Node" unique_id=1]

            [node name="Inst" parent="." unique_id=2 instance=ExtResource("1_n3st3")]

            [node name="Added" type="Node" parent="Inst/A" index="1" unique_id=3]

            [editable path="Inst"]

            """
        );

    // Overrides never nest, so Added goes inside override A with A/B its sibling, and the way back writes A, A/Added, A/B:
    // the same sections, which Godot orders by index=, in another order.
    [Fact]
    public void NestedOverrideOrderKeepsTheSameNodes()
    {
        string text = $"""
            [gd_scene format=3]

            {Nested}

            [node name="Root" type="Node" unique_id=1]

            [node name="Inst" parent="." unique_id=2 instance=ExtResource("1_n3st3")]

            [node name="A" parent="Inst" index="0" unique_id=3]
            position = Vector2(9, 9)

            [node name="B" parent="Inst/A" index="0" unique_id=4]
            process_priority = 2

            [node name="Added" type="Node" parent="Inst/A" index="1" unique_id=5]

            [editable path="Inst"]

            """;

        Assert.Equal(Sections(text), Sections(ThroughModel(text, XscnDocumentKind.Scene, Metadata)));
        Assert.Equal(Sections(Comparable(TscnReader.Read(text))), Sections(Comparable(ThroughText(text, XscnDocumentKind.Scene, Metadata))));
    }

    [Fact]
    public void ThemeTypePropertiesRoundTrip() =>
        AssertRoundTrips(
            """
            [gd_resource type="Theme" format=3]

            [sub_resource type="StyleBoxFlat" id="StyleBoxFlat_b1234"]
            bg_color = Color(1, 0, 0, 1)

            [resource]
            Button/colors/font_color = Color(0, 1, 0, 1)
            Button/styles/normal = SubResource("StyleBoxFlat_b1234")

            """,
            XscnDocumentKind.Resource
        );

    // The default library's key is empty, so it is no XML name and takes x:Prop with its resource in the table.
    [Fact]
    public void ADefaultAnimationLibraryRoundTripsThroughXProp()
    {
        const string Text = """
            [gd_scene format=3]

            [sub_resource type="AnimationLibrary" id="AnimationLibrary_d3f4u"]

            [node name="Root" type="AnimationPlayer" unique_id=1]
            libraries/ = SubResource("AnimationLibrary_d3f4u")

            """;

        string xscn = XscnWriter.Write(Forward(TscnReader.Read(Text), XscnDocumentKind.Scene, Metadata).Document, Metadata);

        Assert.Contains("<x:Prop Name=\"libraries/\"", xscn, StringComparison.Ordinal);
        Assert.Empty(XscnParser.Parse(xscn, XscnDocumentKind.Scene, Metadata).Diagnostics);
        AssertRoundTrips(Text);
    }

    // The saver records a resource after what it uses: the inner PackedScene, its nodes with it, before the outer one.
    [Fact]
    public void AnEmbeddedSceneInsideAnEmbeddedSceneRoundTrips() =>
        AssertRoundTrips48(
            """
            [gd_scene format=3]

            [sub_resource type="PackedScene" id="PackedScene_inner"]
            [node name="Deep" type="Node" unique_id=284512517]

            [sub_resource type="PackedScene" id="PackedScene_outer"]
            [node name="Middle" type="Node" unique_id=555163277]
            metadata/inner = SubResource("PackedScene_inner")

            [resource]

            [node name="Root" type="Node" unique_id=900974965]
            metadata/outer = SubResource("PackedScene_outer")

            """
        );

    // The scene's own properties are walked after its nodes, so a file x:Scene alone uses is numbered after the nodes' files.
    [Fact]
    public void AnExtResourceFirstMetInXSceneIsNumberedAfterTheNodesFiles() =>
        AssertRoundTrips48(
            """
            [gd_scene format=3]

            [ext_resource type="Texture2D" path="res://art/main.png" id="1_main"]
            [ext_resource type="Texture2D" path="res://art/own.png" id="2_own"]

            [resource]
            metadata/icon = ExtResource("2_own")

            [node name="Root" type="Sprite2D" unique_id=900974965]
            texture = ExtResource("1_main")

            """
        );

    // A resource the embedded scene meets first and the main tree uses again is one section, where first met.
    [Fact]
    public void ASubResourceSharedByTheMainAndAnEmbeddedSceneIsOneSection() =>
        AssertRoundTrips48(
            """
            [gd_scene format=3]

            [sub_resource type="CanvasItemMaterial" id="CanvasItemMaterial_shared"]
            blend_mode = 1

            [sub_resource type="PackedScene" id="PackedScene_embed"]
            [node name="InnerRoot" type="Node2D" unique_id=284512517]
            material = SubResource("CanvasItemMaterial_shared")

            [resource]

            [node name="Root" type="Node" unique_id=900974965]
            metadata/inner = SubResource("PackedScene_embed")

            [node name="Child" type="Node2D" parent="." unique_id=1080463239]
            material = SubResource("CanvasItemMaterial_shared")

            """
        );

    private static void AssertRoundTrips48(string text)
    {
        Assert.Equal(text, ThroughModel(text, XscnDocumentKind.Scene, Metadata48));
        Assert.Equal(Comparable(TscnReader.Read(text)), Comparable(ThroughText(text, XscnDocumentKind.Scene, Metadata48)));
    }

    private static void AssertRoundTrips(string text, XscnDocumentKind kind = XscnDocumentKind.Scene)
    {
        Assert.Equal(text, ThroughModel(text, kind, Metadata));
        Assert.Equal(Comparable(TscnReader.Read(text)), Comparable(ThroughText(text, kind, Metadata)));
    }

    // Forward, then back with the forward ids kept; the written text.
    private static string ThroughModel(string text, XscnDocumentKind kind, GodotMetadata metadata)
    {
        TscnDocument source = TscnReader.Read(text);
        ConversionResult<XscnDocument> forward = Forward(source, kind, metadata);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(forward.Document, metadata, BackOptions(source) with { KeepIds = forward.Ids });

        Assert.Empty(back.Issues);
        return TscnWriter.Write(back.Document);
    }

    // Forward, written as .xscn text and parsed again, then back with new ids.
    private static TscnDocument ThroughText(string text, XscnDocumentKind kind, GodotMetadata metadata)
    {
        TscnDocument source = TscnReader.Read(text);
        XscnParseResult parsed = XscnParser.Parse(XscnWriter.Write(Forward(source, kind, metadata).Document, metadata), kind, metadata);
        Assert.Empty(parsed.Diagnostics);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(parsed.Document, metadata, BackOptions(source));

        Assert.Empty(back.Issues);
        return back.Document;
    }

    private static ConversionResult<XscnDocument> Forward(TscnDocument source, XscnDocumentKind kind, GodotMetadata metadata)
    {
        ConversionResult<XscnDocument> forward = TscnToXscn.Convert(source, metadata, Options);
        Assert.Empty(forward.Issues);
        Assert.Equal(kind, forward.Document.Kind);
        return forward;
    }

    // The fixture's own ext_resource types, and its header's uid, as the saver passes the .uid sidecar's.
    private static ConversionOptions BackOptions(TscnDocument source) =>
        Options with
        {
            ExtResourceTypes = new TypesOf(source),
            Uid = source.Header.Uid,
            SceneFiles = SceneBackTests.FixtureScenes.Instance,
            SourceKey = "res://cases/round_trip.xscn",
        };

    private static string Comparable(TscnDocument document) => TscnWriter.Write(TscnTestNormalizer.Normalize(document));

    // The file's sections, blank-line separated, in ordinal order.
    private static string[] Sections(string text) => [.. text.Split("\n\n").Order(StringComparer.Ordinal)];

    private static string ReadFixture(string file) => ReadFixture("scenes", file);

    private static string ReadFixture(string folder, string file) =>
        new UTF8Encoding(false, true).GetString(File.ReadAllBytes(RepoFiles.PathOf("tests", "fixtures", folder, file)));

    // Godot's own saves live in "scenes"; a hand-written scene, which no saver could produce, lives in "stored".
    private static string FixtureFolder(string fixture) => fixture == "stored_defaults" ? "stored" : "scenes";

    private sealed class TypesOf(TscnDocument source) : IExtResourceTypes
    {
        public string? ClassOf(string path) => source.ExtResources.FirstOrDefault(ext => ext.Path == path)?.Type;
    }
}
