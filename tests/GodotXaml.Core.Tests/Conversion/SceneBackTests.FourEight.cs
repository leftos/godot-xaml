using GodotXaml.Core.Conversion;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;
using static GodotXaml.Core.Tests.Conversion.BackHelpers;

namespace GodotXaml.Core.Tests.Conversion;

// Godot 4.8 .xscn scenes to what Godot 4.8 wrote, and the scenes that hold a built-in PackedScene.
public sealed partial class SceneBackTests
{
    private static readonly GodotMetadata Metadata48 = GodotMetadata.LoadBundled("4.8");

    public static TheoryData<string> Fixtures48 =>
        new(
            "popup_indeterminate",
            "bone_modifiers_48",
            "animation_tree_48",
            "bone_chain_settings_48",
            "two_bone_ik_modifiers_48",
            "animation_player_library_48"
        );

    // Ids normalised on both sides; property order is compared as Godot wrote it.
    [Theory]
    [MemberData(nameof(Fixtures48))]
    public void ConvertsAFourEightXscnToTheGodotScene(string fixture)
    {
        TscnDocument expected = TscnReader.Read(ReadFixture("tscn48", fixture + ".tscn"));

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(Golden48(fixture), Metadata48, Options48(fixture, expected));

        Assert.Empty(back.Issues);
        Assert.Equal(TscnTestNormalizer.Comparable(expected), TscnTestNormalizer.Comparable(back.Document));
    }

    // A 4.7 PackedScene keeps its nodes in _bundled, and Godot 4.7 writes no [resource] section for a scene.
    [Fact]
    public void AFourSevenSceneWithAPackedSceneSubResourceGetsNoResourceSection()
    {
        var packed = new XscnResource
        {
            Type = new XscnClassType(TestMetadata.FindClass("PackedScene")!),
            Properties = [new XscnProperty("_bundled", new XscnScalar(new GodotInt(0)))],
        };
        var root = new XscnNode
        {
            Type = new XscnClassType(TestMetadata.FindClass("Node")!),
            Name = "Root",
            Properties = [new XscnProperty("metadata/scene", new XscnInline(packed))],
        };
        var document = new XscnDocument(XscnDocumentKind.Scene, [], [], [], root, null);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(document, TestMetadata, Options);

        Assert.Empty(back.Issues);
        Assert.Equal("PackedScene", Assert.Single(back.Document.SubResources).Type);
        Assert.DoesNotContain("[resource]", TscnWriter.Write(back.Document), StringComparison.Ordinal);
    }

    // Godot 4.8 stable saves a built-in PackedScene as _bundled and refuses a scene file with a [resource] section
    // (4.8-stable scene/resources/resource_format_text.cpp:699-704), as 4.7 does.
    [Fact]
    public void AFourEightSceneWithABundledPackedSceneGetsNoResourceSection()
    {
        var packed = new XscnResource { Type = Class48("PackedScene"), Properties = [new XscnProperty("_bundled", new XscnScalar(new GodotInt(0)))] };
        var root = new XscnNode
        {
            Type = Class48("Node"),
            Name = "Root",
            Properties = [new XscnProperty("metadata/scene", new XscnInline(packed))],
        };
        var document = new XscnDocument(XscnDocumentKind.Scene, [], [], [], root, null);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(document, Metadata48, Options);

        Assert.Empty(back.Issues);
        Assert.Equal("PackedScene", Assert.Single(back.Document.SubResources).Type);
        Assert.DoesNotContain("[resource]", TscnWriter.Write(back.Document), StringComparison.Ordinal);
    }

    private static XscnClassType Class48(string name) => new(Metadata48.FindClass(name)!);

    private static XscnDocument Golden48(string fixture)
    {
        XscnParseResult parsed = XscnParser.Parse(ReadFixture("converted48", fixture + ".xscn"), XscnDocumentKind.Scene, Metadata48);
        Assert.Empty(parsed.Diagnostics);
        return parsed.Document;
    }

    // The options ConvertsXscnToTheGodotScene converts with.
    private static ConversionOptions Options48(string fixture, TscnDocument expected) =>
        Options with
        {
            ExtResourceTypes = new TypesOf(expected),
            Uid = expected.Header.Uid,
            SceneFiles = FixtureScenes.Instance,
            SourceKey = $"res://cases/{fixture}.xscn",
        };
}
