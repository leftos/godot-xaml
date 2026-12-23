using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.AddonChecks;

// The checks of the NodePaths a preview with scripts off empties, since they lead out of the scene that holds them
// (XscnPreviewPaths).
public partial class Checks
{
    // A _bundled of a RemoteTransform2D root and a RemoteTransform2D child that share one variant for their remote_path,
    // with the root's property name int as given.
    private static string BundledSharedPath(int rootName) =>
        SceneHoldingBundled(
            Bundled(
                "\"Root\", \"RemoteTransform2D\", \"remote_path\", \"Child\"",
                "NodePath(\"..\")",
                2,
                $"-1, -1, 1, 0, -1, 1, {rootName}, 0, 0, 0, 0, 1, 3, -1, 1, 2, 0, 0"
            )
        );

    // A _bundled of a Node root, its child A and a RemoteTransform2D B whose remote_path is the path. B's parent is A by its
    // index (1), or a path the scene does not have (BundledPathParent), and A has the class of the type index.
    private static string BundledChainPath(string path, int parentOfB = 1, int typeOfA = 1) =>
        SceneHoldingBundled(
            Bundled(
                    "\"Root\", \"Node\", \"A\", \"B\", \"RemoteTransform2D\", \"remote_path\"",
                    $"NodePath(\"{path}\")",
                    3,
                    $"-1, -1, 1, 0, -1, 0, 0, 0, 0, {typeOfA}, 2, -1, 0, 0, {parentOfB}, 0, 4, 3, -1, 1, 5, 0, 0"
                )
                .Replace("\"node_paths\": []", "\"node_paths\": [NodePath(\"Gone\")]", StringComparison.Ordinal)
        );

    // packed_scene.h, FLAG_ID_IS_PATH over the first of node_paths, and TYPE_INSTANTIATED, the type of an override.
    private const int BundledPathParent = 1 << 30;
    private const int BundledOverrideType = int.MaxValue;

    private static TscnProperty PathProperty(string name, string path) => new(name, new GodotNodePath(path));

    // C267: a node's path that leaves its own scene is emptied, as a NodePath on any property and as a String on one Godot
    // reads as a path, inside containers too. The properties by which a path could still lead out are dropped, a node name
    // that is no name to a path is refused, and a file's root may have an empty one; every other value stays.
    private static string AStripEmptiesANodesPathThatLeaves() =>
        Failures(
            RemotePathFailure("a path above the root", "NodePath(\"../..\")", new GodotNodePath("")),
            RemotePathFailure("a path to the root", "NodePath(\"..\")", new GodotNodePath("..")),
            RemotePathFailure("an absolute path", "NodePath(\"/root\")", new GodotNodePath("")),
            RemotePathFailure("a String path", "\"/root/X\"", new GodotString("")),
            ReachRowFailure("a Label's text", ReachTyped("Label", "text = \"/help\"\n"), new TscnProperty("text", new GodotString("/help"))),
            ReachRowFailure(
                "an Array[NodePath]",
                ReachTyped("Control", "accessibility_flow_to_nodes = Array[NodePath]([NodePath(\".\"), NodePath(\"/root\")])\n"),
                new TscnProperty(
                    "accessibility_flow_to_nodes",
                    new GodotArray([new GodotNodePath("."), new GodotNodePath("")], new GodotTypeRef("NodePath"))
                )
            ),
            ReachRowFailure("an override's path to its parent", ReachUntyped("remote_path = NodePath(\"..\")\n"), PathProperty("remote_path", "..")),
            ReachRowFailure(
                "an override's path that climbs twice",
                ReachUntyped("remote_path = NodePath(\"../..\")\n"),
                PathProperty("remote_path", "")
            ),
            DeepPathsFailure("a deep typed node", DeepTyped),
            DeepPathsFailure("a deep override", DeepOverride),
            RootPathsFailure(),
            ReachRowFailure(
                "anim_player on an AnimationTree",
                ReachTyped("AnimationTree", "anim_player = NodePath(\"..\")\n", "anim_player"),
                new TscnProperty("active", new GodotBool(false))
            ),
            EmptyRootNamePreviewFailure(),
            OneInstanceFailure("a root named ..", "[gd_scene format=3]\n\n[node name=\"..\" type=\"Node2D\"]\n", NodeNameRefusal("..")),
            OneInstanceFailure("a node with an empty name", ReachHeader + "[node name=\"\" type=\"Node2D\" parent=\".\"]\n", NodeNameRefusal("")),
            RenamedLayerPathFailure(),
            ReachRowFailure(
                "a path from under a parent Godot does not find",
                ReachHeader
                    + "[node name=\"A\" type=\"Node\" parent=\".\"]\n\n[node name=\"B\" type=\"Node\" parent=\"A\"]\n\n"
                    + "[node name=\"Inst\" type=\"Node\" parent=\"A/B\"]\n\n"
                    + "[node name=\"Target\" type=\"RemoteTransform2D\" parent=\"A/B/Inst/Nope\"]\n"
                    + "remote_path = NodePath(\"../../../PreviewVictim\")\n",
                PathProperty("remote_path", "")
            ),
            StrippedUniqueIdsFailure(),
            StrippedMoversFailure(),
            StrippedPathContainersFailure(),
            KeptPathsFailure(),
            RefusedNodeNamesFailure(),
            PreviewedNodeNamesFailure(),
            ReachRowFailure(
                "a path from under an override",
                ReachInstance
                    + "[node name=\"Body\" parent=\"Held\"]\n\n"
                    + "[node name=\"Target\" type=\"RemoteTransform2D\" parent=\"Held/Body\"]\nremote_path = NodePath(\"../../..\")\n",
                PathProperty("remote_path", "")
            ),
            ReachRowFailure(
                "a dictionary's keys",
                ReachTyped("Node", "metadata/d = {\nNodePath(\"/root\"): 1,\nNodePath(\".\"): 2\n}\n"),
                new TscnProperty("metadata/d", new GodotDictionary([new GodotEntry(new GodotNodePath("."), new GodotInt(2))], null, null))
            )
        );

    // A RemoteTransform2D three levels below the root, given its path as text.
    private static string DeepTyped(string path) =>
        ReachHeader
        + "[node name=\"A\" type=\"Node\" parent=\".\"]\n\n[node name=\"B\" type=\"Node\" parent=\"A\"]\n\n"
        + $"[node name=\"Target\" type=\"RemoteTransform2D\" parent=\"A/B\"]\nremote_path = NodePath(\"{path}\")\n";

    // The same for an override of a node of an instanced scene.
    private static string DeepOverride(string path) =>
        ReachInstance
        + "[node name=\"Body\" parent=\"Held\"]\n\n"
        + $"[node name=\"Target\" parent=\"Held/Body\"]\nremote_path = NodePath(\"{path}\")\n";

    // However deep its text says a node is, its path may climb one level and no more.
    private static string DeepPathsFailure(string what, Func<string, string> text) =>
        Failures(
            ReachRowFailure($"{what}'s path to its parent", text(".."), PathProperty("remote_path", "..")),
            ReachRowFailure($"{what}'s path to its sibling", text("../X"), PathProperty("remote_path", "../X")),
            ReachRowFailure($"{what}'s path that climbs twice", text("../.."), PathProperty("remote_path", ""))
        );

    // A root that was never named keeps the empty name a save writes, and a document that holds it previews.
    private static string EmptyRootNamePreviewFailure()
    {
        const string scene = OutFolder + "unnamed_root.tscn";
        return WithOutFile(
            scene,
            "[gd_scene format=3]\n\n[node name=\"\" type=\"Node2D\"]\n",
            () => WithPreview(InstancingScene(scene), PreviewPath, scriptsRequested: false, root => HasNode(root, "Inst"))
        );
    }

    // A root's own path may not climb above the root at any step.
    private static string RootPathsFailure()
    {
        const string root = "[gd_scene format=3]\n\n[node name=\"Target\" type=\"RemoteTransform2D\"]\nremote_path = ";
        return Failures(
            ReachRowFailure("the root's path above itself", root + "NodePath(\"..\")\n", PathProperty("remote_path", "")),
            ReachRowFailure("the root's path to itself", root + "NodePath(\"A/..\")\n", PathProperty("remote_path", "A/.."))
        );
    }

    private static readonly string[] RefusedNodeNames = ["..", ".", "%A", "A/B", "A:B"];

    private static readonly string[] PreviewedNodeNames = ["@A@2", "A B"];

    // A TileMap's layer_0/name renames a node the paths lead through, so the text's depth of C is not the built one. The scene
    // is stripped and not built: outside the editor Godot adds a node over a TileMap's internal child of the same name without
    // a clash check (SceneState::instantiate, scene/resources/packed_scene.cpp), which corrupts the parent's child map.
    private static string RenamedLayerPathFailure() =>
        StrippedPropertiesFailure(
            "a path from below a TileMap's renamed layer",
            Godot.FileAccess.GetFileAsString(CasesPath + "preview_move_layer.tscn"),
            "C",
            new TscnProperty("position", new GodotReal(GodotRealKind.Vector2, [50, 50])),
            PathProperty("remote_path", "")
        );

    // A node name that a path reads as something else is refused.
    private static string RefusedNodeNamesFailure() =>
        Failures([.. RefusedNodeNames.Select(name => OneInstanceFailure($"a node named {name}", NodeNamed(name), NodeNameRefusal(name)))]);

    // A name Godot gives a node itself, or one with a space, is a name to a path too.
    private static string PreviewedNodeNamesFailure()
    {
        const string scene = OutFolder + "named.tscn";
        return Failures([
            .. PreviewedNodeNames.Select(name =>
                Labeled(
                    $"a node named {name}",
                    WithOutFile(
                        scene,
                        NodeNamed(name),
                        () => WithPreview(InstancingScene(scene), PreviewPath, scriptsRequested: false, root => HasNode(root, $"Inst/{name}"))
                    )
                )
            ),
        ]);
    }

    private static string NodeNamed(string name) => ReachHeader + $"[node name=\"{name}\" type=\"Node\" parent=\".\"]\n";

    private static string NodeNameRefusal(string name) =>
        $"{BuiltPreviewPath} holds a node named \"{name}\", which Godot reads as a path and not as a name, "
        + $"so the preview cannot tell where its paths lead; {AllowScriptsHint}";

    // The property that gives a node another parent is dropped: items from a node that may be a PopupMenu, as an instance may
    // be whatever class it names. A plain ItemList keeps its own, and a name stays on every node.
    private static string StrippedMoversFailure() =>
        Failures(
            ReachRowFailure("a name on a typed node", ReachTyped("Node2D", "name = &\"Q\"\n"), NamedQ),
            ReachRowFailure("a name on an override", ReachUntyped("name = &\"Q\"\n"), NamedQ),
            ReachRowFailure(
                "items on an instance that names ItemList",
                ReachInstance
                    + "[node name=\"Target\" type=\"ItemList\" parent=\".\" node_paths=PackedStringArray(\"items\") "
                    + "instance=ExtResource(\"1_i\")]\nitems = []\n"
            ),
            ReachRowFailure("items on a PopupMenu", ReachTyped("PopupMenu", "items = []\n", "items"), NotExclusive),
            ReachRowFailure("items on an override", ReachUntyped("items = []\n", "items")),
            ReachRowFailure(
                "items on an ItemList",
                ReachTyped("ItemList", "items = []\n"),
                new TscnProperty("items", new GodotArray([], elementType: null))
            )
        );

    private static readonly TscnProperty NamedQ = new("name", new GodotStringName("Q"));

    // Inside a container only the value that leaves is emptied, and the container keeps its types and its other items.
    private static string StrippedPathContainersFailure() =>
        Failures(
            ReachRowFailure(
                "a dictionary's value",
                ReachTyped("Node", "metadata/d = {\n\"k\": NodePath(\"/root\")\n}\n"),
                new TscnProperty("metadata/d", new GodotDictionary([new GodotEntry(new GodotString("k"), new GodotNodePath(""))], null, null))
            ),
            ReachRowFailure(
                "an array as a dictionary's key",
                ReachTyped("Node", "metadata/d = {\n[NodePath(\"/root\")]: 1,\n\"k\": 2\n}\n"),
                new TscnProperty("metadata/d", new GodotDictionary([new GodotEntry(new GodotString("k"), new GodotInt(2))], null, null))
            ),
            ReachRowFailure(
                "a typed dictionary",
                ReachTyped("Node", "metadata/d = Dictionary[String, NodePath]({\n\"a\": NodePath(\"/root\"),\n\"b\": NodePath(\".\")\n})\n"),
                new TscnProperty(
                    "metadata/d",
                    new GodotDictionary(
                        [new GodotEntry(new GodotString("a"), new GodotNodePath("")), new GodotEntry(new GodotString("b"), new GodotNodePath("."))],
                        new GodotTypeRef("String"),
                        new GodotTypeRef("NodePath")
                    )
                )
            ),
            ReachRowFailure(
                "a PackedStringArray",
                ReachTyped("Control", "accessibility_flow_to_nodes = PackedStringArray(\"/root\", \"A\")\n"),
                new TscnProperty("accessibility_flow_to_nodes", new GodotPackedStrings(["", "A"]))
            ),
            ReachRowFailure(
                "a GraphEdit's connections",
                ReachTyped(
                    "GraphEdit",
                    "connections = [{\n\"from_node\": &\"/root/X\",\n\"from_port\": 0,\n\"to_node\": &\"A\",\n\"to_port\": 0\n}]\n"
                ),
                new TscnProperty(
                    "connections",
                    new GodotArray(
                        [
                            new GodotDictionary(
                                [
                                    new GodotEntry(new GodotString("from_node"), new GodotStringName("")),
                                    new GodotEntry(new GodotString("from_port"), new GodotInt(0)),
                                    new GodotEntry(new GodotString("to_node"), new GodotStringName("A")),
                                    new GodotEntry(new GodotString("to_port"), new GodotInt(0)),
                                ],
                                null,
                                null
                            ),
                        ],
                        elementType: null
                    )
                )
            )
        );

    // A path node_paths names stays, since Godot looks its node up before the preview has a parent, and so does a StringName
    // on a property Godot makes no path of one for.
    private static string KeptPathsFailure()
    {
        const string what = "a path node_paths names";
        string named = ReachTyped("RemoteTransform2D", "remote_path = NodePath(\"/root\")\n", "remote_path");
        return Failures(
            StrippedPropertiesFailure(what, named, "Target", PathProperty("remote_path", "/root")),
            StrippedPathsFailure(what, named, "Target", "remote_path"),
            RemotePathFailure("a StringName path", "&\"/root\"", new GodotStringName("/root"))
        );
    }

    // An override is written without its unique id, by which Godot could find another node for it than its parent path says,
    // and a typed node and a placeholder keep their own.
    private static string StrippedUniqueIdsFailure()
    {
        const string text =
            ReachInstance
            + "[node name=\"Target\" parent=\"Held\" unique_id=7]\neditor_description = \"t\"\n\n"
            + "[node name=\"Typed\" type=\"Node\" parent=\".\" unique_id=8]\n\n"
            + "[node name=\"Placed\" parent=\".\" unique_id=9 instance_placeholder=\"res://placed.tscn\"]\n";
        string written = TscnWriter.Write(XscnPreviewScene.WithoutScripts(TscnReader.Read(text)));
        TscnNode[] nodes = [.. TscnReader.Read(written).Nodes.Where(node => node.Name is "Target" or "Typed" or "Placed")];
        return nodes is [{ UniqueId: null }, { UniqueId: 8 }, { UniqueId: 9 }]
            ? ""
            : $"the unique ids are [{string.Join(", ", nodes.Select(node => $"{node.Name}={node.UniqueId}"))}]: \"{Escaped(written)}\"";
    }

    // The remote_path of a RemoteTransform2D under the root, given as text, after the strip.
    private static string RemotePathFailure(string what, string value, GodotValue expected) =>
        ReachRowFailure(what, ReachTyped("RemoteTransform2D", $"remote_path = {value}\n"), new TscnProperty("remote_path", expected));

    // C268: a path whose starting node the text does not give is judged as the root's own.
    private static string AStripJudgesAPathOfUnknownBaseFromTheRoot() =>
        Failures(
            StrippedSubResourceFailure(
                "a ViewportTexture",
                ReachSubResource("ViewportTexture", "viewport_path = NodePath(\"/root\")\n"),
                PathProperty("viewport_path", "")
            ),
            StrippedSubResourceFailure(
                "an Animation",
                ReachSubResource("Animation", "tracks/0/path = NodePath(\"../X:position\")\ntracks/1/path = NodePath(\"X:position\")\n"),
                PathProperty("tracks/0/path", ""),
                PathProperty("tracks/1/path", "X:position")
            ),
            StrippedSubResourceFailure(
                "a LightmapGIData's users",
                ReachSubResource("LightmapGIData", "user_data = [\"/root/X\", Rect2(0, 0, 1, 1), 0, -1]\n"),
                new TscnProperty(
                    "user_data",
                    new GodotArray(
                        [new GodotString(""), new GodotReal(GodotRealKind.Rect2, [0, 0, 1, 1]), new GodotInt(0), new GodotInt(-1)],
                        elementType: null
                    )
                )
            ),
            StrippedResourcePathFailure(),
            ReachRowFailure(
                "a Polygon2D's bones",
                ReachTyped("Polygon2D", "bones = [\"../B\", Transform2D(1, 0, 0, 1, 0, 0)]\n"),
                new TscnProperty(
                    "bones",
                    new GodotArray([new GodotString(""), new GodotReal(GodotRealKind.Transform2D, [1, 0, 0, 1, 0, 0])], elementType: null)
                )
            )
        );

    // The path a resource file's own [resource] section holds.
    private static string StrippedResourcePathFailure()
    {
        const string text = "[gd_resource type=\"Resource\" format=3]\n\n[resource]\nmetadata/p = NodePath(\"/root\")\n";
        string written = TscnWriter.Write(XscnPreviewScene.WithoutScripts(TscnReader.Read(text)));
        return TscnReader.Read(written).ResourceProperties.SequenceEqual([PathProperty("metadata/p", "")])
            ? ""
            : $"a [resource] section's own path is not emptied: \"{Escaped(written)}\"";
    }

    // C269: in a _bundled a node whose path leaves gets an emptied value, one for the root and one between all other nodes
    // that share the variant, and a property Godot sets to the node its path names keeps its value. A path of any node but
    // the root may climb one level, whatever its parent is and however that is given. The property that would move a node is
    // dropped, as is an AnimationTree's anim_player; a node name that is no name to a path is refused, and the root's empty
    // name is allowed.
    private static string ABundledStripEmptiesAPathForItsNodeAlone()
    {
        const int flagged = (1 << 30) | 2;
        const string shared = "a shared path";
        const string node = "a path flagged as a node's";
        return Failures(
            StrippedBundledNodesFailure(shared, BundledSharedPath(2), [-1, -1, 1, 0, -1, 1, 2, 1, 0, 0, 0, 1, 3, -1, 1, 2, 0, 0]),
            StrippedBundledVariantsFailure(shared, BundledSharedPath(2), new GodotNodePath(".."), new GodotNodePath("")),
            StrippedBundledNodesFailure(node, BundledSharedPath(flagged), [-1, -1, 1, 0, -1, 1, flagged, 0, 0, 0, 0, 1, 3, -1, 1, 2, 0, 0]),
            StrippedBundledVariantsFailure(node, BundledSharedPath(flagged), new GodotNodePath("..")),
            BundledChainFailure("a path that climbs once from an index parent", "..", 1, 1, stays: true),
            BundledChainFailure("a path that climbs twice from an index parent", "../..", 1, 1, stays: false),
            BundledChainFailure("a path that climbs once from an override as index parent", "..", 1, BundledOverrideType, stays: true),
            BundledChainFailure("a path that climbs twice from an override as index parent", "../..", 1, BundledOverrideType, stays: false),
            BundledChainFailure("a path that climbs once from a path parent", "..", BundledPathParent, 1, stays: true),
            BundledChainFailure("a path that climbs twice from a path parent", "../..", BundledPathParent, 1, stays: false),
            BundledSiblingsFailure(),
            BundledSharedArrayFailure(),
            StrippedBundledNodesFailure(
                "a bundled PopupMenu with a name and items",
                SceneHoldingBundled(Bundled("\"Root\", \"PopupMenu\", \"name\", \"items\"", "&\"Q\", []", 1, "-1, -1, 1, 0, -1, 2, 2, 0, 3, 1, 0")),
                [-1, -1, 1, 0, -1, 2, 2, 0, 4, 2, 0]
            ),
            BundledInstanceItemsFailure(),
            StrippedBundledNodesFailure(
                "a bundled AnimationTree's anim_player",
                SceneHoldingBundled(Bundled("\"Root\", \"AnimationTree\", \"anim_player\"", "NodePath(\"..\")", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0")),
                [-1, -1, 1, 0, -1, 1, 3, 1, 0]
            ),
            BundledEmptyRootNameFailure(),
            OneInstanceFailure(
                "a bundled node named ..",
                SceneHoldingBundled(Bundled("\"Root\", \"Node\", \"..\"", "", 2, "-1, -1, 1, 0, -1, 0, 0, 0, 0, 1, 2, -1, 0, 0")),
                NodeNameRefusal("..")
            ),
            OneInstanceFailure(
                "a bundled node with an empty name",
                SceneHoldingBundled(Bundled("\"Root\", \"Node2D\", \"\"", "", 2, "-1, -1, 1, 0, -1, 0, 0, 0, -1, 1, 2, -1, 0, 0")),
                NodeNameRefusal("")
            )
        );
    }

    // A _bundled whose root was never named keeps the empty name a save writes, and a document that holds it previews.
    private static string BundledEmptyRootNameFailure()
    {
        const string scene = OutFolder + "bundled_unnamed_root.tscn";
        return WithOutFile(
            scene,
            SceneHoldingBundled(Bundled("\"\", \"Node2D\"", "", 1, "-1, -1, 1, 0, -1, 0, 0")),
            () => WithPreview(InstancingScene(scene), PreviewPath, scriptsRequested: false, root => HasNode(root, "Inst"))
        );
    }

    // An array of two paths the root and two other nodes share: the root has both emptied, the others the second alone.
    private static string BundledSharedArrayFailure()
    {
        const string what = "an array of paths the root shares";
        string text = SceneHoldingBundled(
            Bundled(
                "\"Root\", \"Node\", \"metadata/p\", \"A\", \"B\"",
                "[NodePath(\"..\"), NodePath(\"../..\")]",
                3,
                "-1, -1, 1, 0, -1, 1, 2, 0, 0, 0, 0, 1, 3, -1, 1, 2, 0, 0, 1, 0, 1, 4, -1, 1, 2, 0, 0"
            )
        );
        return Failures(
            StrippedBundledNodesFailure(what, text, [-1, -1, 1, 0, -1, 1, 2, 1, 0, 0, 0, 1, 3, -1, 1, 2, 2, 0, 1, 0, 1, 4, -1, 1, 2, 2, 0]),
            StrippedBundledVariantsFailure(what, text, PathPair("..", "../.."), PathPair("", ""), PathPair("..", ""))
        );
    }

    private static GodotArray PathPair(string first, string second) => new([new GodotNodePath(first), new GodotNodePath(second)], elementType: null);

    // A child that names ItemList and instances a scene, whose class may be a PopupMenu.
    private static string BundledInstanceItemsFailure() =>
        StrippedBundledNodesFailure(
            "a bundled instance that names ItemList",
            SceneHoldingBundled(
                    Bundled(
                        "\"Root\", \"Node\", \"ItemList\", \"List\", \"items\"",
                        "ExtResource(\"1_i\"), []",
                        2,
                        "-1, -1, 1, 0, -1, 0, 0, 0, 0, 2, 3, 0, 1, 4, 1, 0"
                    )
                )
                .Replace("[gd_scene format=3]\n\n", "[gd_scene format=3]\n\n" + SceneExt("PackedScene", "list.tscn"), StringComparison.Ordinal),
            [-1, -1, 1, 0, -1, 0, 0, 0, 0, 2, 3, 0, 0, 0]
        );

    // The remote_path of BundledChainPath's B after the strip: the variant it had, or an appended empty path.
    private static string BundledChainFailure(string what, string path, int parentOfB, int typeOfA, bool stays)
    {
        string text = BundledChainPath(path, parentOfB, typeOfA);
        int variant = stays ? 0 : 1;
        GodotValue[] variants = stays ? [new GodotNodePath(path)] : [new GodotNodePath(path), new GodotNodePath("")];
        return Failures(
            StrippedBundledNodesFailure(what, text, [-1, -1, 1, 0, -1, 0, 0, 0, 0, typeOfA, 2, -1, 0, 0, parentOfB, 0, 4, 3, -1, 1, 5, variant, 0]),
            StrippedBundledVariantsFailure(what, text, variants)
        );
    }

    // Two children of the root that share a variant which leaves from both.
    private static string BundledSiblingsFailure()
    {
        const string what = "two nodes that share a path";
        string text = SceneHoldingBundled(
            Bundled(
                "\"Root\", \"RemoteTransform2D\", \"remote_path\", \"A\", \"B\"",
                "NodePath(\"../..\")",
                3,
                "-1, -1, 1, 0, -1, 0, 0, 0, 0, 1, 3, -1, 1, 2, 0, 0, 0, 0, 1, 4, -1, 1, 2, 0, 0"
            )
        );
        return Failures(
            StrippedBundledNodesFailure(what, text, [-1, -1, 1, 0, -1, 0, 0, 0, 0, 1, 3, -1, 1, 2, 1, 0, 0, 0, 1, 4, -1, 1, 2, 1, 0]),
            StrippedBundledVariantsFailure(what, text, new GodotNodePath("../.."), new GodotNodePath(""))
        );
    }

    // The variants of the one _bundled in the text the strip writes from the scene, in order.
    private static string StrippedBundledVariantsFailure(string what, string text, params GodotValue[] expected)
    {
        string written = TscnWriter.Write(XscnPreviewScene.WithoutScripts(TscnReader.Read(text)));
        GodotValue? variants = TscnReader
            .Read(written)
            .SubResources.SelectMany(sub => sub.Properties)
            .Select(property => property.Value)
            .OfType<GodotDictionary>()
            .SelectMany(bundled => bundled.Entries)
            .FirstOrDefault(entry => entry.Key is GodotString { Value: "variants" })
            ?.Value;
        return variants is GodotArray { Items: var items } && items.SequenceEqual(expected)
            ? ""
            : $"{what}: the stripped _bundled does not have the variants [{string.Join<GodotValue>(", ", expected)}]: \"{Escaped(written)}\"";
    }

    // C270: with scripts allowed, a path that leaves the scene reaches the built node.
    private static string AnAllowedPreviewKeepsAPathThatLeaves()
    {
        const string document =
            $"<Node2D {PreviewWorldNamespace} Name=\"Root\">\n  <RemoteTransform2D Name=\"Remote\" RemotePath=\"../../..\" />\n</Node2D>\n";
        using var previous = new PreviewSettingScope();
        ProjectSettings.SetSetting(PreviewScriptsSetting, true);
        return WithPreview(
            document,
            PreviewPath,
            scriptsRequested: true,
            root =>
            {
                string? path = root.GetNodeOrNull<RemoteTransform2D>("Remote")?.RemotePath.ToString();
                return path == "../../.." ? "" : $"the built RemoteTransform2D has the path \"{path}\"";
            }
        );
    }

    // C271: a RemoteTransform2D of a shown preview moves no node beside the preview's viewport, which stands for the scene
    // the user has open.
    private async Task<string> AScriptsOffPreviewMovesNoNodeAroundIt()
    {
        var victim = new Node2D { Name = "PreviewVictim" };
        AddChild(victim);
        try
        {
            return Failures(
                await VictimMovedFailure("a relative path", MovingScene("../../../PreviewVictim"), victim),
                await VictimMovedFailure("an absolute path", MovingScene(victim.GetPath().ToString()), victim),
                await VictimMovedFailure("a node renamed by an override", InstancingNode2D("preview_move_renamed.tscn"), victim),
                await VictimMovedFailure("a node renamed by its name property", InstancingNode2D("preview_move_name.tscn"), victim),
                await VictimMovedFailure("a node moved up the tree", InstancingNode2D("preview_move_items.tscn"), victim)
            );
        }
        finally
        {
            victim.Free();
        }
    }

    // A document with a RemoteTransform2D at (50, 50) with the path.
    private static string MovingScene(string path) =>
        $"<Node2D {PreviewWorldNamespace} Name=\"Root\">\n"
        + $"  <RemoteTransform2D Name=\"Remote\" Position=\"50, 50\" RemotePath=\"{path}\" />\n"
        + "</Node2D>\n";

    // A document whose Node2D root instances the case, which holds such a RemoteTransform2D of its own.
    private static string InstancingNode2D(string caseFile) =>
        $"<Node2D {PreviewWorldNamespace} Name=\"Root\">\n  <x:Instance Scene=\"{CasesPath}{caseFile}\" Name=\"Inst\" />\n</Node2D>\n";

    // Shows the document, and fails when the victim is no longer at (0, 0) after it.
    private async Task<string> VictimMovedFailure(string what, string document, Node2D victim)
    {
        victim.Position = Vector2.Zero;
        string failure = await PreviewWorldFailure(what, document, _ => "", scripts: false);
        return Failures(failure, victim.Position == Vector2.Zero ? "" : $"{what} moved the node beside the preview to {victim.Position}");
    }
}
