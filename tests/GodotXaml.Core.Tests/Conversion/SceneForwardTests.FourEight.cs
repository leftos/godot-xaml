using System.Collections.Immutable;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Conversion;

// Scenes Godot 4.8 saved to XscnDocument.
public sealed partial class SceneForwardTests
{
    private static readonly GodotMetadata Metadata48 = GodotMetadata.LoadBundled("4.8");

    public static TheoryData<string> Scenes48 =>
        new(
            "popup_indeterminate",
            "bone_modifiers_48",
            "animation_tree_48",
            "bone_chain_settings_48",
            "two_bone_ik_modifiers_48",
            "animation_player_library_48"
        );

    [Theory]
    [MemberData(nameof(Scenes48))]
    public void ConvertsAFourEightSceneToItsGoldenXscn(string name)
    {
        TscnDocument source = TscnReader.Read(ReadFixture("tscn48", name + ".tscn"));

        ConversionResult<XscnDocument> result = TscnToXscn.Convert(source, Metadata48, Options);

        Assert.Empty(result.Issues);
        Assert.Equal(ReadFixture("converted48", name + ".xscn"), XscnWriter.Write(result.Document, Metadata48));
    }

    [Theory]
    [MemberData(nameof(Scenes48))]
    public void AFourEightGoldenXscnIsCanonical(string name)
    {
        string golden = ReadFixture("converted48", name + ".xscn");

        XscnParseResult parsed = XscnParser.Parse(golden, XscnDocumentKind.Scene, Metadata48);

        Assert.Empty(parsed.Diagnostics);
        Assert.Equal(golden, XscnWriter.Write(parsed.Document, Metadata48));
    }

    // Every node, connection and editable of the file reaches the .xscn, an override counting as a node. The given scene
    // holds one of each, since the 4.8 fixtures hold none.
    [Fact]
    public void AFourEightConversionKeepsEveryNodeConnectionAndEditable()
    {
        TscnDocument source = TscnReader.Read(
            """
            [gd_scene format=3]

            [ext_resource type="PackedScene" path="res://held.tscn" id="1_h3ld"]

            [node name="Root" type="Node" unique_id=1]

            [node name="Inst" parent="." unique_id=2 instance=ExtResource("1_h3ld")]

            [node name="Child" parent="Inst" unique_id=3]
            visible = false

            [connection signal="ready" from="." to="." method="m"]

            [editable path="Inst"]

            """
        );

        XscnDocument document = Convert48(source);

        ImmutableArray<XscnNodeElement> elements = [.. Elements(Root(document))];
        Assert.NotEmpty(source.Connections);
        Assert.NotEmpty(source.Editables);
        Assert.NotEmpty(elements.OfType<XscnOverride>());
        Assert.Equal(source.Nodes.Select(node => node.Name).Order(StringComparer.Ordinal), elements.Select(NameOf).Order(StringComparer.Ordinal));
        Assert.Equal(source.Connections.Length, elements.Sum(element => element.Connections.Length));
        Assert.Equal(source.Editables.Length, elements.Count(element => element.Editable));
    }

    private static XscnDocument Convert48(TscnDocument source)
    {
        ConversionResult<XscnDocument> result = TscnToXscn.Convert(source, Metadata48, Options);
        Assert.Empty(result.Issues);
        Assert.Equal(XscnDocumentKind.Scene, result.Document.Kind);
        return result.Document;
    }

    private static IEnumerable<XscnNodeElement> Elements(XscnNodeElement element) => [element, .. element.Children.SelectMany(Elements)];

    private static string NameOf(XscnNodeElement element) =>
        element switch
        {
            XscnNode node => node.Name,
            XscnOverride change => change.Path[(change.Path.LastIndexOf('/') + 1)..],
            _ => throw new Xunit.Sdk.XunitException($"{element} is neither a node nor an override"),
        };
}
