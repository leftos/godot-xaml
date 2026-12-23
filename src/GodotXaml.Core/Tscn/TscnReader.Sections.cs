using System.Collections.Immutable;
using GodotXaml.Core.Values;

namespace GodotXaml.Core.Tscn;

public static partial class TscnReader
{
    private const string BetaFormatNumber =
        "Godot 4.8 stable cannot load this: the file is saved as format=5, which only the 4.8 betas read. "
        + "If it has no [resource] section and no [node] inside a [sub_resource], change format=5 to format=4";

    private const string BetaSceneResource =
        "Godot 4.8 stable cannot load this: a scene file has a [resource] section, which only the 4.8 betas read. "
        + "Delete the section and its lines";

    private const string BetaBuiltInScene =
        "Godot 4.8 stable cannot load this: a built-in scene is written as [node] sections, which only the 4.8 betas read. "
        + "Move it into its own .tscn file and instance that";

    // The section tags the loader knows (resource_format_text.cpp:191-418, 460-905), each read into the builder; the
    // function returns what to do with the section's properties once they are read.
    private static readonly Dictionary<string, Func<DocumentBuilder, TscnTagFields, Action<ImmutableArray<TscnProperty>>>> SectionReaders = new(
        StringComparer.Ordinal
    )
    {
        ["ext_resource"] = (builder, fields) => builder.ReadExtResource(fields),
        ["sub_resource"] = (builder, fields) => builder.ReadSubResource(fields),
        ["resource"] = (builder, _) => builder.ReadResource(),
        ["node"] = (builder, fields) => builder.ReadNode(fields),
        ["connection"] = (builder, fields) => builder.ReadConnection(fields),
        ["editable"] = (builder, fields) => builder.ReadEditable(fields),
    };

    // The known tags only one kind of file may hold (4.8 stable resource_format_text.cpp:843-849, 876-881). A scene's
    // [resource] is refused before this table is read.
    private static readonly Dictionary<string, TscnKind> SectionKinds = new(StringComparer.Ordinal)
    {
        ["node"] = TscnKind.Scene,
        ["connection"] = TscnKind.Scene,
        ["editable"] = TscnKind.Scene,
    };

    // The order the loader reads the sections in (resource_format_text.cpp:462-538, 547-717, 719-847, 868-908): ext
    // resources, then sub resources, then one [resource] or the scene's tags; a section whose rank is below the
    // highest one read so far comes after the tag that ends its loop, and the loader calls it unknown.
    private static readonly Dictionary<string, int> SectionRanks = new(StringComparer.Ordinal)
    {
        ["ext_resource"] = 0,
        ["sub_resource"] = 1,
        ["resource"] = 2,
        ["node"] = 2,
        ["connection"] = 2,
        ["editable"] = 2,
    };

    private sealed class DocumentBuilder((TscnKind Kind, TscnHeader Header) start)
    {
        private readonly TscnKind _kind = start.Kind;
        private readonly HashSet<string> _extIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> _subIds = new(StringComparer.Ordinal);
        private readonly List<TscnExtResource> _extResources = [];
        private readonly List<TscnSubResource> _subResources = [];
        private readonly List<TscnProperty> _resourceProperties = [];
        private readonly SceneBuilder _main = new();
        private List<TscnProperty>? _properties;
        private Action<ImmutableArray<TscnProperty>>? _finish;
        private TscnTag? _tag;
        private int _rank = -1;
        private bool _resourceSeen;
        private bool _nodeSeen;
        private bool _nodesFollowABareScene;

        public void Add(TscnItem item)
        {
            if (item is TscnAssign assign)
            {
                AddProperty(assign);
                return;
            }

            Finish();
            Start((TscnTag)item);
        }

        public TscnDocument Build(TscnScanner scanner)
        {
            Finish();
            CheckEnd(scanner);
            return new TscnDocument
            {
                Kind = _kind,
                Header = start.Header,
                ExtResources = [.. _extResources],
                SubResources = [.. _subResources],
                ResourceProperties = [.. _resourceProperties],
                MainScene = _main.ToScene(),
            };
        }

        private void CheckEnd(TscnScanner scanner)
        {
            if (_kind == TscnKind.Resource && !_resourceSeen)
            {
                // resource_format_text.cpp:1193-1200: the tag read after the header is a parse error whose text load()
                // reports as "Unexpected end of file", whatever the file held before it.
                throw TscnScanner.Error("Unexpected end of file", scanner.Line, scanner.Column);
            }

            if (_kind == TscnKind.Scene && _main.Nodes.Count == 0)
            {
                // resource_format_text.cpp:532-537, 646-651, 1194-1200: the resource loops and the tag read after the
                // header end the file with the parser's ERR_FILE_EOF, which load() reports with no message, and the
                // reader names it "Unexpected end of file".
                throw TscnScanner.Error("Unexpected end of file", scanner.Line, scanner.Column);
            }
        }

        public Action<ImmutableArray<TscnProperty>> ReadExtResource(TscnTagFields fields)
        {
            // resource_format_text.cpp:466-489: path, then type, then id.
            string path = fields.Required("path", "Missing 'path' in external resource tag");
            string type = fields.Required("type", "Missing 'type' in external resource tag");
            string id = fields.Required("id", "Missing 'id' in external resource tag");
            _extIds.Add(id);
            _extResources.Add(
                new TscnExtResource
                {
                    Type = type,
                    Uid = fields.String("uid"),
                    Path = path,
                    Id = id,
                    Extra = fields.Rest(),
                }
            );
            return NoProperties;
        }

        public Action<ImmutableArray<TscnProperty>> ReadSubResource(TscnTagFields fields)
        {
            // resource_format_text.cpp:552-564; Godot's text says "external" here too.
            string type = fields.Required("type", "Missing 'type' in external resource tag");
            string id = fields.Required("id", "Missing 'id' in external resource tag");
            _subIds.Add(id);
            ImmutableArray<TscnField> extra = fields.Rest();
            return properties =>
                _subResources.Add(
                    new TscnSubResource
                    {
                        Type = type,
                        Id = id,
                        Properties = properties,
                        Extra = extra,
                    }
                );
        }

        public Action<ImmutableArray<TscnProperty>> ReadResource() => properties => _resourceProperties.AddRange(properties);

        public Action<ImmutableArray<TscnProperty>> ReadNode(TscnTagFields fields)
        {
            // 4.8 stable resource_format_text.cpp:201-207: a node with no name field is ERR_FILE_CORRUPT before the
            // placeholder check, since the loader would index a name it never read.
            string name = fields.Name("name") ?? throw Missing("Missing 'name' field from node tag");

            // resource_format_text.cpp:243-253: a placeholder on the scene's first node is
            // ERR_FILE_CORRUPT, since that node has nothing to inherit from.
            List<TscnNode> nodes = _main.Nodes;
            if (fields.Value("instance_placeholder") is not null && nodes.Count == 0)
            {
                throw Missing("Instance Placeholder can't be used for inheritance");
            }

            var node = new TscnNode
            {
                Name = name,
                Type = fields.Name("type"),
                Parent = fields.Path("parent"),
                Owner = fields.Path("owner"),
                Index = fields.ToInt("index"),
                UniqueId = fields.Int("unique_id"),
                NodePaths = Strings(fields, "node_paths"),
                Groups = Strings(fields, "groups"),
                // :244 reads the placeholder through Variant::operator String, not a name or a path.
                InstancePlaceholder = fields.String("instance_placeholder"),
                Instance = fields.Value("instance"),
                ParentIdPath = fields.Ints("parent_id_path"),
                OwnerUidPath = fields.Ints("owner_uid_path"),
            };
            ImmutableArray<TscnField> extra = fields.Rest();
            return properties => nodes.Add(node with { Properties = properties, Extra = extra });
        }

        public Action<ImmutableArray<TscnProperty>> ReadConnection(TscnTagFields fields)
        {
            // 4.8 stable resource_format_text.cpp:313-335.
            var connection = new TscnConnection
            {
                From = fields.Path("from") ?? throw Missing("Missing 'from' field from connection tag"),
                To = fields.Path("to") ?? throw Missing("Missing 'to' field from connection tag"),
                Signal = fields.Name("signal") ?? throw Missing("Missing 'signal' field from connection tag"),
                Method = fields.Name("method") ?? throw Missing("Missing 'method' field from connection tag"),
                FromUidPath = fields.Ints("from_uid_path"),
                ToUidPath = fields.Ints("to_uid_path"),
                Binds = Binds(fields),
            };
            _main.Connections.Add(
                connection with
                {
                    Flags = fields.Int("flags") ?? TscnConnection.PersistFlags,
                    Unbinds = fields.Int("unbinds") ?? 0,
                    Extra = fields.Rest(),
                }
            );
            return NoProperties;
        }

        public Action<ImmutableArray<TscnProperty>> ReadEditable(TscnTagFields fields)
        {
            string path = fields.Path("path") ?? throw Missing("Missing 'path' field from editable tag");
            _main.Editables.Add(new TscnEditable { Path = path, Extra = fields.Rest() });
            return NoProperties;
        }

        private void Start(TscnTag tag)
        {
            CheckSection(tag);
            foreach (TscnTagField field in tag.Fields)
            {
                CheckReferences(field.Value, field.Line, field.Column);
            }

            var fields = new TscnTagFields(tag);
            _tag = tag;
            _properties = [];
            _finish = SectionReaders[tag.Name](this, fields);
        }

        // resource_format_text.cpp:462-538, 547-717, 719-847, 868-908: the loader reads the sections in its own order
        // and names an unknown or misplaced tag with its own text.
        private void CheckSection(TscnTag tag)
        {
            if (BetaRefusal(tag) is { } refusal)
            {
                throw TscnScanner.Error(refusal, tag.Line, tag.Column);
            }

            if (_kind == TscnKind.Resource && _resourceSeen)
            {
                // :839-843: the main resource ends the file.
                throw TscnScanner.Error("Extra tag found when parsing main resource file", tag.Line, tag.Column);
            }

            CheckOrder(tag);
            NoteFirstNode(tag);
            _rank = SectionRanks[tag.Name];
            _resourceSeen |= tag.Name == "resource";
        }

        // Why the tag is one only the 4.8 betas read, or null. 4.8 stable :699-703 refuses a scene's [resource], and no
        // released Godot reads a PackedScene sub-resource's nodes as sections of the file. A [resource] once those nodes
        // have begun is the built-in scene's: deleting it would join them to the main scene.
        private string? BetaRefusal(TscnTag tag) =>
            (_kind, tag.Name) switch
            {
                (TscnKind.Scene, "resource") when _nodesFollowABareScene => BetaBuiltInScene,
                (TscnKind.Scene, "resource") => BetaSceneResource,
                (TscnKind.Resource, "node") when LastSubResourceIsABareScene() => BetaBuiltInScene,
                (TscnKind.Scene, "sub_resource") when _nodesFollowABareScene => BetaBuiltInScene,
                _ => null,
            };

        private void CheckOrder(TscnTag tag)
        {
            if (!SectionRanks.TryGetValue(tag.Name, out int rank) || rank < _rank)
            {
                throw Unknown(tag);
            }

            if (SectionKinds.TryGetValue(tag.Name, out TscnKind only) && only != _kind)
            {
                throw WrongKind(tag);
            }

            if (FirstAfterResourcesIsNotANode(tag))
            {
                throw Unknown(tag);
            }
        }

        // A scene's first [node] after a bare PackedScene may be the main scene's root or a beta's built-in one: Godot 4.7.2
        // skips a property equal to its default (resource_format_text.cpp:1986-1988), so an unpacked PackedScene it saved
        // has no _bundled. Only a [sub_resource] after the nodes tells the two apart.
        private void NoteFirstNode(TscnTag tag)
        {
            if (!_nodeSeen && tag.Name == "node")
            {
                _nodeSeen = true;
                _nodesFollowABareScene = LastSubResourceIsABareScene();
            }
        }

        private bool LastSubResourceIsABareScene() =>
            _subResources is [.., { Type: "PackedScene" } last] && !last.Properties.Any(property => property.Name == "_bundled");

        // :904.
        private static TscnParseException Unknown(TscnTag tag) => TscnScanner.Error($"Unknown tag '{tag.Name}' in file", tag.Line, tag.Column);

        // 4.8 stable :843-881: a scene's first tag after its resources enters _parse_node_tag only when it is [node]; a
        // connection or an editable there is named as unknown.
        private bool FirstAfterResourcesIsNotANode(TscnTag tag) => _kind == TscnKind.Scene && !_nodeSeen && tag.Name is "connection" or "editable";

        // 4.8 stable :843-849 names a [node] in a resource file; :876-881 leaves the other scene-only tags unknown.
        private static TscnParseException WrongKind(TscnTag tag) =>
            tag.Name == "node" ? TscnScanner.Error("Unexpected 'node' tag in a resource file", tag.Line, tag.Column) : Unknown(tag);

        private void AddProperty(TscnAssign assign)
        {
            if (_properties is null)
            {
                throw TscnScanner.Error("Expected '['", assign.Line, assign.Column);
            }

            CheckReferences(assign.Value, assign.Line, assign.Column);
            _properties.Add(new TscnProperty(assign.Name, assign.Value));
        }

        private void Finish()
        {
            _finish?.Invoke([.. _properties!]);
            _finish = null;
        }

        private TscnParseException Missing(string reason) => TscnScanner.Error(reason, _tag!.Line, _tag.Column);

        private void NoProperties(ImmutableArray<TscnProperty> properties)
        {
            if (!properties.IsEmpty)
            {
                throw TscnScanner.Error($"Unexpected property '{properties[0].Name}' in '{_tag!.Name}' tag", _tag.Line, _tag.Column);
            }
        }

        // resource_format_text.cpp:105-141: an id no earlier section defined is a load error.
        private void CheckReferences(GodotValue value, int line, int column)
        {
            foreach (GodotResourceRef reference in TscnValues.SelfAndDescendants(value).OfType<GodotResourceRef>())
            {
                bool external = reference.Kind == GodotRefKind.External;
                if (!(external ? _extIds : _subIds).Contains(reference.Id))
                {
                    string kind = external ? "ext-resource" : "sub-resource";
                    throw TscnScanner.Error($"Can't load cached {kind} id: {reference.Id}", line, column);
                }
            }
        }
    }

    // The node, connection and editable sections of a scene file.
    private sealed class SceneBuilder
    {
        public List<TscnNode> Nodes { get; } = [];

        public List<TscnConnection> Connections { get; } = [];

        public List<TscnEditable> Editables { get; } = [];

        public TscnScene ToScene() =>
            new()
            {
                Nodes = [.. Nodes],
                Connections = [.. Connections],
                Editables = [.. Editables],
            };
    }
}
