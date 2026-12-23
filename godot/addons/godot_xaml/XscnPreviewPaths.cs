using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.Addon;

/// <summary>
/// Empties each NodePath of a preview's document that leads out of the scene file that holds it. Above a preview's root are
/// its viewport and the editor, whose nodes a RemoteTransform2D would move and a ViewportTexture would show. A String counts
/// as a path on a property Godot reads as one (<see cref="GodotNodePathNames"/>). A StringName counts only where Godot looks
/// a node up by one, in a GraphEdit's connections; for any other property Godot makes an empty NodePath of it
/// (core/variant/variant.cpp, can_convert).
/// </summary>
/// <remarks>
/// A path is judged from the least depth its node can have in the built preview (<see cref="DepthOf"/>), not from the depth
/// the text gives it: Godot puts a node whose parent it does not find under the root, and a property can rename a node that a
/// later parent path leads through. So a path that climbs two levels is emptied, even where the text has a node there.
/// </remarks>
internal static class XscnPreviewPaths
{
    /// <summary>
    /// The depth a node's paths are judged from. A file's root is the preview's root or an instance in it, so 0 is always
    /// true for it. Every other node is attached below another node of the preview, whatever renames or moves it, so 1 is.
    /// </summary>
    /// <param name="isRoot">Whether the node is the root of the file or <c>_bundled</c> that holds it.</param>
    /// <returns>0 for the root, 1 for any other node.</returns>
    internal static int DepthOf(bool isRoot) => isRoot ? 0 : 1;

    /// <summary>
    /// Why the document cannot be previewed with scripts off, by the names of its nodes. Godot makes some paths itself:
    /// BoneAttachment3D::_update_external_skeleton_cache (scene/3d/bone_attachment_3d.cpp) stores one from get_path_to, which
    /// puts each node's name in unchecked, so a node named <c>..</c> would make a path that climbs. An empty name on a file's
    /// root is allowed: <c>PackedScene.pack</c> with <c>ResourceSaver.save</c> writes an empty name for a root that was never
    /// named, and nothing makes a path through it.
    /// </summary>
    /// <param name="document">The document, before anything of it is stripped or loaded.</param>
    /// <param name="location">The path that names the document in a message.</param>
    /// <returns>One message for each distinct name that is no name to a path, a <c>_bundled</c>'s nodes included.</returns>
    internal static IEnumerable<string> NameRefusals(TscnDocument document, string location) =>
        document
            .Nodes.Where(node => node.Parent is not null || node.Name.Length > 0)
            .Select(node => node.Name)
            .Concat(XscnPreviewBundled.NodeNames(document))
            .Where(name => !GodotNodePathScope.IsName(name))
            .Distinct(StringComparer.Ordinal)
            .Select(name =>
                $"{location} holds a node named \"{name}\", which Godot reads as a path and not as a name, "
                + $"so the preview cannot tell where its paths lead; {XscnPreviewInstances.AllowScriptsHint}"
            );

    /// <summary>A node's properties with each path that leaves its scene emptied.</summary>
    /// <param name="node">
    /// The node. A property its <c>node_paths</c> names stays: Godot sets it to the node its path finds while the built root
    /// has no parent (SceneState::instantiate), so the path cannot lead out.
    /// </param>
    /// <param name="depth">The depth its paths are judged from (<see cref="DepthOf"/>).</param>
    /// <returns>The properties, in order.</returns>
    internal static ImmutableArray<TscnProperty> OfNode(TscnNode node, int depth)
    {
        var named = new HashSet<string>(node.NodePaths, StringComparer.Ordinal);
        return [.. node.Properties.Select(property => named.Contains(property.Name) ? property : Emptied(property, depth))];
    }

    /// <summary>
    /// A resource's properties with each path that leaves its scene emptied. The text does not say which node such a path
    /// starts from, so it is judged from the root.
    /// </summary>
    /// <param name="type">The resource's class, or null when the text names none.</param>
    /// <param name="properties">The properties.</param>
    /// <returns>The properties, in order; the <c>_bundled</c> of a PackedScene is left to <see cref="XscnPreviewBundled"/>.</returns>
    internal static ImmutableArray<TscnProperty> OfResource(string? type, ImmutableArray<TscnProperty> properties) =>
        [.. properties.Select(property => XscnPreviewBundled.HoldsNodes(type, property.Name) ? property : Emptied(property, depth: 0))];

    /// <summary>How the paths in a value are read and judged, by the name of the property that has it.</summary>
    /// <param name="Strings">Whether a String is a path.</param>
    /// <param name="StringNames">Whether a StringName is a path.</param>
    /// <param name="FromRoot">
    /// Whether the paths start from another node than the one that has the property. The text does not say which, so they are
    /// judged from the root.
    /// </param>
    internal readonly record struct Reading(bool Strings, bool StringNames, bool FromRoot)
    {
        /// <summary>The reading of a property's value.</summary>
        /// <param name="property">The property's Godot name.</param>
        /// <returns>The reading.</returns>
        public static Reading Of(string property) =>
            new(GodotNodePathNames.Holds(property), GodotNodePathNames.HoldsStringNames(property), GodotNodePathNames.HasOtherBase(property));

        /// <summary>The depth the paths are walked from.</summary>
        /// <param name="depth">The depth the paths of the node that has the property are judged from.</param>
        /// <returns>That depth, or the root's.</returns>
        public int DepthFrom(int depth) => FromRoot ? 0 : depth;
    }

    /// <summary>A value with each path that leaves emptied, inside containers too.</summary>
    /// <param name="value">The value.</param>
    /// <param name="reading">How its paths are read.</param>
    /// <param name="depth">The depth its paths are walked from.</param>
    /// <returns>
    /// The value, the same reference when no path in it leaves. A dictionary loses each entry whose key holds such a path,
    /// since two emptied keys would become one.
    /// </returns>
    internal static GodotValue Emptied(GodotValue value, Reading reading, int depth) => Emptied(value, new Judge(depth, reading));

    private static TscnProperty Emptied(TscnProperty property, int depth)
    {
        var reading = Reading.Of(property.Name);
        return property with { Value = Emptied(property.Value, reading, reading.DepthFrom(depth)) };
    }

    private static GodotValue Emptied(GodotValue value, Judge judge) =>
        value switch
        {
            GodotPackedStrings texts => EmptiedStrings(texts, judge),
            GodotArray array => EmptiedArray(array, judge),
            GodotDictionary dictionary => EmptiedDictionary(dictionary, judge),
            _ => PathOf(value, judge.Reading) is { } path && judge.Empties(path) ? EmptyLike(value) : value,
        };

    // The text of the path a value is, or null for one that is none.
    private static string? PathOf(GodotValue value, Reading reading) =>
        value switch
        {
            GodotNodePath path => path.Path,
            GodotString text when reading.Strings => text.Value,
            GodotStringName name when reading.StringNames => name.Value,
            _ => null,
        };

    // The empty path in the type the path was written in.
    private static GodotValue EmptyLike(GodotValue path) =>
        path switch
        {
            GodotString => new GodotString(""),
            GodotStringName => new GodotStringName(""),
            _ => new GodotNodePath(""),
        };

    private static GodotPackedStrings EmptiedStrings(GodotPackedStrings texts, Judge judge) =>
        judge.Reading.Strings && texts.Items.Any(judge.Empties)
            ? new GodotPackedStrings([.. texts.Items.Select(text => judge.Empties(text) ? "" : text)])
            : texts;

    private static GodotArray EmptiedArray(GodotArray array, Judge judge)
    {
        ImmutableArray<GodotValue> items = [.. array.Items.Select(item => Emptied(item, judge))];
        return items.Zip(array.Items).All(pair => ReferenceEquals(pair.First, pair.Second)) ? array : new GodotArray(items, array.ElementType);
    }

    private static GodotDictionary EmptiedDictionary(GodotDictionary dictionary, Judge judge)
    {
        ImmutableArray<GodotEntry> kept = [.. dictionary.Entries.Where(entry => ReferenceEquals(Emptied(entry.Key, judge), entry.Key))];
        ImmutableArray<GodotEntry> entries = [.. kept.Select(entry => entry with { Value = Emptied(entry.Value, judge) })];
        bool same =
            entries.Length == dictionary.Entries.Length
            && entries.Zip(dictionary.Entries).All(pair => ReferenceEquals(pair.First.Value, pair.Second.Value));
        return same ? dictionary : new GodotDictionary(entries, dictionary.KeyType, dictionary.ValueType);
    }

    // The depth a value's paths are walked from, and how they are read.
    private readonly record struct Judge(int Depth, Reading Reading)
    {
        public bool Empties(string path) => GodotNodePathScope.Leaves(path, Depth);
    }
}
