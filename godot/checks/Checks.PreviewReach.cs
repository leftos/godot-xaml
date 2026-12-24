using System;
using System.Linq;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.AddonChecks;

// The checks of what a preview with scripts off keeps out of the editor around it (XscnPreviewReach).
public partial class Checks
{
    private const string ReachHeader = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node\"]\n\n";

    // A scene that instances another as Held, before an override of a node in it.
    private const string ReachInstance =
        "[gd_scene format=3]\n\n[ext_resource type=\"PackedScene\" path=\""
        + CasesPath
        + "preview_inst_builtin.xscn\" id=\"1_i\"]\n\n[node name=\"Root\" type=\"Node\"]\n\n"
        + "[node name=\"Held\" parent=\".\" instance=ExtResource(\"1_i\")]\n\n";

    private static readonly TscnProperty NotExclusive = new("exclusive", new GodotBool(false));

    private static readonly TscnProperty NotGlobalMenu = new("prefer_global_menu", new GodotBool(false));

    private static readonly TscnProperty NotVisible = new("visible", new GodotBool(false));

    private static readonly TscnProperty InheritedProcessMode = new("process_mode", new GodotInt(0));

    // A typed node Target with the property lines, its node_paths naming the paths when there are any.
    private static string ReachTyped(string type, string lines, params string[] paths) =>
        ReachHeader + $"[node name=\"Target\" type=\"{type}\" parent=\".\"{ReachPaths(paths)}]\n{lines}";

    // The same for an override of a node of an instanced scene, whose class the text does not name.
    private static string ReachUntyped(string lines, params string[] paths) =>
        ReachInstance + $"[node name=\"Target\" parent=\"Held\"{ReachPaths(paths)}]\n{lines}";

    private static string ReachPaths(string[] paths) =>
        paths.Length == 0 ? "" : $" node_paths=PackedStringArray({string.Join(", ", paths.Select(path => $"\"{path}\""))})";

    // C254: a resource_path in a previewed document, or in a file it names, puts no resource in Godot's cache under the
    // path it claims, which the editor's next scene save would write over the project's file.
    private static string APreviewRegistersNoResourceUnderAProjectPath()
    {
        const string document =
            "<Node xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" Name=\"Root\">\n"
            + "  <x:Resources>\n"
            + "    <Gradient x:Key=\"G\">\n"
            + "      <x:Prop Name=\"resource_path\" Value='\"res://preview_claimed.tres\"' />\n"
            + "    </Gradient>\n"
            + "  </x:Resources>\n"
            + "  <x:Prop Name=\"metadata/g\" Value='SubResource(\"G\")' />\n"
            + "</Node>\n";
        const string resource = OutFolder + "claiming.tres";
        const string scene = OutFolder + "claiming.tscn";
        return Failures(
            ClaimedPathFailure("an x:Resources entry", document, "res://preview_claimed.tres"),
            WithOutFile(
                resource,
                "[gd_resource type=\"Resource\" format=3]\n\n"
                    + ClaimingGradient("res://preview_claimed_by_resource.tres")
                    + "[resource]\nmetadata/g = SubResource(\"G\")\n",
                () => ClaimedPathFailure("a referenced .tres", ReferencingResource(resource), "res://preview_claimed_by_resource.tres")
            ),
            WithOutFile(
                scene,
                "[gd_scene format=3]\n\n"
                    + ClaimingGradient("res://preview_claimed_by_scene.tres")
                    + "[node name=\"Root\" type=\"Node\"]\nmetadata/g = SubResource(\"G\")\n",
                () => ClaimedPathFailure("an instanced .tscn", InstancingScene(scene), "res://preview_claimed_by_scene.tres")
            )
        );
    }

    private static string ClaimingGradient(string path) => $"[sub_resource type=\"Gradient\" id=\"G\"]\nresource_path = \"{path}\"\n\n";

    private static string ClaimedPathFailure(string what, string text, string path) =>
        Labeled(
            what,
            WithPreview(
                text,
                PreviewPath,
                scriptsRequested: false,
                _ => ResourceLoader.HasCached(path) ? $"{path} is cached while the preview lives" : ""
            )
        );

    // C255: each property that acts on the editor, opens a file or a folder or keeps a node processing leaves a node of the class that has it and a
    // node whose class another scene says, in the values and in node_paths; camera_is_active leaves its resource too, and
    // visible a FileDialog in a sandboxed editor; resource_local_to_scene leaves a visual shader and its nodes alone.
    private static string AStripDropsWhatReachesTheEditor()
    {
        (string Name, string Type, string Value, TscnProperty[] Written)[] rows =
        [
            ("force_native", "Window", "true", [NotExclusive]),
            ("use_native_dialog", "FileDialog", "true", [NotExclusive]),
            ("prefer_native_menu", "PopupMenu", "true", [NotExclusive]),
            ("system_menu_id", "PopupMenu", "1", [NotExclusive]),
            ("prefer_global_menu", "MenuBar", "true", [NotGlobalMenu]),
            ("exclusive", "Window", "true", [NotExclusive]),
            ("world_scale", "XROrigin3D", "2.0", []),
            ("camera_is_active", "Node", "true", []),
            ("playing", "AudioStreamPlayer", "true", []),
            ("process_mode", "Node", "3", []),
            ("_spawnable_scenes", "MultiplayerSpawner", "PackedStringArray(\"res://x.tscn\")", []),
            ("_spawnable_scene_count", "MultiplayerSpawner", "1", []),
            ("current_dir", "FileDialog", "\"//host/x\"", [NotExclusive]),
            ("current_path", "FileDialog", "\"//host/x\"", [NotExclusive]),
            ("root_subfolder", "FileDialog", "\"//host/x\"", [NotExclusive]),
            ("scene_file_path", "Node", "\"res://x.tscn\"", []),
            ("params/tint", "ShaderGlobalsOverride", "1.0", []),
            ("autoplay", "AudioStreamPlayer", "true", []),
            ("autoplay", "AudioStreamPlayer2D", "true", []),
            ("autoplay", "AudioStreamPlayer3D", "true", []),
            ("autoplay", "VideoStreamPlayer", "true", []),
        ];
        return Failures([
            .. rows.Select(row =>
                ReachRowFailure($"{row.Name} on {row.Type}", ReachTyped(row.Type, $"{row.Name} = {row.Value}\n", row.Name), row.Written)
            ),
            .. rows.Select(row => ReachRowFailure($"{row.Name} on an override", ReachUntyped($"{row.Name} = {row.Value}\n", row.Name))),
            StrippedSubResourceFailure(
                "camera_is_active on a CameraTexture",
                ReachSubResource("CameraTexture", "camera_is_active = true\ncamera_feed_id = 1\n"),
                new TscnProperty("camera_feed_id", new GodotInt(1))
            ),
            StrippedSubResourceFailure(
                "preview_params/x on a VisualShader",
                ReachSubResource("VisualShader", "preview_params/x = \"Resource(\\\"res://evil.gd\\\")\"\nmode = 1\n"),
                new TscnProperty("mode", new GodotInt(1))
            ),
            LocalToSceneFailure("VisualShader"),
            LocalToSceneFailure("VisualShaderNodeFloatConstant"),
            LocalToSceneFailure("ShaderMaterial", new TscnProperty("resource_local_to_scene", new GodotBool(true))),
            LocalToSceneFailure("ViewportTexture", new TscnProperty("resource_local_to_scene", new GodotBool(true))),
            WithSandbox(true, SandboxedFileDialogFailure),
            WithSandbox(false, UnsandboxedFileDialogFailure),
        ]);
    }

    private static string LocalToSceneFailure(string type, params TscnProperty[] expected) =>
        StrippedSubResourceFailure($"resource_local_to_scene on a {type}", ReachSubResource(type, "resource_local_to_scene = true\n"), expected);

    // Runs the check with the strip told whether the editor is sandboxed.
    private static string WithSandbox(bool sandboxed, Func<string> check)
    {
        XscnPreviewReach.SandboxProbe = () => sandboxed;
        try
        {
            return Labeled(sandboxed ? "sandboxed" : "not sandboxed", check());
        }
        finally
        {
            XscnPreviewReach.SandboxProbe = null;
        }
    }

    private static string SandboxedFileDialogFailure() =>
        Failures(
            ReachRowFailure("visible on FileDialog", ReachTyped("FileDialog", "visible = true\n", "visible"), NotExclusive),
            StrippedBundledNodesFailure("a bundled visible FileDialog", BundledFileDialog, [-1, -1, 1, 0, -1, 1, 3, 1, 0]),
            ReachRowFailure("visible on Control", ReachTyped("Control", "visible = true\n"), new TscnProperty("visible", new GodotBool(true)))
        );

    private static string UnsandboxedFileDialogFailure() =>
        Failures(
            ReachRowFailure(
                "visible on FileDialog",
                ReachTyped("FileDialog", "visible = true\n"),
                new TscnProperty("visible", new GodotBool(true)),
                NotExclusive
            ),
            StrippedBundledNodesFailure("a bundled visible FileDialog", BundledFileDialog, [-1, -1, 1, 0, -1, 2, 2, 0, 3, 1, 0])
        );

    // A scene that holds a _bundled of one FileDialog set visible.
    private static string BundledFileDialog =>
        SceneHoldingBundled(Bundled("\"Root\", \"FileDialog\", \"visible\"", "true", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0"));

    // The Target of the stripped text has exactly the properties, and no node_paths.
    private static string ReachRowFailure(string what, string text, params TscnProperty[] expected) =>
        Failures(StrippedPropertiesFailure(what, text, "Target", expected), StrippedPathsFailure(what, text, "Target"));

    private static string ReachSubResource(string type, string lines) =>
        $"[gd_scene format=3]\n\n[sub_resource type=\"{type}\" id=\"R\"]\n{lines}\n"
        + "[node name=\"Root\" type=\"Node\"]\nmetadata/r = SubResource(\"R\")\n";

    // The properties of the one sub-resource in the text the strip writes from the scene, in order.
    private static string StrippedSubResourceFailure(string what, string text, params TscnProperty[] expected)
    {
        string written = TscnWriter.Write(XscnPreviewScene.WithoutScripts(TscnReader.Read(text)));
        TscnProperty[] properties = [.. TscnReader.Read(written).SubResources.SelectMany(sub => sub.Properties)];
        return properties.SequenceEqual(expected)
            ? ""
            : $"{what}: the sub-resource has [{PropertiesText(properties)}], not [{PropertiesText(expected)}]: \"{Escaped(written)}\"";
    }

    // C256: a possible Window, StatusIndicator or MenuBar ends with the one value that keeps it out of the editor, an
    // XRCamera3D with process_mode Inherit, and a node whose class another scene says has none written and keeps its own
    // visible.
    private static string AStripWritesSafeWindowAndMenuValues()
    {
        var title = new TscnProperty("title", new GodotString("t"));
        return Failures(
            ReachRowFailure("an exclusive Window", ReachTyped("Window", "exclusive = true\ntitle = \"t\"\n"), title, NotExclusive),
            ReachRowFailure("an exclusive AcceptDialog", ReachTyped("AcceptDialog", "exclusive = true\ntitle = \"t\"\n"), title, NotExclusive),
            ReachRowFailure(
                "a visible StatusIndicator",
                ReachTyped("StatusIndicator", "visible = true\ntooltip = \"t\"\n", "visible"),
                new TscnProperty("tooltip", new GodotString("t")),
                NotVisible
            ),
            ReachRowFailure("a MenuBar with no property", ReachTyped("MenuBar", ""), NotGlobalMenu),
            ReachRowFailure(
                "a MenuBar that prefers the global menu",
                ReachTyped("MenuBar", "prefer_global_menu = true\nflat = true\n"),
                new TscnProperty("flat", new GodotBool(true)),
                NotGlobalMenu
            ),
            ReachRowFailure("an XRCamera3D with no property", ReachTyped("XRCamera3D", ""), InheritedProcessMode),
            ReachRowFailure("an XRCamera3D that writes process_mode", ReachTyped("XRCamera3D", "process_mode = 3\n"), InheritedProcessMode),
            ReachRowFailure(
                "an untyped override",
                ReachUntyped("exclusive = true\nprefer_global_menu = true\nvisible = true\n"),
                new TscnProperty("visible", new GodotBool(true))
            )
        );
    }

    // C257: the same rules in a _bundled, whose appended names and values come after the scene's own.
    private static string ABundledStripFollowsTheSameRules()
    {
        const string subResource = "[sub_resource type=\"PackedScene\" id=\"PackedScene_b\"]\n_bundled = ";
        const string node = "\n\n[node name=\"Root\" type=\"Control\"]\n";
        string header = "[gd_scene format=3]\n\n" + subResource;
        return Failures(
            StrippedBundledNodesFailure(
                "a bundled Window that writes exclusive",
                header + Bundled("\"Root\", \"Window\", \"exclusive\", \"title\"", "true, \"t\"", 1, "-1, -1, 1, 0, -1, 2, 2, 0, 3, 1, 0") + node,
                [-1, -1, 1, 0, -1, 2, 3, 1, 4, 2, 0]
            ),
            StrippedBundledNodesFailure(
                "a bundled Window whose exclusive is flagged as a node's path",
                header + Bundled("\"Root\", \"Window\", \"exclusive\"", "NodePath(\".\")", 1, "-1, -1, 1, 0, -1, 1, 1073741826, 0, 0") + node,
                [-1, -1, 1, 0, -1, 1, 3, 1, 0]
            ),
            StrippedBundledNodesFailure(
                "a bundled AudioStreamPlayer that plays",
                header
                    + Bundled(
                        "\"Root\", \"AudioStreamPlayer\", \"autoplay\", \"playing\", \"bus\"",
                        "true, &\"Master\"",
                        1,
                        "-1, -1, 1, 0, -1, 3, 2, 0, 3, 0, 4, 1, 0"
                    )
                    + node,
                [-1, -1, 1, 0, -1, 1, 4, 1, 0]
            ),
            StrippedBundledNodesFailure(
                "a bundled FileDialog that goes to a folder",
                header + Bundled("\"Root\", \"FileDialog\", \"current_dir\"", "\"//host/x\"", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0") + node,
                [-1, -1, 1, 0, -1, 1, 3, 1, 0]
            ),
            StrippedBundledNodesFailure(
                "a bundled MultiplayerSpawner with a scene count",
                header + Bundled("\"Root\", \"MultiplayerSpawner\", \"_spawnable_scene_count\"", "1", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0") + node,
                [-1, -1, 1, 0, -1, 0, 0]
            ),
            StrippedBundledNodesFailure(
                "a bundled untyped root over a base scene",
                "[gd_scene format=3]\n\n"
                    + SceneExt("PackedScene", "base_window.tscn")
                    + subResource
                    + Bundled("\"Root\", \"exclusive\"", "ExtResource(\"1_i\"), true", 1, "-1, -1, 2147483647, 0, -1, 1, 1, 1, 0")
                        .Replace("\"version\"", "\"base_scene\": 0, \"version\"", StringComparison.Ordinal)
                    + node,
                [-1, -1, 2147483647, 0, -1, 0, 0]
            )
        );
    }

    // C258: an instance that turns its scene's StatusIndicator visible again still builds a hidden one, which no rule on
    // the text can give, since the text does not say the node's class.
    private static string ABuiltPreviewShowsNoStatusIndicator()
    {
        const string scene = OutFolder + "indicator.tscn";
        const string document =
            "<Control xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" Name=\"Root\">\n"
            + "  <x:Instance Scene=\""
            + scene
            + "\" Name=\"Inst\">\n"
            + "    <x:Prop Name=\"visible\" Value=\"true\" />\n"
            + "  </x:Instance>\n"
            + "</Control>\n";
        return WithOutFile(
            scene,
            "[gd_scene format=3]\n\n[node name=\"Tray\" type=\"StatusIndicator\"]\n",
            () =>
                WithPreview(
                    document,
                    PreviewPath,
                    scriptsRequested: false,
                    root =>
                        root.GetNodeOrNull("Inst") switch
                        {
                            StatusIndicator { Visible: false } => "",
                            StatusIndicator => "the built StatusIndicator is visible",
                            var other => $"Inst is {other?.GetClass() ?? "missing"}, not a StatusIndicator",
                        }
                )
        );
    }

    // C259: a property that only shares a name with a dropped one stays as written.
    private static string AStripKeepsWhatOnlySharesAName() =>
        Failures(
            ReachRowFailure("a hidden Control", ReachTyped("Control", "visible = false\n"), NotVisible),
            ReachRowFailure(
                "an AnimatedSprite2D with autoplay",
                ReachTyped("AnimatedSprite2D", "autoplay = \"a\"\n"),
                new TscnProperty("autoplay", new GodotString("a"))
            ),
            ReachRowFailure(
                "a FileDialog's current_file",
                ReachTyped("FileDialog", "current_file = \"a.txt\"\n"),
                new TscnProperty("current_file", new GodotString("a.txt")),
                NotExclusive
            ),
            ReachRowFailure(
                "metadata of the names",
                ReachTyped("Node", "metadata/playing = true\nmetadata/exclusive = true\n"),
                new TscnProperty("metadata/playing", new GodotBool(true)),
                new TscnProperty("metadata/exclusive", new GodotBool(true))
            ),
            StrippedSubResourceFailure(
                "a Resource's name",
                ReachSubResource("Resource", "resource_name = \"n\"\n"),
                new TscnProperty("resource_name", new GodotString("n"))
            ),
            StrippedSubResourceFailure(
                "a Resource's metadata/preview_params/x",
                ReachSubResource("Resource", "metadata/preview_params/x = 1\n"),
                new TscnProperty("metadata/preview_params/x", new GodotInt(1))
            )
        );

    // C260: with scripts allowed, the document's own value reaches the built node.
    private static string AnAllowedPreviewKeepsThem()
    {
        const string document =
            "<Node xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" Name=\"Root\">\n"
            + "  <Window Name=\"Child\">\n"
            + "    <x:Prop Name=\"exclusive\" Value=\"true\" />\n"
            + "  </Window>\n"
            + "</Node>\n";
        using var previous = new PreviewSettingScope();
        ProjectSettings.SetSetting(PreviewScriptsSetting, true);
        return WithPreview(
            document,
            PreviewPath,
            scriptsRequested: true,
            root => root.GetNodeOrNull("Child") is Window { Exclusive: true } ? "" : "the built Window is not exclusive"
        );
    }
}
