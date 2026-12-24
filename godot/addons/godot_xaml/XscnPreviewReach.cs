using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Godot;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.Addon;

/// <summary>
/// The properties that would let a document previewed with scripts off act on the editor around the picture, load project
/// code or keep processing, which the strip drops or overrides: a resource registered under a project path, which the
/// editor's next scene save writes over the project's file; a native popup, dialog or menu; a window that blocks its
/// parent's input; a tray icon; the XR server's scale; a camera; the shader globals; a VisualShader's preview values;
/// a visual shader's copy for each scene; sound; the scenes, folders and files a node opens as it is set or duplicated; a
/// node's own process mode, an XRCamera3D's Always mode overridden to Inherit; an AnimationTree's anim_player, from which
/// Godot sets its root_node to a path made with unique names; and a PopupMenu's old items, which would move a built node
/// (<see cref="XscnPreviewPaths"/>).
/// </summary>
/// <remarks>
/// The engine's side, 4.7.2 and 4.8:
/// <list type="bullet">
/// <item>Resource::set_path registers the object under its path (core/io/resource.cpp:79-111), and the scene save writes
/// every edited resource with a res:// path (editor/editor_node.cpp, _save_external_resources).</item>
/// <item>PopupMenu.prefer_native_menu (scene/gui/popup_menu.cpp:2985, 4.8 :3101) and MenuBar.prefer_global_menu
/// (scene/gui/menu_bar.cpp:854, 4.8 :871) bind outside the tree as they are set, so a write is removed, not only followed
/// by a safe one. PopupMenu.system_menu_id binds the popup to the editor's own system menu as it enters the tree
/// (scene/gui/popup_menu.cpp:1496, 4.8 :1578), and freeing the preview can then clear the editor's menus on macOS.</item>
/// <item>In a sandboxed editor a FileDialog set visible opens the system's dialog whatever its use_native_dialog says, already
/// during the load (scene/gui/file_dialog.cpp:242, _should_use_native_popup).</item>
/// <item>An exclusive child blocks its parent window's input (scene/main/window.cpp:2007, 4.8 :2067), and AcceptDialog is
/// exclusive by default (scene/gui/dialogs.cpp:472).</item>
/// <item>XROrigin3D.world_scale sets the XR server's (scene/3d/xr/xr_nodes.cpp:733, 4.8 :848).</item>
/// <item>ShaderGlobalsOverride takes params/* (scene/main/shader_globals_override.cpp:37-48).</item>
/// <item>A VisualShader's preview_params/{name} text goes to str_to_var in its _set when Godot runs as the editor
/// (modules/visual_shader/visual_shader.cpp:1801, 4.8 :1463), so Resource("res://evil.gd") there loads a project script;
/// they are the shader editor's own preview values, so dropping them changes no picture.</item>
/// <item>A resource with resource_local_to_scene on an instance's root and one of the same class that its scene has on the
/// same property are merged: the first's properties are set on the second's copy one by one
/// (scene/resources/packed_scene.cpp:92-127, 4.8 :157-193). A visual shader cannot replace a node at a place that has one,
/// so a node's keys would land on a node of another class, which 4.7 casts without a check
/// (modules/visual_shader/visual_shader.cpp:1838-1848). No visual shader, group or node of either keeps it.</item>
/// <item>4.8's audio players start unless they are part of the edited scene
/// (scene/audio/audio_stream_player_internal.cpp:102).</item>
/// <item>A node's own process_mode outranks its disabled parent's: Node::_can_process reads the node's own mode first
/// (scene/main/node.cpp:911), so a write would let the node process in a paused preview.</item>
/// <item>XRCamera3D sets its own process mode to Always in 4.8 (scene/3d/xr/xr_nodes.cpp:338), so a child whose mode is
/// Inherit takes the camera as its process owner instead of the disabled viewport; writing process_mode Inherit lets the
/// viewport's disabled mode reach both.</item>
/// <item>An AnimationTree with an anim_player sets its own root_node to a path made with unique names as it enters the tree
/// (scene/animation/animation_tree.cpp:1017-1019, 4.8 :1012-1022). A document can choose a unique node's owner so that
/// this path leads above the preview. A preview's animation is inactive, so no picture changes.</item>
/// <item>MultiplayerSpawner's _spawnable_scenes asks ResourceLoader::exists about each path in the editor
/// (modules/multiplayer/multiplayer_spawner.cpp:100-105, 149-153), which parses the path's .remap, and a Resource() value
/// there loads at once. Its getter of scenes/N asks for the path's uid (:58-67, ResourceUID::path_to_uid), for which the
/// editor asks every loader (ResourceLoader::get_resource_uid, core/io/resource_loader.cpp): the importer parses the path's
/// .import, where a Resource() value loads, and the text loader opens the path. SceneState::instantiate calls that getter for
/// an Array or Dictionary value (scene/resources/packed_scene.cpp). With _spawnable_scene_count dropped too the list stays
/// empty, so every scenes/N fails its bounds check in the setter and the getter, and stays as written.</item>
/// <item>FileDialog's current_dir, current_path and root_subfolder go to the folder as they are set, a network share included
/// (scene/gui/file_dialog.cpp, set_current_dir, set_current_path, set_root_subfolder), and current_path expands %VAR% and ~
/// first (OS::expand_path), so no test of the text answers for it.</item>
/// <item>Node::duplicate loads the node's scene_file_path (scene/main/node.cpp).</item>
/// <item>PopupMenu's items, its property of Godot 3, sets each item's submenu by a path and takes the submenus it had out of
/// the menu (scene/gui/popup_menu.cpp:3356-3392, 3163-3176, 4.8 :3472-3509, 3279-3292); a submenu with no parent becomes a
/// child of the menu that names it (:2400-2403, 4.8 :2511-2514), so a node and all below it can move up the tree. A path
/// Godot made itself before the move, as BoneAttachment3D::_update_external_skeleton_cache does
/// (scene/3d/bone_attachment_3d.cpp), would then climb too far.</item>
/// </list>
/// </remarks>
internal static class XscnPreviewReach
{
    private const string AutoplayProperty = "autoplay";
    private const string VisibleProperty = "visible";
    private const string StatusIndicatorClass = "StatusIndicator";
    private const string FileDialogClass = "FileDialog";
    private const string ItemsProperty = "items";
    private const string PopupMenuClass = "PopupMenu";

    // ShaderGlobalsOverride's properties, one per shader global.
    private const string ShaderGlobalPrefix = "params/";

    // VisualShader's preview value properties, one per previewed parameter.
    private const string PreviewParamsPrefix = "preview_params/";

    // Resource's property that gives each instance of a scene a copy of its own.
    private const string LocalToSceneProperty = "resource_local_to_scene";

    private static readonly ImmutableHashSet<string> ResourceNames = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "resource_path",
        "camera_is_active"
    );

    // No core class but the one meant has a property of these names, apart from process_mode and scene_file_path, which every
    // node has, so they go from a node of any class.
    private static readonly ImmutableHashSet<string> NodeNames = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "force_native",
        "use_native_dialog",
        "prefer_native_menu",
        "system_menu_id",
        "prefer_global_menu",
        "exclusive",
        "world_scale",
        "camera_is_active",
        "playing",
        "process_mode",
        "anim_player",
        "_spawnable_scenes",
        "_spawnable_scene_count",
        "current_dir",
        "current_path",
        "root_subfolder",
        "scene_file_path"
    );

    // The classes whose autoplay starts a stream. An AnimatedSprite2D or AnimatedSprite3D has an autoplay too, and keeps it.
    private static readonly ImmutableArray<string> StreamPlayerClasses =
    [
        "AudioStreamPlayer",
        "AudioStreamPlayer2D",
        "AudioStreamPlayer3D",
        "VideoStreamPlayer",
    ];

    // Each class with a default, or a write of the document, to override, and the value written on it, in this order.
    private static readonly ImmutableArray<(string Class, TscnProperty Property)> SafeValues =
    [
        ("Window", new TscnProperty("exclusive", new GodotBool(false))),
        (StatusIndicatorClass, new TscnProperty(VisibleProperty, new GodotBool(false))),
        ("MenuBar", new TscnProperty("prefer_global_menu", new GodotBool(false))),
        ("XRCamera3D", new TscnProperty("process_mode", new GodotInt(0))),
    ];

    /// <summary>
    /// A test seam in front of <c>OS.IsSandboxed</c>: whether the editor runs in a sandbox, or null to ask Godot. Set only by
    /// the checks, which put it back.
    /// </summary>
    internal static Func<bool>? SandboxProbe { get; set; }

    /// <summary>Whether a resource's property of the name stays.</summary>
    /// <param name="type">The resource's class, or null when the text names none.</param>
    /// <param name="name">The property's name.</param>
    /// <returns>False for a property to drop.</returns>
    internal static bool KeepsOnResource(string? type, string name) =>
        !ResourceNames.Contains(name)
        && !name.StartsWith(PreviewParamsPrefix, StringComparison.Ordinal)
        && !(name == LocalToSceneProperty && XscnPreviewVisualShaders.Covers(type));

    /// <summary>Whether a node's property of the name stays, or its name in the node's node_paths.</summary>
    /// <param name="type">The class the node names, or null when it names none.</param>
    /// <param name="instanced">Whether the node has an instance, a placeholder or a base scene, which says its class.</param>
    /// <param name="name">The property's name.</param>
    /// <returns>False for a property to drop.</returns>
    internal static bool KeepsOnNode(string? type, bool instanced, string? name) =>
        name switch
        {
            null => true,
            AutoplayProperty => !StreamPlayerClasses.Any(player => MayBe(type, player)),
            VisibleProperty => KeepsVisible(type),
            ItemsProperty => KeepsItems(type, instanced),
            _ => !NodeNames.Contains(name) && !name.StartsWith(ShaderGlobalPrefix, StringComparison.Ordinal),
        };

    private static bool KeepsVisible(string? type) => !MayBe(type, StatusIndicatorClass) && !(MayBe(type, FileDialogClass) && Sandboxed());

    // An ItemList has an items property of its own (scene/gui/item_list.cpp:2286, 4.8 :2352). A node whose class
    // another scene says may be a PopupMenu whatever class it names, and no value the strip writes later would put a moved
    // node back.
    private static bool KeepsItems(string? type, bool instanced) => type is not null && !instanced && !MayBe(type, PopupMenuClass);

    /// <summary>
    /// The values the strip writes after the node's own. A node that names no class has none: the scene that says its class
    /// has them in its own stripped copy, and <see cref="KeepsOnNode"/> keeps the node from undoing them.
    /// </summary>
    /// <param name="type">The class the node names, or null when it names none.</param>
    /// <returns>The properties, in the order to write them.</returns>
    internal static IEnumerable<TscnProperty> SafeValuesOf(string? type) =>
        SafeValues.Where(safe => MayBe(type, safe.Class)).Select(safe => safe.Property);

    /// <summary>
    /// Hides every StatusIndicator of a built tree. A node that overrides an instance's visible does not say it is a
    /// StatusIndicator, so the text cannot be judged for it. Outside the tree the setter only stores the value
    /// (scene/main/status_indicator.cpp, set_visible), so this comes before the tree is shown.
    /// </summary>
    /// <param name="root">The root of the tree, not yet inside a scene tree.</param>
    internal static void HideStatusIndicators(Node root)
    {
        var pending = new Stack<Node>([root]);
        while (pending.TryPop(out Node? node))
        {
            if (node is StatusIndicator indicator)
            {
                indicator.Visible = false;
            }

            for (int index = 0; index < node.GetChildCount(includeInternal: true); index++)
            {
                pending.Push(node.GetChild(index, includeInternal: true));
            }
        }
    }

    private static bool Sandboxed() => SandboxProbe?.Invoke() ?? OS.IsSandboxed();

    // Whether Godot may make a node of the base class from the class the text names. One nothing here knows may be an old
    // name that Godot maps to another class as it loads (ClassDB::add_compatibility_class).
    private static bool MayBe(string? type, string baseClass) => type is not null && XscnPreviewReferences.Inherits(type, baseClass) != false;
}
