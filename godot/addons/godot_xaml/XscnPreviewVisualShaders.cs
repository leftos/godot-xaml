using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using GodotXaml.Core.LoadPaths;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using ObjectValue = GodotXaml.Core.Values.GodotObject;

namespace GodotXaml.Addon;

/// <summary>
/// Judges the strings of every visual shader, visual shader group and node of either that a preview's document holds.
/// Godot joins them into one code, replaces port names in it, writes quotes of its own round enum names, and only then
/// strips comments and loads what the code includes, so a path can be split over strings that are each harmless. Each
/// string is held to a form that leaves its place in the code for certain (<see cref="GodotVisualShaderStrings"/>), and
/// anything else is refused.
/// </summary>
/// <remarks>
/// The one text that may include files is a global expression's, whose code has two homes: its own <c>expression</c> and the
/// <c>nodes/…/expression</c> of the shader or group that holds it. Every write of a property is judged, not only the last.
/// It asks Godot about classes alone.
/// </remarks>
internal static class XscnPreviewVisualShaders
{
    private const string ShaderClass = "VisualShader";
    private const string GroupClass = "VisualShaderGroup";
    private const string GraphClass = "ShaderGraph";
    private const string NodeClass = "VisualShaderNode";
    private const string ResizableClass = "VisualShaderNodeResizableBase";
    private const string PortsClass = "VisualShaderNodeGroupBase";
    private const string ExpressionClass = "VisualShaderNodeExpression";
    private const string GlobalExpressionClass = "VisualShaderNodeGlobalExpression";

    private const string NodesPrefix = "nodes/";
    private const string PreviewPrefix = "preview_params/";
    private const string MetadataPrefix = "metadata/";
    private const string ModesPrefix = "modes/";
    private const string StencilModesPrefix = "stencil_modes/";
    private const string Connections = "connections";
    private const string Node = "node";
    private const string Expression = "expression";

    private const string HoldsQuote = "it holds a double quote";
    private const string NotAName = "it is not a plain name";
    private const string NotPorts = "it is not a list of ports as Godot writes one";
    private const string NotAnEnumName = "an enum name in it holds a double quote, a backslash, #, * or a line break";
    private const string NotText = "it is not text";
    private const string HoldsParts = "it holds text or a resource inside a list or dictionary";
    private const string WrittenTwice = "a global expression with a port has its text written twice";
    private const string QuoteOutside = "a double quote stands outside a plain #include line";
    private const string NotAWholePath = "a group's #include must be a whole path";

    // The numbers of a connection: the node and the port it leaves, then the node and the port it enters.
    private const int ConnectionSize = 4;
    private const int TargetOffset = 2;

    // The first Godot whose shaders add a node at a place below 2.
    private static readonly Version LowPlacesVersion = new(4, 8);

    // VisualShader's type_string (modules/visual_shader/visual_shader.cpp).
    private static readonly string[] ShaderFunctions =
    [
        "vertex",
        "fragment",
        "light",
        "start",
        "process",
        "collide",
        "start_custom",
        "process_custom",
        "sky",
        "fog",
        "texture_blit",
    ];

    private static readonly string[] NodeKeys = [Node, "position", "size", "input_ports", "output_ports", Expression];

    // The properties that take text and hold no name: Godot turns any other value into text.
    private static readonly string[] TextProperties = ["title", "description", "properties", "group_name", "resource_name"];

    // Every property that holds a resource: a shader's or group's nodes/…/node (visual_shader.cpp, shader_graph.cpp), group
    // (visual_shader_group.cpp), texture, texture_array and cube_map (vs_nodes/visual_shader_nodes.cpp), mesh
    // (vs_nodes/visual_shader_particle_nodes.cpp) and any object's script; metadata/ is apart.
    private static readonly string[] ResourceProperties = [Node, "group", "texture", "texture_array", "cube_map", "mesh", "script"];

    /// <summary>A path a global expression includes, to be judged as an include of any text is.</summary>
    /// <param name="Place">The section that holds the text.</param>
    /// <param name="Property">The property that holds it.</param>
    /// <param name="Path">The path, as the text has it.</param>
    internal readonly record struct Include(string Place, string Property, string Path);

    /// <summary>What the rule makes of a document.</summary>
    /// <param name="Refusals">Why its visual shaders cannot be previewed, in document order; empty when they can.</param>
    /// <param name="Includes">The paths their global expressions include.</param>
    internal sealed record Findings(IReadOnlyList<string> Refusals, IReadOnlyList<Include> Includes);

    /// <summary>
    /// Whether Godot may make a visual shader, a visual shader group or a node of either from the class the text names. One
    /// neither Godot nor the metadata knows may be any of them.
    /// </summary>
    /// <param name="type">The class, or null when the text names none.</param>
    /// <returns>True for a class the rule covers.</returns>
    internal static bool Covers(string? type) => type is not null && (HoldsShader(type) || HoldsGroup(type) || MayBe(type, NodeClass));

    /// <summary>Judges every string of the document's visual shaders.</summary>
    /// <param name="sections">Every section of the document that has properties.</param>
    /// <returns>The refusals, and the includes that are still to be judged.</returns>
    internal static Findings Of(IReadOnlyList<XscnPreviewStrings.Section> sections)
    {
        List<string> refusals = [];
        List<Include> includes = [];
        Part[] parts = [.. sections.Select(PartOf).OfType<Part>()];
        Dictionary<string, string?> classes = SubResourceClasses(sections);
        var held = new Held(classes, GlobalExpressions(classes, parts));
        foreach (Part part in parts)
        {
            HashSet<Spot> placed = [];
            foreach (TscnProperty property in part.Section.Properties)
            {
                NodeKey? key = KeyOf(property.Name, part.HoldsShader, part.HoldsGroup);
                Judged judged = IsWritten(part, property.Name, key, placed, classes)
                    ? JudgedValue(part, property, key, held)
                    : NotWritten(property.Name);
                if (key is { Name: Node } node)
                {
                    placed.Add(node.Spot);
                }

                if (judged.Refusal is { } refusal)
                {
                    refusals.Add($"{part.Section.Place} has a {refusal}; {XscnPreviewInstances.AllowScriptsHint}");
                }

                includes.AddRange(judged.Includes.Select(path => new Include(part.Section.Place, property.Name, path)));
            }

            refusals.AddRange(RingRefusals(part));
        }

        return new Findings(refusals, includes);
    }

    // Why the connections of each function of the shader, or of the group, that lead back to a node refuse it: Godot writes a
    // node's code by calling itself for every node wired to it (VisualShader::_write_node, visual_shader.cpp; ShaderGraph's,
    // shader_graph.cpp), so a ring overflows the stack. Each write of a function's connections adds to those before it.
    private static IEnumerable<string> RingRefusals(Part part) =>
        part
            .Section.Properties.Select(property => (property.Name, property.Value, Key: KeyOf(property.Name, part.HoldsShader, part.HoldsGroup)))
            .Where(write => write.Key is { Name: Connections })
            .GroupBy(write => write.Name, StringComparer.Ordinal)
            .Where(writes => HasRing([.. writes.SelectMany(write => Wires(write.Value))]))
            .Select(writes =>
                $"{part.Section.Place} has a ring in {writes.Key}, which Godot follows without end; {XscnPreviewInstances.AllowScriptsHint}"
            );

    // The nodes each connection leads from and to. Godot ignores a value of any other size whole.
    private static IEnumerable<(int From, int To)> Wires(GodotValue value) =>
        value is GodotPackedInts { Items: var items } && items.Length % ConnectionSize == 0
            ? Enumerable.Range(0, items.Length / ConnectionSize).Select(i => (items[i * ConnectionSize], items[(i * ConnectionSize) + TargetOffset]))
            : [];

    // Takes away each node nothing leads to, with its connections, until none is left or only rings and what they lead to are.
    private static bool HasRing((int From, int To)[] wires)
    {
        ILookup<int, int> targets = wires.ToLookup(wire => wire.From, wire => wire.To);
        var entering = wires.GroupBy(wire => wire.To).ToDictionary(same => same.Key, same => same.Count());
        var free = new Queue<int>(targets.Select(node => node.Key).Where(node => !entering.ContainsKey(node)));
        int taken = 0;
        while (free.TryDequeue(out int node))
        {
            foreach (int target in targets[node])
            {
                taken++;
                if (--entering[target] == 0)
                {
                    free.Enqueue(target);
                }
            }
        }

        return taken < wires.Length;
    }

    // A section the rule covers. A class neither Godot nor the metadata knows may be any of them.
    private sealed record Part(XscnPreviewStrings.Section Section, bool HoldsShader, bool HoldsGroup)
    {
        // The values written as the node of each place of the shader or group, and the places written with a port.
        internal ILookup<Spot, GodotValue> Nodes { get; } =
            Keyed(Section, HoldsShader, HoldsGroup).Where(write => write.Key.Name == Node).ToLookup(write => write.Key.Spot, write => write.Value);

        internal HashSet<Spot> Ported { get; } =
        [.. Keyed(Section, HoldsShader, HoldsGroup).Where(write => IsPortWrite(write.Key.Name, write.Value)).Select(write => write.Key.Spot)];
    }

    // A node's place in a shader's function, or in a group, whose function is empty.
    private readonly record struct Spot(string Function, string Id);

    // The end of a nodes/ property's name and the place it writes to; connections have the place of no node.
    private readonly record struct NodeKey(Spot Spot, string Name);

    // The document's sub-resources by their ids: the class of each, and how each that is a global expression is used.
    private readonly record struct Held(Dictionary<string, string?> Classes, Dictionary<string, Use> Globals);

    // How the shaders and groups of the document use a global expression.
    private readonly record struct Use(bool HasPorts, bool InGroup)
    {
        internal Use With(Use other) => new(HasPorts || other.HasPorts, InGroup || other.InGroup);
    }

    // What the rule makes of a property.
    private readonly record struct Judged(string? Refusal, ImmutableArray<string> Includes)
    {
        internal static readonly Judged Kept = new(Refusal: null, []);
    }

    private static Part? PartOf(XscnPreviewStrings.Section section) =>
        section.ResourceType is { } type && Covers(type) ? new Part(section, HoldsShader(type), HoldsGroup(type)) : null;

    private static bool HoldsShader(string type) => MayBe(type, ShaderClass);

    private static bool HoldsGroup(string type) => MayBe(type, GroupClass) || MayBe(type, GraphClass);

    private static bool MayBe(string type, string baseClass) => XscnPreviewReferences.Inherits(type, baseClass) != false;

    // Every write of a nodes/ property Godot writes, with its key.
    private static IEnumerable<(NodeKey Key, GodotValue Value)> Keyed(XscnPreviewStrings.Section section, bool shader, bool group)
    {
        foreach (TscnProperty property in section.Properties)
        {
            if (KeyOf(property.Name, shader, group) is { } key)
            {
                yield return (key, property.Value);
            }
        }
    }

    private static bool IsPortWrite(string name, GodotValue value) => name is "input_ports" or "output_ports" && TextOf(value) is not (null or "");

    // A nodes/ property's key, or null for a name Godot does not write: it reads others too (an unknown function as vertex,
    // an id's digits alone, nothing after the key), so two names could reach one node and hide a port
    // (visual_shader.cpp, VisualShader::_set; shader_graph.cpp, ShaderGraph::_set).
    private static NodeKey? KeyOf(string name, bool shader, bool group)
    {
        if (!name.StartsWith(NodesPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string[] parts = name[NodesPrefix.Length..].Split('/');
        return shader && ShaderFunctions.Contains(parts[0], StringComparer.Ordinal) ? SpotKey(parts[0], parts[1..])
            : group ? SpotKey("", parts)
            : null;
    }

    private static NodeKey? SpotKey(string function, string[] rest) =>
        rest switch
        {
            [Connections] => new NodeKey(new Spot(function, ""), Connections),
            [var id, var key] when IsNodeId(id) && NodeKeys.Contains(key, StringComparer.Ordinal) => new NodeKey(new Spot(function, id), key),
            _ => null,
        };

    // Godot cuts a number to 32 bits, so a larger one could be another node's id.
    private static bool IsNodeId(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int id)
        && string.Equals(id.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);

    // The class of each sub-resource by its id, without an id two of them have, which says of neither that a shader holds
    // it, and without one a script property names.
    private static Dictionary<string, string?> SubResourceClasses(IReadOnlyList<XscnPreviewStrings.Section> sections)
    {
        HashSet<string> scripts = [.. sections.SelectMany(ScriptIds)];
        return sections
            .Where(section => section.SubResourceId is { } id && !scripts.Contains(id))
            .GroupBy(section => section.SubResourceId!, StringComparer.Ordinal)
            .Where(same => same.Count() == 1)
            .ToDictionary(same => same.Key, same => same.Single().ResourceType, StringComparer.Ordinal);
    }

    // The sub-resources the script properties of the section, and of each node its _bundled holds, name. The strip removes
    // one a section names, whatever its class, and nulls every reference to it (XscnPreviewScene.WithoutScripts), so Godot
    // would find no node at its place; one a _bundled names is held to the same.
    private static IEnumerable<string> ScriptIds(XscnPreviewStrings.Section section) =>
        section
            .Properties.Concat(
                XscnPreviewBundled
                    .NodeProperties(section.ResourceType, section.Properties)
                    .Select(property => new TscnProperty(property.Name, property.Value))
            )
            .Where(XscnPreviewScene.IsScriptReference)
            .Select(property => SubResourceId(property.Value))
            .OfType<string>();

    // How each sub-resource that is a global expression, and that a shader or group of this document holds, is used, by its
    // id.
    private static Dictionary<string, Use> GlobalExpressions(Dictionary<string, string?> classes, Part[] parts)
    {
        Dictionary<string, Use> uses = new(StringComparer.Ordinal);
        foreach (Part part in parts)
        {
            foreach (IGrouping<Spot, GodotValue> node in part.Nodes)
            {
                var use = new Use(part.Ported.Contains(node.Key), part.HoldsGroup);
                foreach (string id in node.Select(SubResourceId).OfType<string>().Where(id => classes.GetValueOrDefault(id) == GlobalExpressionClass))
                {
                    uses[id] = uses.TryGetValue(id, out Use known) ? known.With(use) : use;
                }
            }
        }

        return uses;
    }

    private static string? SubResourceId(GodotValue value) => value is GodotResourceRef { Kind: GodotRefKind.Sub } reference ? reference.Id : null;

    // How the global expression whose text a property holds is used; null when the document does not show that it is one.
    private static Use? UseOf(Part part, NodeKey? key, Dictionary<string, Use> globals)
    {
        string?[] ids = key is { } written ? [.. part.Nodes[written.Spot].Select(SubResourceId)] : [part.Section.SubResourceId];
        Use? all = null;
        foreach (string? id in ids)
        {
            if (id is null || !globals.TryGetValue(id, out Use use))
            {
                return null;
            }

            all = all?.With(use) ?? use;
        }

        return all;
    }

    private static Judged NotWritten(string name) => new($"property {name}, which Godot does not write in a visual shader", []);

    // Whether Godot writes a property of the name there, after the nodes placed so far.
    private static bool IsWritten(Part part, string name, NodeKey? key, HashSet<Spot> placed, Dictionary<string, string?> classes) =>
        key is not { } written
            ? IsPlainPropertyName(name)
            : ClassWith(written.Name) is not { } needed || (placed.Contains(written.Spot) && HoldsOnly(part, written.Spot, needed, classes));

    // The class of the nodes that have the key; null for one every node has.
    private static string? ClassWith(string key) =>
        key switch
        {
            "size" => ResizableClass,
            "input_ports" or "output_ports" => PortsClass,
            Expression => ExpressionClass,
            _ => null,
        };

    // Whether every node written at the place is a sub-resource of the class. Godot 4.7 casts the node there to it without a
    // check (visual_shader.cpp, VisualShader::_set), so none there crashes the editor and another class is written over. It
    // adds no node at a place below 2 (VisualShader::add_node). Godot 4.8 does (shader_graph.cpp, ShaderGraph::add_node):
    // the first node a user adds to a shader has the id 1 (ShaderGraph::get_valid_node_id), and it checks the cast.
    private static bool HoldsOnly(Part part, Spot spot, string needed, Dictionary<string, string?> classes) =>
        (spot.Id is not ("0" or "1") || Version.Parse(XscnMetadata.EngineMinor()) >= LowPlacesVersion)
        && part.Nodes[spot]
            .All(node =>
                SubResourceId(node) is { } id && classes.GetValueOrDefault(id) is { } type && XscnPreviewReferences.Inherits(type, needed) == true
            );

    private static Judged JudgedValue(Part part, TscnProperty property, NodeKey? key, Held held)
    {
        if (IsLeftOut(part, property.Name))
        {
            return Judged.Kept;
        }

        string name = key?.Name ?? property.Name;
        Judged judged =
            name == Expression
                ? JudgedExpression(property.Value, UseOf(part, key, held.Globals))
                : new Judged(ValueRefusal(name, property.Value), []);
        return judged with
        {
            Refusal = judged.Refusal is { } what
                ? $"value in {property.Name} that a visual shader would join into code the preview cannot check: {what}"
                : NumberRefusal(property.Name, name, property.Value),
        };
    }

    // Why a value that holds numbers is refused; null when it is not. Godot turns another value into the numbers of
    // connections. It tests a mode only against the end of its list (VisualShader::_update_shader, visual_shader.cpp), after
    // it cut the number to 32 bits, so a negative one reads before the list and crashes it.
    private static string? NumberRefusal(string property, string key, GodotValue value) =>
        key == Connections && value is not GodotPackedInts ? $"value in {property} that is not a packed int array"
        : IsMode(property) && value is not GodotInt { Value: >= 0 and <= int.MaxValue } ? $"value in {property} that Godot reads outside its list"
        : null;

    private static bool IsMode(string property) =>
        property.StartsWith(ModesPrefix, StringComparison.Ordinal) || property.StartsWith(StencilModesPrefix, StringComparison.Ordinal);

    private static bool IsPlainPropertyName(string name) =>
        !name.StartsWith(NodesPrefix, StringComparison.Ordinal) && name.Split('/').All(GodotVisualShaderStrings.IsName);

    // Godot preprocesses the text of a visual shader's code property alone, so reading it as any text is read covers it. The
    // strip drops its preview values (XscnPreviewReach.KeepsOnResource), and Godot saves a texture there as quoted text.
    private static bool IsLeftOut(Part part, string property) =>
        (property == "code" || property.StartsWith(PreviewPrefix, StringComparison.Ordinal))
        && XscnPreviewReferences.Inherits(part.Section.ResourceType!, ShaderClass) == true;

    private static Judged JudgedExpression(GodotValue value, Use? global)
    {
        if (TextOf(value) is not { } text)
        {
            return new Judged(NotText, []);
        }

        if (global is not { } use)
        {
            return new Judged(GodotVisualShaderStrings.IsPlain(text) ? null : HoldsQuote, []);
        }

        if (!GodotVisualShaderStrings.TryGlobalExpression(text, use.HasPorts, out ImmutableArray<string> includes))
        {
            return new Judged(use.HasPorts ? WrittenTwice : QuoteOutside, []);
        }

        return use.InGroup && !includes.All(IsWholePath) ? new Judged(NotAWholePath, []) : new Judged(Refusal: null, includes);
    }

    // The shader that uses a group decides the folder a relative path starts from, and it may be in another file. Godot
    // takes the dot segments out first, which can leave a relative path of an absolute one ("a/x:/../b").
    private static bool IsWholePath(string path) =>
        XscnPreviewReferences.IsAbsolutePath(path) && !path.Split('/').Any(segment => segment is "." or "..");

    // Why the value of a property other than an expression is refused; null when it is not.
    private static string? ValueRefusal(string name, GodotValue value) =>
        name switch
        {
            "enum_names" => EnumNamesRefusal(value),
            "input_ports" or "output_ports" => TextRefusal(value, GodotVisualShaderStrings.IsPortList, NotPorts),
            // VisualShaderNodeParameter::_set still takes a parameter's 3.x name, uniform_name (visual_shader.cpp).
            "parameter_name" or "uniform_name" or "varying_name" or "input_name" => TextRefusal(value, IsChosenName, NotAName),
            _ when IsGroupPortName(name) => TextRefusal(value, GodotVisualShaderStrings.IsName, NotAName),
            _ when IsTextProperty(name) => TextRefusal(value, GodotVisualShaderStrings.IsPlain, HoldsQuote),
            _ when IsResource(value) => HoldsResource(name) ? null : NotText,
            _ => OtherRefusal(value),
        };

    private static bool IsResource(GodotValue value) => value is GodotResourceRef or GodotPathRef;

    private static bool HoldsResource(string name) =>
        ResourceProperties.Contains(name, StringComparer.Ordinal) || name.StartsWith(MetadataPrefix, StringComparison.Ordinal);

    private static string? TextRefusal(GodotValue value, Func<string, bool> isSafe, string why) =>
        TextOf(value) is not { } text ? NotText
        : isSafe(text) ? null
        : why;

    private static string? TextOf(GodotValue value) =>
        value switch
        {
            GodotString text => text.Value,
            GodotStringName name => name.Value,
            _ => null,
        };

    // Godot writes "[None]" for a name that is not chosen.
    private static bool IsChosenName(string text) => text is "" or "[None]" || GodotVisualShaderStrings.IsName(text);

    // input_port_N/name or output_port_N/name.
    private static bool IsGroupPortName(string name) =>
        name.EndsWith("/name", StringComparison.Ordinal)
        && (name.StartsWith("input_port_", StringComparison.Ordinal) || name.StartsWith("output_port_", StringComparison.Ordinal));

    private static bool IsTextProperty(string name) =>
        TextProperties.Contains(name, StringComparer.Ordinal) || name.StartsWith("varyings/", StringComparison.Ordinal);

    private static string? EnumNamesRefusal(GodotValue value) =>
        value is not GodotPackedStrings names ? NotText
        : names.Items.All(GodotVisualShaderStrings.IsEnumName) ? null
        : NotAnEnumName;

    private static string? OtherRefusal(GodotValue value) =>
        HoldsTextOrObject(value) ? HoldsParts
        : XscnPreviewText.Texts(value).All(GodotVisualShaderStrings.IsPlain) ? null
        : HoldsQuote;

    // Whether the value is a container with a string or an object at any depth, a typed container's script included.
    private static bool HoldsTextOrObject(GodotValue value) =>
        value switch
        {
            GodotPackedStrings strings => !strings.Items.IsEmpty,
            GodotArray array => array.ElementType?.Script is not null || array.Items.Any(IsPart),
            GodotDictionary dictionary => dictionary.KeyType?.Script is not null
                || dictionary.ValueType?.Script is not null
                || dictionary.Entries.Any(entry => IsPart(entry.Key) || IsPart(entry.Value)),
            ObjectValue => true,
            _ => false,
        };

    private static bool IsPart(GodotValue value) =>
        value is GodotString or GodotStringName or GodotNodePath || IsResource(value) || HoldsTextOrObject(value);
}
