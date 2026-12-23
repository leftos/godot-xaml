using System.Collections.Frozen;

namespace GodotXaml.Core.Values;

/// <summary>
/// The names of the properties Godot reads as a NodePath, whose setters turn a String into one (core/variant/variant.cpp,
/// can_convert). A String on any other property is only text.
/// </summary>
public static class GodotNodePathNames
{
    // Every property the engine's metadata types NodePath or Array[NodePath], and two it does not: Polygon2D's bones, an
    // Array whose even items are paths (scene/2d/polygon_2d.cpp), and LightmapGIData's user_data, whose every fourth item is
    // one (scene/3d/lightmap_gi.cpp, 4.8 :98-102).
    internal static FrozenSet<string> PlainNames { get; } =
        new[]
        {
            "accessibility_controls_nodes",
            "accessibility_described_by_nodes",
            "accessibility_flow_to_nodes",
            "accessibility_labeled_by_nodes",
            "advance_expression_base_node",
            "anim_player",
            "animation_path",
            "bone2d_node",
            "bone2d_nodepath",
            "bones",
            "enable_node_path",
            "external_skeleton",
            "focus_neighbor_bottom",
            "focus_neighbor_left",
            "focus_neighbor_right",
            "focus_neighbor_top",
            "focus_next",
            "focus_previous",
            "hand_skeleton",
            "menu",
            "node_a",
            "node_b",
            "node_paths",
            "origin_external_node",
            "parent_collision_ignore",
            "path_node",
            "remote_path",
            "root_motion_track",
            "root_node",
            "root_path",
            "skeleton",
            "skeleton_path",
            "spawn_path",
            "sub_emitter",
            "target",
            "target_node",
            "target_nodepath",
            "tip_nodepath",
            "user_data",
            "viewport_path",
            "visibility_parent",
            "wind_source_path",
        }.ToFrozenSet(StringComparer.Ordinal);

    // The names a class lists at run time under a group and an index (settings/0/target_node, joint_data/0/bone2d_node), and
    // SkeletonModification2DTwoBoneIK's two joints. A setter reads the parts it knows and ignores any after them
    // (scene/3d/two_bone_ik_3d.cpp, _set), so the name counts wherever it stands.
    private static readonly FrozenSet<string> ListedNames = new[]
    {
        "target_node",
        "pole_node",
        "reference_node",
        "center_node",
        "path_3d",
        "bone2d_node",
        "spatial_attachment_path",
        "joint_one_bone2d_node",
        "joint_two_bone2d_node",
        "collisions",
        "exclude_collisions",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Whether Godot reads the property's value as a NodePath, or its items as NodePaths.</summary>
    /// <param name="property">The property's Godot name, with any group prefix (<c>settings/0/target_node</c>).</param>
    /// <returns>True for a name Godot reads as a path, on whichever class has it.</returns>
    public static bool Holds(string property)
    {
        ArgumentNullException.ThrowIfNull(property);
        string[] segments = property.Split('/');
        return PlainNames.Contains(property)
            || HoldsStringNames(property)
            || segments.Any(ListedNames.Contains)
            || segments is ["tracks" or "properties", _, "path", ..]
            || IsJointPath(property);
    }

    // SkeletonModification2DPhysicalBones' joint_{n}_nodepath, whose setter reads only the third part between underscores
    // (scene/resources/2d/skeleton/skeleton_modification_2d_physicalbones.cpp, 4.8 :54-61).
    private static bool IsJointPath(string property) => property.Split('_') is ["joint", _, "nodepath", ..];

    /// <summary>
    /// Whether Godot makes NodePaths of the StringNames in the property's value too, not only of its Strings.
    /// </summary>
    /// <param name="property">The property's Godot name.</param>
    /// <returns>
    /// True for GraphEdit's <c>connections</c> alone, whose <c>from_node</c> and <c>to_node</c> it keeps as StringNames and
    /// looks up as paths (scene/gui/graph_edit.cpp, 4.8 :1625-1631).
    /// </returns>
    public static bool HoldsStringNames(string property) => property == "connections";

    /// <summary>Whether a node's property holds paths that start from another node than the one that has the property.</summary>
    /// <param name="property">The property's Godot name.</param>
    /// <returns>True for Polygon2D's <c>bones</c> and AnimationMixer's <c>root_motion_track</c>.</returns>
    public static bool HasOtherBase(string property) => property is "bones" or "root_motion_track";
}
