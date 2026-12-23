using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.Addon;

/// <summary>
/// Judges and strips every <c>_bundled</c> value a preview's document holds. A PackedScene saved inside another file
/// keeps its nodes there as ints, and a node flagged as an instance placeholder names its scene by a plain String among
/// the <c>variants</c>, which the editor's instantiation loads as written, scripts included: the strip redirects
/// references, and that String is not one. So a value that names a placeholder is refused, and so is one that is not
/// in the saver's shape, or holds an index Godot reads that names nothing, since what it loads is then not known; any
/// other built-in scene previews, with no connection and no animation that plays, as the strip leaves the document's
/// own nodes.
/// </summary>
/// <remarks>
/// The node layout is SceneState::set_bundled_scene's (scene/resources/packed_scene.cpp, 4.7.2 :1656-1790, 4.8 :1734), the
/// same in both: <c>version</c> changes only how connections are read, and the strip leaves none. The placeholder's load
/// is in SceneState::instantiate (4.7.2 :241-244, 4.8 :312-315).
/// <para>
/// A resource of a class neither Godot nor the bundled metadata knows is not judged. The document was checked first to hold
/// no text Godot reads differently (<see cref="XscnPreviewText"/>), so the type judged here is the type Godot reads, and a
/// class it does not know is no PackedScene to it.
/// </para>
/// </remarks>
internal static class XscnPreviewBundled
{
    private const string PackedSceneClass = "PackedScene";
    private const string BundledProperty = "_bundled";

    // packed_scene.h, FLAG_INSTANCE_IS_PLACEHOLDER.
    private const int PlaceholderFlag = 1 << 30;

    // packed_scene.h, FLAG_ID_IS_PATH: a parent or owner index names a NodePath in node_paths, not a node.
    private const int IdIsPathFlag = 1 << 30;

    // packed_scene.h, FLAG_MASK: the bits of a parent, owner or instance index.
    private const int FlagMask = 0xFFFFFF;

    // packed_scene.h, NAME_MASK (NAME_INDEX_BITS 18): the bits of a node's name index among names.
    private const int NameMask = 0x3FFFF;

    // packed_scene.h, TYPE_INSTANTIATED: the type index of a node that names no class.
    private const int NoType = int.MaxValue;

    // packed_scene.h, FLAG_PROP_NAME_MASK: a property name's index without the flag that its value is a node's path.
    private const int PropertyNameMask = (1 << 30) - 1;

    // packed_scene.h, FLAG_PATH_PROPERTY_IS_NODE: a property name's index carries it when Godot sets the property to the
    // node its value's path names, or to null when there is none (scene/resources/packed_scene.cpp:376-389, :639).
    private const int PathPropertyFlag = 1 << 30;

    private enum Verdict
    {
        Harmless,
        Placeholder,
        Unreadable,
    }

    /// <summary>Why the document cannot be previewed with scripts off, by what its <c>_bundled</c> values load.</summary>
    /// <param name="document">The document, before anything of it is stripped or loaded.</param>
    /// <param name="location">The path that names the document in a message.</param>
    /// <returns>Each distinct message once; none when every value is harmless.</returns>
    internal static IEnumerable<string> Refusals(TscnDocument document, string location) =>
        BundledValues(document)
            .Select(Judged)
            .Distinct()
            .Where(verdict => verdict != Verdict.Harmless)
            .Select(verdict =>
                verdict == Verdict.Placeholder
                    ? $"{location} holds a PackedScene whose _bundled names an instance placeholder, which the preview cannot strip"
                    : $"{location} holds a PackedScene whose _bundled cannot be read, so the preview cannot tell what it loads"
            );

    /// <summary>The node classes the <c>_bundled</c> values of a resource of the class name.</summary>
    /// <param name="type">The resource's class, or null when the text names none.</param>
    /// <param name="properties">The resource's properties.</param>
    /// <returns>
    /// Each node's class, none for a node that names none, and none of a value that cannot be read, since
    /// <see cref="Refusals"/> refuses it.
    /// </returns>
    internal static IEnumerable<string> NodeTypes(string? type, ImmutableArray<TscnProperty> properties) =>
        IsPackedScene(type)
            ? Bundled(properties)
                .Select(Read)
                .OfType<BundledScene>()
                .Where(scene => scene.Complete)
                .SelectMany(scene => scene.Nodes.Where(node => node.Type != NoType).Select(node => scene.Name(node.Type)))
                .OfType<string>()
            : [];

    /// <summary>
    /// The names of the nodes in every <c>_bundled</c> of the document. The node at index 0 leaves out an empty name, which
    /// <c>PackedScene.pack</c> with <c>ResourceSaver.save</c> writes for a root that was never named.
    /// </summary>
    /// <param name="document">The document, before anything of it is stripped or loaded.</param>
    /// <returns>Each node's name, none of a value that cannot be read, since <see cref="Refusals"/> refuses it.</returns>
    internal static IEnumerable<string> NodeNames(TscnDocument document) =>
        BundledValues(document)
            .Select(Read)
            .OfType<BundledScene>()
            .Where(scene => scene.Complete)
            .SelectMany(scene => scene.Nodes.Select((node, index) => NameOf(scene, node, index)))
            .OfType<string>();

    /// <summary>The properties of each node the <c>_bundled</c> values of a resource of the class hold.</summary>
    /// <param name="type">The resource's class, or null when the text names none.</param>
    /// <param name="properties">The resource's properties.</param>
    /// <returns>
    /// Each property's node by its index in its scene, its name and its value; none of a property whose name or value names
    /// nothing, or of a value that cannot be read, since <see cref="Refusals"/> refuses both.
    /// </returns>
    internal static IEnumerable<(int Node, string Name, GodotValue Value)> NodeProperties(string? type, ImmutableArray<TscnProperty> properties) =>
        IsPackedScene(type) ? Bundled(properties).Select(Read).OfType<BundledScene>().SelectMany(PropertiesOf) : [];

    private static IEnumerable<(int Node, string Name, GodotValue Value)> PropertiesOf(BundledScene scene) =>
        from entry in scene.Nodes.Select((node, index) => (Node: node, Index: index))
        from property in entry.Node.Properties
        let name = scene.Name(property.Name & PropertyNameMask)
        let value = scene.Variant(property.Value)
        where name is not null && value is not null
        select (entry.Index, name, value);

    // The root's empty name is allowed: nothing makes a path through it.
    private static string? NameOf(BundledScene scene, BundledNode node, int index)
    {
        string? name = scene.Name(node.Name & NameMask);
        return index == 0 && name is "" ? null : name;
    }

    // A scene has no _bundled of its own: TscnReader refuses its [resource] section, and this judging relies on that.
    private static IEnumerable<GodotValue> BundledValues(TscnDocument document)
    {
        IEnumerable<GodotValue> ofResource = IsPackedScene(document.Header.Type) ? Bundled(document.ResourceProperties) : [];
        IEnumerable<GodotValue> ofSubResources = document
            .SubResources.Where(sub => IsPackedScene(sub.Type))
            .SelectMany(sub => Bundled(sub.Properties));
        return ofResource.Concat(ofSubResources);
    }

    private static IEnumerable<GodotValue> Bundled(ImmutableArray<TscnProperty> properties) =>
        properties.Where(property => IsBundled(property.Name)).Select(property => property.Value);

    // A GDExtension class can inherit PackedScene, and instances its nodes the same way.
    private static bool IsPackedScene(string? type) => type is not null && XscnPreviewReferences.Inherits(type, PackedSceneClass) == true;

    /// <summary>Whether a resource's property is the <c>_bundled</c> of a PackedScene, whose values belong to its nodes.</summary>
    /// <param name="type">The resource's class, or null when the text names none.</param>
    /// <param name="name">The property's name.</param>
    /// <returns>True for a value <see cref="Stilled(string?, ImmutableArray{TscnProperty})"/> strips node by node.</returns>
    internal static bool HoldsNodes(string? type, string name) => IsBundled(name) && IsPackedScene(type);

    private static bool IsBundled(string name) => string.Equals(name, BundledProperty, StringComparison.Ordinal);

    /// <summary>The properties of a resource of the class, each <c>_bundled</c> of a PackedScene stripped of what runs.</summary>
    /// <param name="type">The resource's class, or null when the text names none.</param>
    /// <param name="properties">The properties.</param>
    /// <returns>The properties, a value that cannot be read left as it is, since its document is refused.</returns>
    internal static ImmutableArray<TscnProperty> Stilled(string? type, ImmutableArray<TscnProperty> properties) =>
        IsPackedScene(type)
            ?
            [
                .. WithLastBundled(properties)
                    .Select(property => IsBundled(property.Name) ? property with { Value = Stilled(property.Value) } : property),
            ]
            : properties;

    // The properties with no _bundled but the last. Godot sets each in turn, and SceneState::set_bundled_scene keeps what an
    // earlier one gave where a later one says nothing (its base_scene, its names), which reading the last alone would miss.
    private static IEnumerable<TscnProperty> WithLastBundled(ImmutableArray<TscnProperty> properties)
    {
        int last = properties.ToList().FindLastIndex(property => IsBundled(property.Name));
        return properties.Where((property, index) => index == last || !IsBundled(property.Name));
    }

    // The _bundled with no connection, no node that plays an animation, no node id, so Godot's recovery of a node whose
    // parent vanished cannot walk to a null parent (scene/resources/packed_scene.cpp:286-298), no property that acts on the
    // editor, keeps a node processing or moves it (XscnPreviewReach), no path that leaves the scene from the node that has it
    // (XscnPreviewPaths), and each node that may be a RichTextLabel written translation Disabled first, as the document's own
    // nodes are.
    private static GodotValue Stilled(GodotValue bundled)
    {
        if (Read(bundled) is not { Complete: true } scene)
        {
            return bundled;
        }

        ImmutableArray<int>.Builder nodes = ImmutableArray.CreateBuilder<int>();
        var names = scene.Names.ToBuilder();
        var variants = scene.Variants.ToBuilder();
        var appends = new Appends(names, variants);
        var paths = new ScenePaths(scene, appends);
        for (int index = 0; index < scene.Nodes.Length; index++)
        {
            List<NodeProperty> kept = StilledProperties(scene, index, appends);
            int depth = XscnPreviewPaths.DepthOf(isRoot: index == 0);
            AddNode(nodes, scene.Nodes[index], [.. kept.Select(property => paths.Within(property, depth))]);
        }

        return With(
            scene.Dictionary,
            key =>
                key switch
                {
                    "names" => new GodotPackedStrings(names.ToImmutable()),
                    "variants" => new GodotArray(variants.ToImmutable(), elementType: null),
                    "nodes" => new GodotPackedInts(nodes.ToImmutable()),
                    "conn_count" => new GodotInt(0),
                    "conns" => new GodotPackedInts([]),
                    "node_ids" => new GodotPackedInts([]),
                    _ => null,
                }
        );
    }

    // The node's properties after the strip: the animation stopped, then the safe values of XscnPreviewReach, and translation
    // Disabled first when the node may be a RichTextLabel.
    private static List<NodeProperty> StilledProperties(BundledScene scene, int index, Appends appends)
    {
        BundledNode node = scene.Nodes[index];
        XscnPreviewScene.Playback playback = PlaybackOf(scene, index);
        string? type = TypeOf(scene, index);
        bool instanced = Instanced(scene, index);
        List<NodeProperty> kept =
        [
            .. node.Properties.Where(property =>
            {
                string? name = scene.Name(property.Name & PropertyNameMask);
                // A flagged property becomes a node, or null when none is found, whatever its variant names, so it is judged
                // as no value, as a name in node_paths is.
                GodotValue? value = (property.Name & PathPropertyFlag) != 0 ? null : scene.Variant(property.Value);
                return XscnPreviewScene.Keeps(playback, name, value)
                    && XscnPreviewScene.KeepsTranslation(type, instanced, name, value)
                    && XscnPreviewReach.KeepsOnNode(type, instanced, name);
            }),
        ];
        if (playback == XscnPreviewScene.Playback.Stopped)
        {
            kept.Add(appends.Of(XscnPreviewScene.ActiveProperty, new GodotBool(false)));
        }

        kept.AddRange(XscnPreviewReach.SafeValuesOf(type).Select(safe => appends.Of(safe.Name, safe.Value)));

        if (LabelOf(scene, index))
        {
            kept.Insert(0, appends.Of(XscnPreviewScene.AutoTranslateProperty, new GodotInt(XscnPreviewScene.DisabledAutoTranslateMode)));
        }

        return kept;
    }

    // Empties the paths that leave the scene. Nodes share a variant, and a path in it may leave from the root and not from
    // another node, so an emptied value is a new variant. Each variant is judged once for the root and once for the other
    // nodes, for each way a property name reads it, however many nodes have it.
    private sealed class ScenePaths(BundledScene scene, Appends appends)
    {
        private readonly Dictionary<int, XscnPreviewPaths.Reading> readings = [];
        private readonly Dictionary<(int Variant, XscnPreviewPaths.Reading Reading, int Depth), int> judged = [];

        // The property as a node whose paths are judged from the depth keeps it. One Godot sets to the node its path names
        // stays, since Godot looks that node up while the built root has no parent; so does one whose value the strip
        // appended.
        internal NodeProperty Within(NodeProperty property, int depth)
        {
            if (
                (property.Name & PathPropertyFlag) != 0
                || scene.Name(property.Name) is not { } name
                || scene.Variant(property.Value) is not { } value
            )
            {
                return property;
            }

            XscnPreviewPaths.Reading reading = Known(readings, property.Name, () => XscnPreviewPaths.Reading.Of(name));
            int from = reading.DepthFrom(depth);
            return property with { Value = Known(judged, (property.Value, reading, from), () => VariantOf(property.Value, value, reading, from)) };
        }

        // The variant's own index when no path in its value leaves, else that of a new variant with those paths emptied.
        private int VariantOf(int variant, GodotValue value, XscnPreviewPaths.Reading reading, int depth)
        {
            GodotValue emptied = XscnPreviewPaths.Emptied(value, reading, depth);
            return ReferenceEquals(emptied, value) ? variant : appends.Of(emptied);
        }

        private static TValue Known<TKey, TValue>(Dictionary<TKey, TValue> known, TKey key, Func<TValue> find)
            where TKey : notnull
        {
            if (!known.TryGetValue(key, out TValue? value))
            {
                value = find();
                known.Add(key, value);
            }

            return value;
        }
    }

    // Hands out the indexes of the names and values the strip appends, each added to the scene's lists after the
    // scene's own entries, so no index a node already holds moves. The strip writes one value under each name, added on its
    // first use, and an emptied value, added at each call, under a name the scene has.
    private sealed class Appends(ImmutableArray<string>.Builder names, ImmutableArray<GodotValue>.Builder variants)
    {
        private readonly Dictionary<string, NodeProperty> written = new(StringComparer.Ordinal);

        internal int Of(GodotValue value)
        {
            variants.Add(value);
            return variants.Count - 1;
        }

        internal NodeProperty Of(string name, GodotValue value)
        {
            if (!written.TryGetValue(name, out NodeProperty property))
            {
                property = new NodeProperty(names.Count, variants.Count);
                names.Add(name);
                variants.Add(value);
                written.Add(name, property);
            }

            return property;
        }
    }

    // The node's treatment. The first node of a scene that names a base scene is that scene's root, as an instance's is.
    private static XscnPreviewScene.Playback PlaybackOf(BundledScene scene, int index) =>
        XscnPreviewScene.PlaybackOf(TypeOf(scene, index), Instanced(scene, index));

    // Whether the strip writes the Disabled mode on the node.
    private static bool LabelOf(BundledScene scene, int index) => XscnPreviewScene.MayBeLabel(TypeOf(scene, index));

    private static string? TypeOf(BundledScene scene, int index) => scene.Nodes[index].Type == NoType ? null : scene.Name(scene.Nodes[index].Type);

    private static bool Instanced(BundledScene scene, int index) =>
        scene.Nodes[index].Instance >= 0 || (index == 0 && Entry(scene.Dictionary, "base_scene") is not null);

    private static void AddNode(ImmutableArray<int>.Builder nodes, BundledNode node, ImmutableArray<NodeProperty> properties)
    {
        nodes.AddRange(node.Head);
        nodes.Add(properties.Length);
        foreach (NodeProperty property in properties)
        {
            nodes.Add(property.Name);
            nodes.Add(property.Value);
        }

        nodes.Add(node.Groups.Length);
        nodes.AddRange(node.Groups);
    }

    // The dictionary with the value the map gives for each key it knows; a key the dictionary lacks is not added.
    private static GodotDictionary With(GodotDictionary dictionary, Func<string, GodotValue?> valueOf) =>
        new(
            [.. dictionary.Entries.Select(entry => KeyText(entry) is { } key && valueOf(key) is { } value ? entry with { Value = value } : entry)],
            keyType: null,
            valueType: null
        );

    private static Verdict Judged(GodotValue bundled) =>
        Read(bundled) is not { } scene ? Verdict.Unreadable
        : scene.Nodes.Any(node => node.IsPlaceholder) ? Verdict.Placeholder
        : scene.Complete ? Verdict.Harmless
        : Verdict.Unreadable;

    // Only the types the saver writes are read. Godot converts others (a float count, an Array of nodes), and a value it
    // converts by rules this does not copy could hide a placeholder. Without names and variants of those types the nodes
    // are still read, for a placeholder, but not complete.
    private static BundledScene? Read(GodotValue bundled)
    {
        if (
            bundled is not GodotDictionary { KeyType: null, ValueType: null } dictionary
            || Entry(dictionary, "node_count") is not GodotInt { Value: >= 0 and <= int.MaxValue } count
            || Entry(dictionary, "nodes") is not GodotPackedInts packed
        )
        {
            return null;
        }

        ImmutableArray<BundledNode>.Builder nodes = ImmutableArray.CreateBuilder<BundledNode>();
        bool whole = ReadNodes(packed.Items, count.Value, nodes);
        return WithNames(new BundledScene(dictionary, [], [], nodes.ToImmutable()), whole);
    }

    // The scene with its names and variants, complete when its nodes are whole, its keys leave Godot a scene to load, and
    // every index Godot reads names something in its lists. Godot checks property names, property values and groups, a
    // plain parent or owner against the node count, and the root's parent and type, answering with an error and no
    // scene; it reads without a check the name, the type, the instance, base_scene, a parent or owner given as a path,
    // and a parent or owner that is not an earlier node. The strip appends to both lists, which would give an index a
    // meaning it lacks.
    private static BundledScene WithNames(BundledScene scene, bool whole)
    {
        if (
            Entry(scene.Dictionary, "names") is not GodotPackedStrings names
            || Entry(scene.Dictionary, "variants") is not GodotArray { ElementType: null } variants
        )
        {
            return scene;
        }

        BundledScene named = scene with { Names = names.Items, Variants = variants.Items };
        return named with
        {
            Complete = whole && named.KeysHold() && named.Nodes.Select((node, index) => named.Holds(node, index)).All(holds => holds),
        };
    }

    // The value under the key, a String or a StringName, which Godot looks up alike. A key the text repeats is already one
    // entry with its last value, the one the stripped text is written with.
    private static GodotValue? Entry(GodotDictionary dictionary, string name) =>
        dictionary.Entries.FirstOrDefault(entry => string.Equals(KeyText(entry), name, StringComparison.Ordinal))?.Value;

    private static string? KeyText(GodotEntry entry) =>
        entry.Key switch
        {
            GodotString key => key.Value,
            GodotStringName key => key.Value,
            _ => null,
        };

    // Each node is parent, owner, type, name, instance, a property count with two ints per property, and a group count with
    // one int per group. Ints after the last node are ones Godot never reads. False when the array ends inside a node; the
    // nodes before the end are still added, the last with the groups there are.
    private static bool ReadNodes(ImmutableArray<int> ints, long count, ImmutableArray<BundledNode>.Builder nodes)
    {
        long start = 0;
        for (long node = 0; node < count; node++)
        {
            long propertiesAt = start + BundledNode.HeadLength;
            if (CountAt(ints, propertiesAt) is not { } properties || CountAt(ints, propertiesAt + 1 + (2 * properties)) is not { } groups)
            {
                return false;
            }

            int first = (int)propertiesAt + 1;
            int groupsAt = first + (2 * (int)properties) + 1;
            nodes.Add(
                new BundledNode(
                    ints.Slice((int)start, BundledNode.HeadLength),
                    [.. Enumerable.Range(0, (int)properties).Select(at => new NodeProperty(ints[first + (2 * at)], ints[first + (2 * at) + 1]))],
                    ints.Slice(groupsAt, (int)Math.Min(groups, ints.Length - groupsAt))
                )
            );
            start = groupsAt + groups;
        }

        return start <= ints.Length;
    }

    // The count at the index, or null when the array ends before it or it is negative.
    private static long? CountAt(ImmutableArray<int> nodes, long index) =>
        index < nodes.Length && nodes[(int)index] is >= 0 and var count ? count : null;

    // A property's name and value, by their indexes among the scene's names and variants.
    private readonly record struct NodeProperty(int Name, int Value);

    // One node of the nodes array; its head is parent, owner, type, name and instance.
    private sealed record BundledNode(ImmutableArray<int> Head, ImmutableArray<NodeProperty> Properties, ImmutableArray<int> Groups)
    {
        public const int HeadLength = 5;

        public int Parent => Head[0];

        public int Owner => Head[1];

        public int Type => Head[2];

        public int Name => Head[3];

        public int Instance => Head[4];

        // -1, a node that is no instance, has the flag's bit set too.
        public bool IsPlaceholder => Instance >= 0 && (Instance & PlaceholderFlag) != 0;
    }

    // A _bundled as Godot reads it, but for its connections; complete when its keys leave Godot a scene to load and every
    // index Godot reads names something in its lists.
    private sealed record BundledScene(
        GodotDictionary Dictionary,
        ImmutableArray<string> Names,
        ImmutableArray<GodotValue> Variants,
        ImmutableArray<BundledNode> Nodes
    )
    {
        public bool Complete { get; init; }

        // The scene's own keys: a node to instantiate, the connection keys, a version Godot reads, node_paths Godot can
        // read as a path list, and a base_scene among the variants when it names one.
        public bool KeysHold() =>
            Nodes.Length >= 1
            && Entry(Dictionary, "conn_count") is not null
            && Entry(Dictionary, "conns") is not null
            && VersionHolds()
            && NodePathsHold()
            && BaseSceneHolds();

        // Whether the node at its position names a class, a name and a group among the lists, an instance among the
        // variants, its properties, and where Godot looks its parent and owner up.
        public bool Holds(BundledNode node, int position) =>
            NodeHolds(node) && ReferenceHolds(node, position) && InstanceHolds(node) && PropertiesHold(node);

        // A node's class, name and each of its groups name something in names. The name int's high bits hold the child
        // index, so only the low NAME_MASK bits are the index, and the int may be negative.
        private bool NodeHolds(BundledNode node) =>
            (node.Type == NoType || Name(node.Type) is not null)
            && Name(node.Name & NameMask) is not null
            && node.Groups.All(group => Name(group) is not null);

        // A node's parent and owner name where Godot looks them up: the root has neither, and a child's parent is an
        // earlier node or a path, its owner none, an earlier node or a path.
        private bool ReferenceHolds(BundledNode node, int position) => position == 0 ? RootHolds(node) : ChildHolds(node, position);

        private bool RootHolds(BundledNode node) =>
            node.Parent == -1 && node.Owner == -1 && (node.Type != NoType || Entry(Dictionary, "base_scene") is not null);

        private bool ChildHolds(BundledNode node, int position) =>
            (Earlier(node.Parent, position) || PathHolds(node.Parent))
            && (node.Owner == -1 || Earlier(node.Owner, position) || PathHolds(node.Owner));

        // Whether a reference names an earlier node, the only nodes already made when Godot resolves it.
        private static bool Earlier(int reference, int position) => reference >= 0 && reference < position;

        // A path reference is non-negative, carries FLAG_ID_IS_PATH with no other flag bit, and indexes node_paths.
        private bool PathHolds(int reference) =>
            reference >= 0
            && (reference & IdIsPathFlag) != 0
            && (reference & ~(IdIsPathFlag | FlagMask)) == 0
            && (reference & FlagMask) < NodePathCount;

        // How many node_paths entries a path reference can index: none when node_paths is absent or not an untyped Array.
        private int NodePathCount => Entry(Dictionary, "node_paths") is GodotArray { ElementType: null } paths ? paths.Items.Length : 0;

        // Version absent, or 1 to the version Godot reads: a newer one leaves set_bundled_scene with no state.
        private bool VersionHolds() =>
            Entry(Dictionary, "version") switch
            {
                null => true,
                GodotInt { Value: >= 1 and <= 3 } => true,
                _ => false,
            };

        // node_paths absent, or an untyped Array: Godot reads a typed Array too, but the saver writes only untyped ones.
        private bool NodePathsHold() => Entry(Dictionary, "node_paths") is null or GodotArray { ElementType: null };

        // base_scene absent, or a 64-bit int over a variant holding an External scene: Godot truncates it before it
        // reads the variant, and reads the variant without a check.
        private bool BaseSceneHolds() =>
            Entry(Dictionary, "base_scene") switch
            {
                null => true,
                GodotInt { Value: var index } => index >= 0
                    && index < Variants.Length
                    && Variants[(int)index] is GodotResourceRef { Kind: GodotRefKind.External },
                _ => false,
            };

        // An instance is none, or an External scene among the variants, below FLAG_MASK and within the variants.
        private bool InstanceHolds(BundledNode node) =>
            node.Instance == -1
            || (
                node.Instance >= 0
                && node.Instance <= FlagMask
                && node.Instance < Variants.Length
                && Variants[node.Instance] is GodotResourceRef { Kind: GodotRefKind.External }
            );

        // A property's name index is not negative, and its name and value are in names and variants: the three things
        // Godot checks a property against, with the sign the name int can carry.
        private bool PropertiesHold(BundledNode node) =>
            node.Properties.All(property =>
                property.Name >= 0 && Name(property.Name & PropertyNameMask) is not null && Variant(property.Value) is not null
            );

        public string? Name(int index) => index >= 0 && index < Names.Length ? Names[index] : null;

        public GodotValue? Variant(int index) => index >= 0 && index < Variants.Length ? Variants[index] : null;
    }
}
