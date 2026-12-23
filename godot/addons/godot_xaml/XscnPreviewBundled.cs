using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using ObjectValue = GodotXaml.Core.Values.GodotObject;

namespace GodotXaml.Addon;

/// <summary>
/// Judges and strips every <c>_bundled</c> value a preview's document holds. A PackedScene saved inside another file
/// keeps its nodes there as ints, and a node flagged as an instance placeholder names its scene by a plain String among
/// the <c>variants</c>, which the editor's instantiation loads as written, scripts included: the strip redirects
/// references, and that String is not one. So a value that names a placeholder is refused, and so is one that is not in
/// the saver's shape, since what it loads is then not known; any other built-in scene previews, with no connection and no
/// animation that plays, as the strip leaves the document's own nodes.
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

    // packed_scene.h, TYPE_INSTANTIATED: the type index of a node that names no class.
    private const int NoType = int.MaxValue;

    // packed_scene.h, FLAG_PROP_NAME_MASK: a property name's index without the flag that its value is a node's path.
    private const int PropertyNameMask = (1 << 30) - 1;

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

    // A node's instance= value is not among them: any there but an ext_resource is refused whatever it holds
    // (XscnPreviewInstances). A scene has no _bundled of its own: TscnReader refuses its [resource] section, and this
    // judging relies on that.
    private static IEnumerable<GodotValue> BundledValues(TscnDocument document)
    {
        IEnumerable<GodotValue> ofResource = IsPackedScene(document.Header.Type) ? Bundled(document.ResourceProperties) : [];
        IEnumerable<GodotValue> ofSubResources = document
            .SubResources.Where(sub => IsPackedScene(sub.Type))
            .SelectMany(sub => Bundled(sub.Properties));
        return [.. ofResource, .. ofSubResources, .. XscnPreviewText.PropertyAndBindValues(document).SelectMany(InlineBundled)];
    }

    private static IEnumerable<GodotValue> Bundled(ImmutableArray<TscnProperty> properties) =>
        properties.Where(property => IsBundled(property.Name)).Select(property => property.Value);

    // The _bundled of each Object(PackedScene, ...) in the value, at any depth: another's variants included, since a
    // _bundled is walked as any dictionary is.
    private static IEnumerable<GodotValue> InlineBundled(GodotValue value) =>
        value switch
        {
            GodotArray array => array.Items.SelectMany(InlineBundled),
            GodotDictionary dictionary => dictionary.Entries.SelectMany(entry => InlineBundled(entry.Key).Concat(InlineBundled(entry.Value))),
            ObjectValue objectValue => OwnBundled(objectValue).Concat(objectValue.Properties.SelectMany(property => InlineBundled(property.Value))),
            _ => [],
        };

    private static IEnumerable<GodotValue> OwnBundled(ObjectValue value) =>
        IsPackedScene(value.ClassName) ? value.Properties.Where(property => IsBundled(property.Name)).Select(property => property.Value) : [];

    // A GDExtension class can inherit PackedScene, and instances its nodes the same way.
    private static bool IsPackedScene(string? type) => type is not null && XscnPreviewReferences.Inherits(type, PackedSceneClass) == true;

    private static bool IsBundled(string name) => string.Equals(name, BundledProperty, StringComparison.Ordinal);

    /// <summary>The properties of a resource of the class, each <c>_bundled</c> of a PackedScene stripped of what runs.</summary>
    /// <param name="type">The resource's class, or null when the text names none.</param>
    /// <param name="properties">The properties.</param>
    /// <returns>The properties, a value that cannot be read left as it is, since its document is refused.</returns>
    internal static ImmutableArray<TscnProperty> Stilled(string? type, ImmutableArray<TscnProperty> properties) =>
        IsPackedScene(type)
            ?
            [
                .. WithLastBundled(properties, property => property.Name)
                    .Select(property => IsBundled(property.Name) ? property with { Value = Stilled(property.Value) } : property),
            ]
            : properties;

    /// <summary>The <c>Object()</c> value, its <c>_bundled</c> stripped of what runs when it is a PackedScene.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, one that cannot be read left as it is, since its document is refused.</returns>
    internal static ObjectValue Stilled(ObjectValue value) =>
        IsPackedScene(value.ClassName)
            ? new ObjectValue(
                value.ClassName,
                [
                    .. WithLastBundled(value.Properties, property => property.Name)
                        .Select(property => IsBundled(property.Name) ? property with { Value = Stilled(property.Value) } : property),
                ]
            )
            : value;

    // The properties with no _bundled but the last. Godot sets each in turn, and SceneState::set_bundled_scene keeps what an
    // earlier one gave where a later one says nothing (its base_scene, its names), which reading the last alone would miss.
    private static IEnumerable<T> WithLastBundled<T>(ImmutableArray<T> properties, Func<T, string> nameOf)
    {
        int last = properties.Select(nameOf).ToList().FindLastIndex(IsBundled);
        return properties.Where((property, index) => index == last || !IsBundled(nameOf(property)));
    }

    // The _bundled with no connection, and no node that plays an animation.
    private static GodotValue Stilled(GodotValue bundled)
    {
        if (Read(bundled) is not { Complete: true } scene)
        {
            return bundled;
        }

        ImmutableArray<int>.Builder nodes = ImmutableArray.CreateBuilder<int>();
        var active = new NodeProperty(scene.Names.Length, scene.Variants.Length);
        bool stopped = false;
        for (int index = 0; index < scene.Nodes.Length; index++)
        {
            BundledNode node = scene.Nodes[index];
            XscnPreviewScene.Playback playback = PlaybackOf(scene, index);
            IEnumerable<NodeProperty> kept = node.Properties.Where(property =>
                XscnPreviewScene.Keeps(playback, scene.Name(property.Name & PropertyNameMask), scene.Variant(property.Value))
            );
            if (playback == XscnPreviewScene.Playback.Stopped)
            {
                kept = kept.Append(active);
                stopped = true;
            }

            AddNode(nodes, node, [.. kept]);
        }

        // Appended, so no index a node already holds moves.
        ImmutableArray<string> names = stopped ? scene.Names.Add(XscnPreviewScene.ActiveProperty) : scene.Names;
        ImmutableArray<GodotValue> variants = stopped ? scene.Variants.Add(new GodotBool(false)) : scene.Variants;
        return With(
            scene.Dictionary,
            key =>
                key switch
                {
                    "names" => new GodotPackedStrings(names),
                    "variants" => new GodotArray(variants, elementType: null),
                    "nodes" => new GodotPackedInts(nodes.ToImmutable()),
                    "conn_count" => new GodotInt(0),
                    "conns" => new GodotPackedInts([]),
                    _ => null,
                }
        );
    }

    // The node's treatment. The first node of a scene that names a base scene is that scene's root, as an instance's is.
    private static XscnPreviewScene.Playback PlaybackOf(BundledScene scene, int index)
    {
        BundledNode node = scene.Nodes[index];
        bool instanced = node.Instance >= 0 || (index == 0 && Entry(scene.Dictionary, "base_scene") is not null);
        return XscnPreviewScene.PlaybackOf(node.Type == NoType ? null : scene.Name(node.Type), instanced);
    }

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

    // The scene with its names and variants, complete when its nodes are whole and each index the strip reads is one they
    // hold. Godot refuses an index past the end, but the strip appends to both, which would give that index a meaning.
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
        return named with { Complete = whole && named.Nodes.All(named.Holds) };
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

        public int Type => Head[2];

        public int Instance => Head[4];

        // -1, a node that is no instance, has the flag's bit set too.
        public bool IsPlaceholder => Instance >= 0 && (Instance & PlaceholderFlag) != 0;
    }

    // A _bundled as Godot reads it, but for its connections; complete when every part the strip rewrites could be read.
    private sealed record BundledScene(
        GodotDictionary Dictionary,
        ImmutableArray<string> Names,
        ImmutableArray<GodotValue> Variants,
        ImmutableArray<BundledNode> Nodes
    )
    {
        public bool Complete { get; init; }

        // Whether the names and variants hold the node's class and each of its properties.
        public bool Holds(BundledNode node) =>
            (node.Type == NoType || Name(node.Type) is not null)
            && node.Properties.All(property => Name(property.Name & PropertyNameMask) is not null && Variant(property.Value) is not null);

        public string? Name(int index) => index >= 0 && index < Names.Length ? Names[index] : null;

        public GodotValue? Variant(int index) => index >= 0 && index < Variants.Length ? Variants[index] : null;
    }
}
