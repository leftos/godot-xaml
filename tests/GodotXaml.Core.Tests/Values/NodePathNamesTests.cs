using GodotXaml.Core.Metadata;
using GodotXaml.Core.Values;

namespace GodotXaml.Core.Tests.Values;

// The property names whose String value Godot turns into a NodePath.
public sealed class NodePathNamesTests
{
    [Fact]
    public void ListsEveryNodePathPropertyOfTheBundledMetadata() =>
        Assert.Equal(
            GodotMetadata
                .BundledVersions.Select(GodotMetadata.LoadBundled)
                .SelectMany(metadata => metadata.Classes)
                .SelectMany(cls => cls.Properties)
                .Where(HoldsPaths)
                .Select(property => property.Name)
                .Append("bones")
                .Append("user_data")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
            GodotNodePathNames.PlainNames.Order(StringComparer.Ordinal)
        );

    [Theory]
    [InlineData("tracks/0/path", true)]
    [InlineData("properties/3/path", true)]
    [InlineData("settings/0/target_node", true)]
    [InlineData("settings/1/collisions/2", true)]
    [InlineData("settings/1/exclude_collisions/0", true)]
    [InlineData("attachments/0/spatial_attachment_path", true)]
    [InlineData("user_data", true)]
    [InlineData("connections", true)]
    [InlineData("joint_0_nodepath", true)]
    [InlineData("joint_0_nodepath_x", true)]
    [InlineData("joint_one_bone2d_node", true)]
    [InlineData("joint_two_bone2d_node", true)]
    [InlineData("settings/0/target_node/x", true)]
    [InlineData("settings/0/pole_node", true)]
    [InlineData("settings/0/reference_node", true)]
    [InlineData("settings/0/center_node", true)]
    [InlineData("settings/0/path_3d", true)]
    [InlineData("nodepath", false)]
    [InlineData("joint_0", false)]
    [InlineData("xjoint_0_nodepath", false)]
    [InlineData("text", false)]
    [InlineData("metadata/remote_path", false)]
    [InlineData("item_0/text", false)]
    [InlineData("path", false)]
    [InlineData("tracks/0/type", false)]
    public void KnowsTheNamesGodotListsAtRunTime(string property, bool holds) => Assert.Equal(holds, GodotNodePathNames.Holds(property));

    [Fact]
    public void KnowsThatTheRootMotionTrackHasAnotherBase() => Assert.True(GodotNodePathNames.HasOtherBase("root_motion_track"));

    [Theory]
    [InlineData("connections", true)]
    [InlineData("remote_path", false)]
    public void KnowsWhichPropertyHoldsStringNamePaths(string property, bool holds) =>
        Assert.Equal(holds, GodotNodePathNames.HoldsStringNames(property));

    // The metadata gives Array[NodePath] as an Array whose hint names the element type.
    private static bool HoldsPaths(GodotPropertyInfo property) => property is { Type: "NodePath" } or { Type: "Array", HintString: "NodePath" };
}
