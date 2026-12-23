using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using ObjectValue = GodotXaml.Core.Values.GodotObject;

namespace GodotXaml.Addon;

/// <summary>
/// Judges every <c>_bundled</c> value a preview's document holds outside the scene's own properties. A PackedScene saved
/// inside another file keeps its nodes there as ints, and a node flagged as an instance placeholder names its scene by a
/// plain String among the <c>variants</c>, which the editor's instantiation loads as written, scripts included: the strip
/// redirects references, and that String is not one. So a value that names a placeholder is refused, and so is one that is
/// not in the saver's shape, since what it loads is then not known; any other built-in scene previews.
/// </summary>
/// <remarks>
/// The node layout is SceneState::set_bundled_scene's (scene/resources/packed_scene.cpp, 4.7.2 :1656-1790, 4.8 :1734), the
/// same in both: <c>version</c> changes only how connections are read. The placeholder's load is in
/// SceneState::instantiate (4.7.2 :241-244, 4.8 :312-315).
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

    // The scene's own _bundled is not among them, nor is a node's instance= value: any there is refused whatever it holds
    // (XscnPreviewInstances).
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

    // Only the types the saver writes are read. Godot converts others (a float count, an Array of nodes), and a value it
    // converts by rules this does not copy could hide a placeholder.
    private static Verdict Judged(GodotValue bundled) =>
        bundled is GodotDictionary { KeyType: null, ValueType: null } dictionary
        && Entry(dictionary, "node_count") is GodotInt { Value: >= 0 and <= int.MaxValue } count
        && Entry(dictionary, "nodes") is GodotPackedInts nodes
            ? JudgedNodes(nodes.Items, count.Value)
            : Verdict.Unreadable;

    // The value under the key, a String or a StringName, which Godot looks up alike. A key the text repeats is already one
    // entry with its last value, the one the stripped text is written with.
    private static GodotValue? Entry(GodotDictionary dictionary, string name) =>
        dictionary
            .Entries.FirstOrDefault(entry =>
                entry.Key switch
                {
                    GodotString key => string.Equals(key.Value, name, StringComparison.Ordinal),
                    GodotStringName key => string.Equals(key.Value, name, StringComparison.Ordinal),
                    _ => false,
                }
            )
            ?.Value;

    // Each node is parent, owner, type, name, instance, a property count with two ints per property, and a group count with
    // one int per group. Ints after the last node are ones Godot never reads.
    private static Verdict JudgedNodes(ImmutableArray<int> nodes, long count)
    {
        const int instanceOffset = 4;
        const int propertiesOffset = 5;
        long start = 0;
        for (long node = 0; node < count; node++)
        {
            if (
                CountAt(nodes, start + propertiesOffset) is not { } properties
                || CountAt(nodes, start + propertiesOffset + 1 + (2 * properties)) is not { } groups
            )
            {
                return Verdict.Unreadable;
            }

            // -1, a node that is no instance, has the flag's bit set too.
            int instance = nodes[(int)start + instanceOffset];
            if (instance >= 0 && (instance & PlaceholderFlag) != 0)
            {
                return Verdict.Placeholder;
            }

            start += propertiesOffset + 2 + (2 * properties) + groups;
        }

        return start <= nodes.Length ? Verdict.Harmless : Verdict.Unreadable;
    }

    // The count at the index, or null when the array ends before it or it is negative.
    private static long? CountAt(ImmutableArray<int> nodes, long index) =>
        index < nodes.Length && nodes[(int)index] is >= 0 and var count ? count : null;
}
