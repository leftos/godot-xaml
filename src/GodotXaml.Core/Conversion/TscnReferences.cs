using System.Collections.Immutable;
using System.Globalization;
using System.Xml;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Conversion;

/// <summary>
/// What a .tscn or .tres refers to and how often: its sections by id, which ext_resources are used, how each
/// sub_resource is referenced, which go inline and which into <c>x:Resources</c>, and each entry's key.
/// </summary>
internal sealed class TscnReferences
{
    private readonly Dictionary<string, TscnExtResource> extById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TscnSubResource> subById = new(StringComparer.Ordinal);
    private readonly List<TscnExtResource> extResources = [];
    private readonly List<TscnSubResource> subResources = [];
    private readonly HashSet<string> usedExt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Use> uses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> edges = new(StringComparer.Ordinal);
    private readonly HashSet<string> onCycle = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> keys = new(StringComparer.Ordinal);
    private readonly HashSet<string> keptPrevious = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> inlinePrevious = new(StringComparer.Ordinal);
    private readonly List<ConversionIssue> issues;
    private readonly CanInline canInline;

    private TscnReferences(List<ConversionIssue> issues, CanInline canInline)
    {
        this.issues = issues;
        this.canInline = canInline;
    }

    /// <summary>Whether a property element can hold a resource set on a property.</summary>
    /// <param name="ownerClass">The owning section's class; null for a node with no type, an instance or an override.</param>
    /// <param name="godotName">The property's Godot name.</param>
    /// <param name="repeated">Whether the section sets the name more than once.</param>
    public delegate bool CanInline(string? ownerClass, string godotName, bool repeated);

    /// <summary>The ext_resources something refers to, in file order.</summary>
    public IEnumerable<TscnExtResource> UsedExtResources => extResources.Where(ext => usedExt.Contains(ext.Id));

    /// <summary>The sub_resources that go into <c>x:Resources</c>, in file order.</summary>
    public IEnumerable<TscnSubResource> KeyedSubResources => subResources.Where(sub => !IsInline(sub.Id));

    /// <summary>
    /// Reads a document's references, adding an issue for each id that names no section, each section with a repeated
    /// id, each unused section and each sub_resource on a cycle.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="issues">Where issues go.</param>
    /// <param name="canInline">
    /// Whether a property element can hold a resource set on a property. A bare reference on a property that cannot is
    /// counted as one inside value text, so its sub_resource goes into <c>x:Resources</c>.
    /// </param>
    /// <param name="previous">
    /// The document the conversion replaces, whose <c>x:Resources</c> keys the sub_resources that match its entries keep.
    /// </param>
    /// <returns>The references.</returns>
    public static TscnReferences Analyze(TscnDocument document, List<ConversionIssue> issues, CanInline canInline, PreviousEntries previous)
    {
        var references = new TscnReferences(issues, canInline);
        references.Index(document);
        references.Count(document);
        references.ReportUnused();
        references.FindCycles();
        references.ChooseKeys(document, previous);
        return references;
    }

    /// <summary>The ext_resource with an id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The section, or null when none has the id.</returns>
    public TscnExtResource? Ext(string id) => extById.GetValueOrDefault(id);

    /// <summary>The sub_resource with an id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The section, or null when none has the id.</returns>
    public TscnSubResource? Sub(string id) => subById.GetValueOrDefault(id);

    /// <summary>
    /// Whether a sub_resource is written inline: referenced exactly once, as a bare property value, and not on a cycle
    /// (DECISIONS.md, "Shared sub-resources live in an x:Resources table").
    /// </summary>
    /// <param name="id">The sub_resource's id.</param>
    /// <returns>Whether it is.</returns>
    public bool IsInline(string id) => uses.TryGetValue(id, out Use? use) && use.Count == 1 && !use.InText && !onCycle.Contains(id);

    /// <summary>The <c>x:Key</c> of a sub_resource that goes into <c>x:Resources</c>.</summary>
    /// <param name="id">The sub_resource's id.</param>
    /// <returns>The key.</returns>
    public string KeyOf(string id) => keys[id];

    /// <summary>
    /// The keys the previous document's <c>x:Resources</c> entries gave the sub_resources that matched them, which are the
    /// only keys an entry this conversion makes shares its comments with.
    /// </summary>
    public IReadOnlySet<string> KeptPreviousKeys => keptPrevious;

    /// <summary>
    /// The key of the previous document's <c>x:Resources</c> entry each inline sub_resource pairs with by id, by the
    /// sub_resource's id: the entry that went in place.
    /// </summary>
    public IReadOnlyDictionary<string, string> InlinePreviousKeys => inlinePrevious;

    private void Index(TscnDocument document)
    {
        foreach (TscnExtResource ext in document.ExtResources)
        {
            AddSection(extById, extResources, ext, ext.Id, $"[ext_resource id=\"{ext.Id}\"]");
        }

        foreach (TscnSubResource sub in document.SubResources)
        {
            if (AddSection(subById, subResources, sub, sub.Id, $"[sub_resource id=\"{sub.Id}\"]"))
            {
                uses[sub.Id] = new Use();
                edges[sub.Id] = [];
            }
        }
    }

    private bool AddSection<T>(Dictionary<string, T> byId, List<T> sections, T section, string id, string location)
    {
        if (byId.TryAdd(id, section))
        {
            sections.Add(section);
            return true;
        }

        Report(
            ConversionCodes.DuplicateId,
            ConversionSeverity.Error,
            $"An earlier section already has the id '{id}'; this one is not converted.",
            location
        );
        return false;
    }

    private void Count(TscnDocument document)
    {
        foreach (TscnSubResource sub in subResources)
        {
            string location = $"[sub_resource id=\"{sub.Id}\"]";
            CountProperties(sub.Properties, sub.Type, sub.Id, location);
        }

        CountProperties(document.ResourceProperties, document.Header.Type, null, "[resource]");
        CountScene(document);
    }

    // The scene's node instances, node properties and connection binds.
    private void CountScene(TscnDocument document)
    {
        foreach (TscnNode node in document.Nodes)
        {
            string location = $"[node name=\"{node.Name}\"]";
            if (node.Instance is { } instance)
            {
                ValueReferences.Visit(instance, reference => Note(reference, null, false, location));
            }

            CountProperties(node.Properties, node.Type, null, location);
        }

        foreach (TscnConnection connection in document.Connections)
        {
            string location = $"[connection signal=\"{connection.Signal}\" from=\"{connection.From}\"]";
            foreach (GodotValue bind in connection.Binds)
            {
                ValueReferences.Visit(bind, reference => Note(reference, null, false, location));
            }
        }
    }

    private void CountProperties(ImmutableArray<TscnProperty> properties, string? ownerClass, string? from, string location)
    {
        HashSet<string> repeated = XscnThemeLayout.RepeatedNames(properties.Select(property => property.Name));
        foreach (TscnProperty property in properties)
        {
            bool bare = property.Value is GodotResourceRef && canInline(ownerClass, property.Name, repeated.Contains(property.Name));
            ValueReferences.Visit(property.Value, reference => Note(reference, from, bare, location));
        }
    }

    // One reference: an ExtResource marks its section used, a SubResource counts a use of its section and, from inside
    // another sub_resource, an edge of the reference graph.
    private void Note(GodotValue reference, string? from, bool bare, string location)
    {
        if (reference is not GodotResourceRef { Id: var id } resourceRef)
        {
            return;
        }

        if (resourceRef.Kind == GodotRefKind.External)
        {
            NoteExt(id, location);
            return;
        }

        if (!uses.TryGetValue(id, out Use? use))
        {
            Report(ConversionCodes.UnknownSubResourceId, ConversionSeverity.Error, $"SubResource(\"{id}\") names no [sub_resource].", location);
            return;
        }

        use.Count++;
        use.InText |= !bare;
        if (from is not null)
        {
            edges[from].Add(id);
        }
    }

    private void NoteExt(string id, string location)
    {
        if (extById.ContainsKey(id))
        {
            usedExt.Add(id);
        }
        else
        {
            Report(ConversionCodes.UnknownExtResourceId, ConversionSeverity.Error, $"ExtResource(\"{id}\") names no [ext_resource].", location);
        }
    }

    private void ReportUnused()
    {
        foreach (TscnExtResource ext in extResources.Where(ext => !usedExt.Contains(ext.Id)))
        {
            string message = $"Nothing refers to the ext_resource '{ext.Path}'; it is dropped.";
            Report(ConversionCodes.UnusedExtResource, ConversionSeverity.Warning, message, $"[ext_resource id=\"{ext.Id}\"]");
        }

        foreach (TscnSubResource sub in subResources.Where(sub => uses[sub.Id].Count == 0))
        {
            string message = "Nothing refers to this sub_resource; it is kept as an x:Resources entry.";
            Report(ConversionCodes.UnusedSubResource, ConversionSeverity.Warning, message, $"[sub_resource id=\"{sub.Id}\"]");
        }
    }

    private void FindCycles()
    {
        foreach (TscnSubResource sub in subResources.Where(sub => Reaches(sub.Id, sub.Id)))
        {
            onCycle.Add(sub.Id);
            string message = "This sub_resource refers back to itself through others, which Godot cannot load; it is kept as an x:Resources entry.";
            Report(ConversionCodes.SubResourceCycle, ConversionSeverity.Error, message, $"[sub_resource id=\"{sub.Id}\"]");
        }
    }

    private bool Reaches(string from, string target)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> pending = new(edges[from]);
        while (pending.TryPop(out string? id))
        {
            if (id == target)
            {
                return true;
            }

            if (seen.Add(id))
            {
                edges[id].ForEach(pending.Push);
            }
        }

        return false;
    }

    // The previous document's key first, for a sub_resource that pairs with one of its entries by id, so an edited entry
    // keeps it and a value-equal duplicate gets a new key; then for the rest the key of an entry that matches by name or
    // properties, never one whose resource went inline, which dropped it: by its id, or by the Theme item it is on. Then the
    // owner's ruling: the resource_name when it is an XML name without a dot no earlier entry took, else the type and a
    // counter per type, skipping keys already taken; names are given out first so a counter never takes a later entry's name.
    private void ChooseKeys(TscnDocument document, PreviousEntries previous)
    {
        List<TscnSubResource> keyed = [.. KeyedSubResources];
        HashSet<string> taken = new(StringComparer.Ordinal);
        PairByPreviousId(keyed, previous, taken);
        PairInlineByPreviousId(previous);
        HashSet<string> dropped = new(inlinePrevious.Values.Concat(KeysOfThemeItems(document, previous)), StringComparer.Ordinal);

        foreach (TscnSubResource sub in keyed.Where(sub => !keys.ContainsKey(sub.Id)))
        {
            KeepPreviousKey(sub, previous.Document, taken, dropped);
        }

        foreach (TscnSubResource sub in keyed.Where(sub => !keys.ContainsKey(sub.Id)))
        {
            if (ResourceName(sub) is { } name && IsKeyName(name) && taken.Add(name))
            {
                keys[sub.Id] = name;
            }
        }

        Dictionary<string, int> counters = new(StringComparer.Ordinal);
        foreach (TscnSubResource sub in keyed.Where(sub => !keys.ContainsKey(sub.Id)))
        {
            keys[sub.Id] = NextKey(sub.Type, counters, taken);
        }
    }

    // The key of the entry whose id a loaded sub_resource keeps through a save, so an edited entry keeps it and a
    // value-equal duplicate gets a new one. Only the save's own sub_resources pair, when the host says which they are: one
    // from another file can carry an entry's id.
    private void PairByPreviousId(List<TscnSubResource> keyed, PreviousEntries previous, HashSet<string> taken)
    {
        foreach (TscnSubResource sub in keyed)
        {
            if (PreviousKeys.KeyById(sub, previous.ById, previous.Owned) is { } key && taken.Add(key))
            {
                keptPrevious.Add(key);
                keys[sub.Id] = key;
            }
        }
    }

    // The entries whose resource is inline now, so no other sub_resource takes their keys.
    private void PairInlineByPreviousId(PreviousEntries previous)
    {
        foreach (TscnSubResource sub in subResources.Where(sub => IsInline(sub.Id)))
        {
            if (PreviousKeys.KeyById(sub, previous.ById, previous.Owned) is { } key)
            {
                inlinePrevious[sub.Id] = key;
            }
        }
    }

    // The keys of the entries the root Theme's items named before each held a resource in place that no id pairs. The comment
    // carry gives those resources the entries' comments by the same item, so an equal shared one must not take them first.
    private IEnumerable<string> KeysOfThemeItems(TscnDocument document, PreviousEntries previous)
    {
        foreach (TscnProperty property in document.ResourceProperties)
        {
            if (
                property.Value is GodotResourceRef { Kind: GodotRefKind.Sub, Id: var id }
                && Sub(id) is { } sub
                && IsInline(id)
                && !inlinePrevious.ContainsKey(id)
                && PreviousKeys.KeyByItem(sub, property.Name, previous.ByThemeItem) is { } key
            )
            {
                yield return key;
            }
        }
    }

    // The key of the previous document's first matching entry that no earlier sub_resource took and that no inline
    // resource dropped.
    private void KeepPreviousKey(TscnSubResource sub, XscnDocument? previous, HashSet<string> taken, HashSet<string> dropped)
    {
        foreach (string key in PreviousKeys.Keys(sub, previous, id => Ext(id)?.Path))
        {
            if (!dropped.Contains(key) && taken.Add(key))
            {
                keptPrevious.Add(key);
                keys[sub.Id] = key;
                return;
            }
        }
    }

    internal static string? ResourceName(TscnSubResource sub) =>
        sub.Properties.LastOrDefault(property => property.Name == "resource_name")?.Value is GodotString { Value.Length: > 0 } name
            ? name.Value
            : null;

    // An XML name without a colon, which is also a {Key} the .xscn parser reads, and without a dot, which inside {…} belongs
    // to a reference to a Theme's item.
    private static bool IsKeyName(string name) => XmlConvert.IsStartNCNameChar(name[0]) && name.All(c => c != '.' && XmlConvert.IsNCNameChar(c));

    private static string NextKey(string type, Dictionary<string, int> counters, HashSet<string> taken)
    {
        int counter = counters.GetValueOrDefault(type);
        string key;
        do
        {
            counter++;
            key = type + counter.ToString(CultureInfo.InvariantCulture);
        } while (!taken.Add(key));

        counters[type] = counter;
        return key;
    }

    private void Report(string code, ConversionSeverity severity, string message, string location) =>
        issues.Add(new ConversionIssue(code, severity, message, location));

    private sealed class Use
    {
        public int Count { get; set; }

        public bool InText { get; set; }
    }
}
