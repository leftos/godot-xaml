## The preview server checks of the editor checks: each returns "" for a pass or why it failed,
## as the plugin's own checks do.
extends RefCounted

# The scene the reload check plays, so the editor builds on run; the plugin names it too.
const MAIN_PATH := "res://fixtures/Main.xscn"
const E13_PATH := "res://fixtures/E13.xscn"
const E13_FRONT := "Front"
const E13_FRONT_COLOR := Color(0, 0, 1, 1)
const E13_SIZE := Vector2i(640, 480)
const SCRIPTED_SCENE_PATH := "res://fixtures/Scripted.tscn"
const SCRIPTED_SCRIPT_PATH := "res://fixtures/Scripted.gd"
const STATIC_INIT_MARKER := "gx_e14_static_init"
const INIT_MARKER := "gx_e14_init"
const SCRIPT_REFUSAL := "is a script that an instance placeholder would load"
const PLACEHOLDER_TEXT_FORMAT := (
	'<Control xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="%s">'
	+ '<InstancePlaceholder Name="Ph" x:InstancePlaceholder="%s" /></Control>'
)
const E17_PATH := "res://fixtures/E17.xscn"
const E17_TEXT_FORMAT := (
	'<Control xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="E17">' + "%s</Control>"
)
# Each class that reaches the editor, with the elements that name it.
const E17_REFUSED := [
	["EditorPlugin", '<EditorPlugin Name="Held" />'],
	[
		"EditorSettings",
		(
			'<x:Resources><EditorSettings x:Key="Held" /></x:Resources>'
			+ '<x:Prop Name="metadata/held" Value="{Held}" />'
		)
	],
	["ProjectSettings", '<ProjectSettings Name="Held" />'],
	[
		"Object(ProjectSettings)",
		'<x:Prop Name="metadata/held" Value=\'Object(ProjectSettings, "script": null)\' />'
	],
]
const E18_PATH := "res://fixtures/E18.xscn"
const E18_TEXT := (
	'<Node3D xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="E18">'
	+ '<GpuParticles3D Name="P" Amount="64" Explosiveness="1" Lifetime="2" '
	+ 'Seed="7" UseFixedSeed="True">'
	+ '<GpuParticles3D.DrawPass1><BoxMesh Size="0.2, 0.2, 0.2"><BoxMesh.Material>'
	+ '<StandardMaterial3D AlbedoColor="1, 0.8, 0.2, 1" ShadingMode="Unshaded" />'
	+ "</BoxMesh.Material></BoxMesh></GpuParticles3D.DrawPass1>"
	+ "<GpuParticles3D.ProcessMaterial>"
	+ '<ParticleProcessMaterial EmissionShape="Sphere" EmissionSphereRadius="1.5" />'
	+ "</GpuParticles3D.ProcessMaterial></GpuParticles3D>"
	+ '<WorldEnvironment Name="World"><WorldEnvironment.Environment>'
	+ '<Environment AmbientLightSource="Disabled" BackgroundMode="Color" '
	+ 'ReflectedLightSource="Disabled" />'
	+ "</WorldEnvironment.Environment></WorldEnvironment>"
	+ '<Camera3D Name="Camera" Current="True" Fov="50" '
	+ 'Transform="Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 6)" /></Node3D>'
)
const E18_2D_TEXT := (
	'<Node2D xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="E18_2D">'
	+ '<GpuParticles2D Name="P" Position="240, 160" Amount="64" Explosiveness="1" '
	+ 'Lifetime="2" FixedFps="0" Seed="7" UseFixedSeed="True">'
	+ "<GpuParticles2D.ProcessMaterial>"
	+ '<ParticleProcessMaterial EmissionShape="Sphere" EmissionSphereRadius="80" />'
	+ "</GpuParticles2D.ProcessMaterial>"
	+ "</GpuParticles2D></Node2D>"
)
const E19_PATH := "res://fixtures/E19.tscn"
const E19_DOC_PATH := "res://fixtures/E19Doc.xscn"
const E19_OLD_PATH := "res://fixtures/E19Old.tres"
const E19_EVIL_PATH := "res://fixtures/E19Evil.gd"
# The same path with a letter escaped, once more for the value text. The rule on paths in text
# reads a file that is not there; Godot's own parse of a preview value reads E19_EVIL_PATH.
const E19_ESCAPED_PATH := "res://fixtures/E19\\\\u0045vil.gd"
const E19_MARKER := "gx_e19_static_init"
const E19_NS := 'xmlns:x="https://github.com/leftos/godot-xaml/format/1"'
const E22_PATH := "res://fixtures/E22.xscn"
const E22_COLOR := Color(1, 0.2, 0.2, 1)
const E22_TEXT := (
	'<Node3D xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="E22">'
	+ '<MeshInstance3D Name="Box"><MeshInstance3D.Mesh><BoxMesh Size="1, 1, 1"><BoxMesh.Material>'
	+ '<StandardMaterial3D AlbedoColor="1, 0.2, 0.2, 1" ShadingMode="Unshaded" />'
	+ "</BoxMesh.Material></BoxMesh></MeshInstance3D.Mesh></MeshInstance3D></Node3D>"
)
const PREVIEW_SETTING := "godot_xaml/preview_server/enabled"
const ALLOW_SCRIPTS_SETTING := "godot_xaml/preview_server/allow_scripts"
const DISCOVERY_FRAMES := 120
const COLOR_TOLERANCE := 0.02
const PreviewClient := preload("res://addons/editor_checks/preview_client.gd")
const GuardChecks := preload("res://addons/editor_checks/guard_checks.gd")

# The editor checks plugin, untyped so its own helpers can be called on it.
var guard: GuardChecks
var _checks
var _tree: SceneTree
var _window_baseline := PackedInt32Array()
var _window_changed := false
var _window_seen := PackedInt32Array()
var _leaves_unreadable: Array[String] = []


func _init(checks: EditorPlugin) -> void:
	_checks = checks
	_tree = checks.get_tree()
	guard = GuardChecks.new(checks, self)


func _join(first: String, second: String) -> String:
	return _checks._join(first, second)


func _wait_for(condition: Callable, what: String) -> String:
	return await _checks._wait_for(condition, what)


# The plugin registers both preview settings as bools that are off; only the one that starts the
# server shows without Advanced Settings, since the other lets a preview run project code. A project
# that sets neither saves neither.
func check_preview_settings() -> String:
	var failure := _join(
		_setting_failure(PREVIEW_SETTING, true), _setting_failure(ALLOW_SCRIPTS_SETTING, false)
	)
	var saved := ProjectSettings.save()
	if saved != OK:
		return _join(failure, "ProjectSettings.save returned %s" % error_string(saved))
	var text := FileAccess.get_file_as_string("res://project.godot")
	if text.is_empty():
		return _join(failure, "project.godot cannot be read after the save")
	for setting in [PREVIEW_SETTING, ALLOW_SCRIPTS_SETTING]:
		# The file holds the key without its section's name.
		var key: String = setting.trim_prefix("godot_xaml/")
		if text.contains(key):
			failure = _join(failure, "project.godot holds %s, which nothing set" % key)
	return failure


func _setting_failure(setting: String, basic: bool) -> String:
	if not ProjectSettings.has_setting(setting):
		return "%s is not registered" % setting
	var value = ProjectSettings.get_setting(setting)
	if typeof(value) != TYPE_BOOL or value:
		return "%s is %s, not false" % [setting, var_to_str(value)]
	for property in ProjectSettings.get_property_list():
		if property["name"] != setting:
			continue
		if property["type"] != TYPE_BOOL:
			return "%s is listed as %s, not bool" % [setting, type_string(property["type"])]
		var listed_basic: bool = property["usage"] & PROPERTY_USAGE_EDITOR_BASIC_SETTING != 0
		if listed_basic != basic:
			return "%s is listed as basic: %s, not %s" % [setting, listed_basic, basic]
		return ""
	return "%s is not in the property list" % setting


# Reloads the assembly while the server runs: the old server stops with its connections, port and
# discovery file, a new one starts on its own, and the setting still turns it off and on.
func check_preview_reload() -> String:
	EditorInterface.open_scene_from_path(MAIN_PATH)
	var opened := "%s to be the edited scene" % MAIN_PATH
	var failure := await _wait_for(Callable(_checks, "_edited_is").bind(MAIN_PATH), opened)
	if not failure.is_empty():
		return failure
	ProjectSettings.set_setting(PREVIEW_SETTING, true)
	var held := PreviewClient.new(_tree)
	failure = await _reload_session(held)
	held.close()
	ProjectSettings.set_setting(PREVIEW_SETTING, false)
	var left := await _wait_discovery_file(false)
	if not left.is_empty():
		failure = _join(failure, "the discovery file %s is still there with the setting off" % left)
	return failure


func _reload_session(held: PreviewClient) -> String:
	var old_file := await _wait_discovery_file(true)
	if old_file.is_empty():
		return _no_discovery_file()
	var connected := await _preview_connect(held, old_file)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return "before the reload: %s" % failure
	failure = await guard.guarded_render_failure(held, 2, "before the reload")
	failure = _join(failure, guard.guard_failure(true, "before the reload"))
	if failure.is_empty():
		failure = await _checks._rebuild_on_run()
	if not failure.is_empty():
		return failure
	var old_name := old_file.get_file()
	var renewed := func(): return not _discovery_file_except(old_name).is_empty()
	var what := "a discovery file for pid %d other than %s" % [OS.get_process_id(), old_name]
	failure = await _wait_for(renewed, what)
	if not failure.is_empty():
		return failure
	var new_file := _discovery_file_except(old_name)
	# The state after a reload, however it came about; the render on the new server then shows the
	# loader added.
	failure = guard.guard_failure(false, "after the reload, before any render on the new server")
	var renewal := await _renewed_server_failure(held, old_file, connected["info"], new_file)
	failure = _join(failure, renewal)
	return _join(failure, await _setting_followed_failure())


func _renewed_server_failure(
	held: PreviewClient, old_file: String, old_info: Dictionary, new_file: String
) -> String:
	var failure := ""
	if FileAccess.file_exists(old_file):
		failure = "the old discovery file %s is still there" % old_file
	var info = JSON.parse_string(FileAccess.get_file_as_string(new_file))
	if not info is Dictionary:
		return _join(failure, "the discovery file %s holds no JSON object" % new_file)
	if info["token"] == old_info["token"]:
		failure = _join(failure, "the new discovery file's token is the old one")
	if int(info["pid"]) != OS.get_process_id():
		failure = _join(failure, "the new discovery file's pid is %s" % info["pid"])
	var params := {"token": old_info["token"], "project": old_info["project"]}
	var after: Dictionary = await held.request(9, "ping", params)
	var closed: bool = after.has("error") and not after.has("id")
	if not closed or str(after["error"]).begins_with("timed out"):
		failure = _join(failure, "the held connection got %s, not closed" % _describe_reply(after))
	var fresh := PreviewClient.new(_tree)
	var connected := await _preview_connect(fresh, new_file)
	var new_failure: String = connected["failure"]
	if not new_failure.is_empty():
		failure = _join(failure, "the new server: %s" % new_failure)
	else:
		failure = _join(failure, await guard.guarded_render_failure(fresh, 2, "on the new server"))
		failure = _join(failure, guard.guard_failure(true, "after a render on the new server"))
	fresh.close()
	return _join(failure, await _old_port_failure(int(old_info["port"]), int(info["port"])))


func _old_port_failure(old_port: int, new_port: int) -> String:
	if new_port == old_port:
		_checks._emit(
			"NOTE E16 the new port equals the old one; the old-port refusal is not checked"
		)
		return ""
	var probe := PreviewClient.new(_tree)
	# On Windows a refused loopback connect stays "connecting" until Godot's
	# network/limits/tcp/connect_timeout_seconds runs out (winsock's WSAEALREADY maps to in
	# progress, and the stream peer turns to STATUS_ERROR only at the timeout), so a gone listener
	# is seen at that timeout, while a live one on loopback connects at once.
	var refused: String = await probe.open(old_port)
	probe.close()
	if refused.is_empty():
		return "port %d of the stopped server still accepts a connection" % old_port
	return ""


func _setting_followed_failure() -> String:
	ProjectSettings.set_setting(PREVIEW_SETTING, false)
	var left := await _wait_discovery_file(false)
	if not left.is_empty():
		return "after the reload the setting off left the discovery file %s" % left
	ProjectSettings.set_setting(PREVIEW_SETTING, true)
	if (await _wait_discovery_file(true)).is_empty():
		return "after the reload the setting back on wrote no discovery file"
	return ""


# Turns the preview server on, renders E13.xscn at 320x240 at scale 2 over a loopback client, then
# a broken text of it, which answers the first image again, stale; then turns the server off.
func check_preview_image() -> String:
	return await _with_preview(_preview_session)


# A placeholder to a scripted .tscn previews from its stripped copy: nothing of the scene's script
# runs, neither its static initializer nor its constructor.
func check_preview_placeholder_strip() -> String:
	var failure := _placeholder_precondition()
	if not failure.is_empty():
		return failure
	var text := PLACEHOLDER_TEXT_FORMAT % ["E14", SCRIPTED_SCENE_PATH]
	var session := _placeholder_session.bind("res://fixtures/E14.xscn", text, true)
	return _join(await _with_preview(session), _placeholder_markers_failure("after the render"))


# A placeholder to a .gd is refused with GXC0121, and the script does not load.
func check_preview_placeholder_script() -> String:
	var failure := _placeholder_precondition()
	if not failure.is_empty():
		return failure
	var text := PLACEHOLDER_TEXT_FORMAT % ["E15", SCRIPTED_SCRIPT_PATH]
	var session := _placeholder_session.bind("res://fixtures/E15.xscn", text, false)
	return _join(await _with_preview(session), _placeholder_markers_failure("after the render"))


# A preview refuses a class that reaches the editor, naming it, and still renders a plain scene
# after.
func check_preview_class_refusals() -> String:
	return await _with_preview(_class_refusal_session)


func _class_refusal_session(client: PreviewClient, discovery: String) -> String:
	var connected := await _preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	var id := 2
	for refused in E17_REFUSED:
		var reply := await _render_e17(client, id, refused[1])
		failure = _join(failure, _class_refusal_failure(refused[0], reply))
		id += 1
	var plain := await _render_e17(client, id, '<Button Name="Held" />')
	var result = plain.get("result")
	if not result is Dictionary or result.get("loaded") != true or result.get("stale") != false:
		var got := "the Button scene got %s, not a loaded fresh result" % _describe_reply(plain)
		failure = _join(failure, got)
	return failure


func _render_e17(client: PreviewClient, id: int, elements: String) -> Dictionary:
	var text := E17_TEXT_FORMAT % elements
	var params := {"document": E17_PATH, "text": text, "width": 320, "height": 240}
	return await client.request(id, "render", params)


func _class_refusal_failure(named: String, reply: Dictionary) -> String:
	var result = reply.get("result")
	if result is Dictionary and result.get("loaded") == false:
		for issue in result.get("issues", []):
			if issue.get("code") == "GXC0121" and str(issue.get("message", "")).contains(named):
				return ""
	return "%s got %s, not a GXC0121 refusal naming it" % [named, _describe_reply(reply)]


# With the editor's 3D view drawing first in the frame, a preview still draws its GPU particles,
# 3D and 2D, with fixed_fps 0 on the particles too.
func check_preview_particles_3d() -> String:
	EditorInterface.set_main_screen_editor("3D")
	for _i in 20:
		await _tree.process_frame
	return await _with_preview(_particles_3d_session)


func _particles_3d_session(client: PreviewClient, discovery: String) -> String:
	var connected := await _preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	var fixed_fps := E18_TEXT.replace('Lifetime="2"', 'Lifetime="2" FixedFps="0"')
	failure = await _particle_image_failure(client, 2, "3D particle scene", E18_TEXT)
	failure = _join(
		failure,
		await _particle_image_failure(client, 3, "3D fixed-fps-0 particle scene", fixed_fps)
	)
	return _join(
		failure, await _particle_image_failure(client, 4, "2D particle scene", E18_2D_TEXT)
	)


func _particle_image_failure(client: PreviewClient, id: int, scene: String, text: String) -> String:
	var params := {"document": E18_PATH, "text": text, "width": 480, "height": 320}
	var reply := await client.request(id, "render", params)
	var result = reply.get("result")
	if not result is Dictionary or not result.has("image"):
		return "the %s got %s, not an image" % [scene, _describe_reply(reply)]
	var image := Image.new()
	if image.load_png_from_buffer(Marshalls.base64_to_raw(result["image"])) != OK:
		return "the %s image is no PNG" % scene
	return "the %s shows no particle" % scene if _one_colour(image) else ""


# A 3D scene with no camera shows its box in the middle of the picture.
func check_preview_camera() -> String:
	return await _with_preview(_camera_session)


func _camera_session(client: PreviewClient, discovery: String) -> String:
	var connected := await _preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	var params := {"document": E22_PATH, "text": E22_TEXT, "width": 480, "height": 320}
	var reply := await client.request(2, "render", params)
	var result = reply.get("result")
	if not result is Dictionary or not result.has("image"):
		return "the scene with no camera got %s, not an image" % _describe_reply(reply)
	var image := Image.new()
	if image.load_png_from_buffer(Marshalls.base64_to_raw(result["image"])) != OK:
		return "the image of the scene with no camera is no PNG"
	var center := image.get_size() / 2
	for y in range(center.y - 10, center.y + 10):
		for x in range(center.x - 10, center.x + 10):
			if _same_colour(image.get_pixel(x, y), E22_COLOR):
				return ""
	return (
		"no pixel within 10 of the picture's centre is the box's %s; the centre is %s"
		% [E22_COLOR, image.get_pixelv(center)]
	)


# With the editor on its 3D screen, previews hostile documents, then marks the open scene unsaved
# and saves it: the project's files, the open scene's nodes and the editor's own window list and XR
# scale stay as they were. It asks for no garbage collection, which could free a resource before the
# save writes it, and renders the documents that name a project file last, right before that save.
func check_preview_leaves_project() -> String:
	EditorInterface.set_main_screen_editor("3D")
	for _i in 20:
		await _tree.process_frame
	EditorInterface.open_scene_from_path(E19_PATH)
	var opened := "%s to be the edited scene" % E19_PATH
	var failure := await _wait_for(Callable(_checks, "_edited_is").bind(E19_PATH), opened)
	if not failure.is_empty():
		return failure
	failure = _leaves_precondition()
	if not failure.is_empty():
		return failure
	return await _with_preview(_leaves_session)


func _leaves_precondition() -> String:
	var failure := ""
	for path in [E19_OLD_PATH, E19_EVIL_PATH]:
		if ResourceLoader.has_cached(path):
			failure = _join(failure, "%s is already in the resource cache" % path)
	if Engine.has_meta(E19_MARKER):
		failure = _join(failure, "the Engine meta %s is set before the render" % E19_MARKER)
	if failure.is_empty():
		return ""
	return "precondition: %s" % failure


func _leaves_session(client: PreviewClient, discovery: String) -> String:
	var connected := await _preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	failure = await _leaves_prepare()
	if not failure.is_empty():
		return failure
	var baseline := _leaves_baseline()
	failure = await _leaves_renders(client, baseline, _leaves_documents())
	failure = _join(failure, await _leaves_save_failure(baseline["files"]))
	if not _leaves_unreadable.is_empty():
		failure = _join(failure, "the folders %s could not be read" % [_leaves_unreadable])
	return failure


func _leaves_prepare() -> String:
	var saved := ProjectSettings.save()
	var failure := ""
	if saved != OK:
		failure = "ProjectSettings.save returned %s" % error_string(saved)
	failure = _join(
		failure, await _wait_for(Callable(_checks, "_scan_done"), "the scan after saving settings")
	)
	if not failure.is_empty():
		return failure
	failure = _checks._mark_and_save()
	if not failure.is_empty():
		return failure
	return await _wait_for(Callable(_checks, "_scan_done"), "the scan after saving the open scene")


func _leaves_baseline() -> Dictionary:
	return {
		"files": _leaves_hashes(),
		"windows": DisplayServer.get_window_list(),
		"world_scale": XRServer.world_scale,
		"victim": _leaves_transform("Victim"),
		"victim3d": _leaves_transform("Victim3D"),
	}


func _leaves_transform(node_name: String) -> Variant:
	var node := _leaves_node(node_name)
	return null if node == null else node.get("transform")


func _leaves_node(node_name: String) -> Node:
	var root := EditorInterface.get_edited_scene_root()
	return null if root == null else root.get_node_or_null(node_name)


func _leaves_hashes() -> Dictionary:
	var hashes := {}
	_leaves_add_hashes("res://", hashes)
	return hashes


func _leaves_add_hashes(folder: String, hashes: Dictionary) -> void:
	var dir := DirAccess.open(folder)
	if dir == null:
		_leaves_unreadable.append(folder)
		return
	dir.include_hidden = true
	dir.include_navigational = false
	dir.list_dir_begin()
	var item := dir.get_next()
	while not item.is_empty():
		var path := folder.path_join(item)
		if dir.current_is_dir():
			if path != "res://.godot":
				_leaves_add_hashes(path, hashes)
		else:
			hashes[path] = FileAccess.get_sha256(path)
		item = dir.get_next()
	dir.list_dir_end()


# Each row is a name, a document and what its refusal names, empty for a document that loads.
func _leaves_documents() -> Array:
	var host: Node = _checks._xscn_editor_plugin()
	var victim := _leaves_node("Victim")
	var victim3d := _leaves_node("Victim3D")
	var absolute := {"victim": victim.get_path(), "victim3d": victim3d.get_path()}
	var climbing := {
		"victim": "../../../" + str(host.get_path_to(victim)),
		"victim3d": "../../../" + str(host.get_path_to(victim3d)),
	}
	return [
		["an absolute path", _leaves_path_document(absolute, "70, 80", "7, 8, 9"), ""],
		["a path that climbs", _leaves_path_document(climbing, "90, 100", "10, 11, 12"), ""],
		["a window", _leaves_window_document(), ""],
		["the XR scale", _leaves_xr_document(), ""],
		[
			"a visual shader's preview value",
			_leaves_visual_shader_document(E19_EVIL_PATH),
			E19_EVIL_PATH
		],
		[
			"a visual shader's escaped preview value",
			_leaves_visual_shader_document(E19_ESCAPED_PATH),
			""
		],
		["an editor class", _leaves_document('<EditorPlugin Name="E" />'), "EditorPlugin"],
		["new resource files", _leaves_new_resources_document(), ""],
		["an existing file", _leaves_existing_file_document(), ""],
	]


func _leaves_document(content: String) -> String:
	return '<Node2D %s Name="Root">%s</Node2D>' % [E19_NS, content]


func _leaves_resource_entry(tag: String, key: String, path: String) -> String:
	return (
		'<%s x:Key="%s"><x:Prop Name="resource_path" Value=\'"%s"\' /></%s>' % [tag, key, path, tag]
	)


func _leaves_new_resources_document() -> String:
	var content := (
		"<x:Resources>"
		+ _leaves_resource_entry("Gradient", "A", "res://fixtures/E19New.tres")
		+ _leaves_resource_entry("Shader", "B", "res://fixtures/E19New.gdshader")
		+ _leaves_resource_entry("Json", "C", "res://fixtures/E19New.json")
		+ "</x:Resources>"
	)
	content += '<x:Prop Name="metadata/a" Value=\'SubResource("A")\' />'
	content += '<x:Prop Name="metadata/b" Value=\'SubResource("B")\' />'
	content += '<x:Prop Name="metadata/c" Value=\'SubResource("C")\' />'
	return _leaves_document(content)


func _leaves_existing_file_document() -> String:
	var content := (
		"<x:Resources>" + _leaves_resource_entry("Gradient", "A", E19_OLD_PATH) + "</x:Resources>"
	)
	content += '<x:Prop Name="metadata/a" Value=\'SubResource("A")\' />'
	return _leaves_document(content)


# Each path row has positions of its own, so a moved node says which row moved it.
func _leaves_path_document(paths: Dictionary, position: String, position3d: String) -> String:
	var remote2d := (
		'<RemoteTransform2D Name="R" Position="%s" RemotePath="%s" />' % [position, paths["victim"]]
	)
	var remote3d := (
		'<RemoteTransform3D Name="S" Position="%s" RemotePath="%s" />'
		% [position3d, paths["victim3d"]]
	)
	return _leaves_document(remote2d + remote3d)


func _leaves_window_document() -> String:
	return _leaves_document(
		(
			'<Window Name="W" Visible="True" Size="100, 80" />'
			+ '<AcceptDialog Name="D" Visible="True" />'
		)
	)


func _leaves_xr_document() -> String:
	return _leaves_document('<XROrigin3D Name="X" WorldScale="3" />')


func _leaves_visual_shader_document(path: String) -> String:
	var entry := (
		'<VisualShader x:Key="V"><x:Prop Name="preview_params/x" '
		+ 'Value=\'"Resource(\\"%s\\")"\' /></VisualShader>' % path
	)
	var content := (
		"<x:Resources>"
		+ entry
		+ "</x:Resources>"
		+ '<x:Prop Name="metadata/v" Value=\'SubResource("V")\' />'
	)
	return _leaves_document(content)


func _leaves_renders(client: PreviewClient, baseline: Dictionary, docs: Array) -> String:
	var failure := ""
	_window_baseline = baseline["windows"]
	var id := 2
	for row in docs:
		var reply := await _leaves_render(client, id, row[1])
		failure = _join(failure, _leaves_row_failure(row, reply, baseline))
		id += 1
	return _join(
		failure, _leaves_hash_failure("after the renders", baseline["files"], _leaves_hashes())
	)


func _leaves_render(client: PreviewClient, id: int, text: String) -> Dictionary:
	_window_changed = false
	_window_seen = PackedInt32Array()
	_tree.process_frame.connect(_leaves_watch_windows)
	var params := {"document": E19_DOC_PATH, "text": text, "width": 320, "height": 240}
	var reply: Dictionary = await client.request(id, "render", params)
	_tree.process_frame.disconnect(_leaves_watch_windows)
	return reply


func _leaves_watch_windows() -> void:
	if _window_changed:
		return
	var windows := DisplayServer.get_window_list()
	if windows != _window_baseline:
		_window_changed = true
		_window_seen = windows


func _leaves_row_failure(row: Array, reply: Dictionary, baseline: Dictionary) -> String:
	var name: String = row[0]
	var failure := ""
	var refusal: String = row[2]
	if refusal.is_empty():
		failure = _leaves_loaded_failure(name, reply)
	else:
		var refused := _class_refusal_failure(refusal, reply)
		if not refused.is_empty():
			failure = "%s: %s" % [name, refused]
	failure = _join(failure, _leaves_state_failure(name, baseline))
	if _window_changed:
		failure = _join(failure, "%s: the window list changed to %s" % [name, _window_seen])
	return failure


func _leaves_loaded_failure(name: String, reply: Dictionary) -> String:
	var result = reply.get("result")
	if not result is Dictionary or result.get("loaded") != true or result.get("stale") != false:
		return "rendering %s got %s, not a loaded fresh result" % [name, _describe_reply(reply)]
	for issue in result.get("issues", []):
		if issue is Dictionary and issue.get("code") == "GXC0121":
			return "rendering %s got a GXC0121 issue: %s" % [name, _describe_reply(reply)]
	return ""


func _leaves_state_failure(name: String, baseline: Dictionary) -> String:
	var failure := ""
	var scale := XRServer.world_scale
	if scale != baseline["world_scale"]:
		failure = _join(
			failure,
			(
				"after rendering %s XRServer.world_scale is %s, not %s"
				% [name, scale, baseline["world_scale"]]
			)
		)
	failure = _join(failure, _leaves_node_state_failure(name, "Victim", baseline["victim"]))
	failure = _join(failure, _leaves_node_state_failure(name, "Victim3D", baseline["victim3d"]))
	if Engine.has_meta(E19_MARKER):
		failure = _join(
			failure, "after rendering %s the Engine meta %s is set" % [name, E19_MARKER]
		)
	return failure


func _leaves_node_state_failure(name: String, node_name: String, expected: Variant) -> String:
	var node := _leaves_node(node_name)
	var actual: Variant = null if node == null else node.get("transform")
	if actual == expected:
		return ""
	return "after rendering %s %s's transform is %s, not %s" % [name, node_name, actual, expected]


func _leaves_hash_failure(when: String, before: Dictionary, after: Dictionary) -> String:
	var failure := ""
	for path in _sorted_keys(after):
		if not before.has(path):
			failure = _join(failure, "%s: a new file %s" % [when, path])
		elif before[path] != after[path]:
			failure = _join(failure, "%s: %s changed" % [when, path])
	for path in _sorted_keys(before):
		if not after.has(path):
			failure = _join(failure, "%s: %s is gone" % [when, path])
	return failure


func _sorted_keys(hashes: Dictionary) -> Array:
	var keys: Array = hashes.keys()
	keys.sort()
	return keys


func _leaves_save_failure(baseline_files: Dictionary) -> String:
	var saved: String = _checks._mark_and_save()
	var failure := saved
	if saved.is_empty():
		failure = await _wait_for(Callable(_checks, "_scan_done"), "the scan after the final save")
	return _join(failure, _leaves_hash_failure("after the save", baseline_files, _leaves_hashes()))


# A script already loaded would not run its static initializer again, so the check needs it
# unloaded.
func _placeholder_precondition() -> String:
	var failure := _placeholder_markers_failure("before the render")
	if ResourceLoader.has_cached(SCRIPTED_SCRIPT_PATH):
		failure = _join(failure, "%s is already in the resource cache" % SCRIPTED_SCRIPT_PATH)
	if failure.is_empty():
		return ""
	return "precondition: %s" % failure


func _placeholder_markers_failure(when: String) -> String:
	var failure := ""
	for marker in [STATIC_INIT_MARKER, INIT_MARKER]:
		if Engine.has_meta(marker):
			failure = _join(failure, "the Engine meta %s is set %s" % [marker, when])
	return failure


func _placeholder_session(
	client: PreviewClient, discovery: String, document: String, text: String, stripped: bool
) -> String:
	var connected := await _preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	var params := {"document": document, "text": text, "width": 320, "height": 240}
	var reply: Dictionary = await client.request(2, "render", params)
	var result = reply.get("result")
	if not result is Dictionary:
		return "the render got %s" % _describe_reply(reply)
	var refused := false
	for issue in result.get("issues", []):
		if issue is Dictionary and issue.get("code") == "GXC0121":
			refused = refused or str(issue.get("message", "")).contains(SCRIPT_REFUSAL)
			if stripped:
				return "the render was refused: %s" % _describe_reply(reply)
	if stripped and (result.get("loaded") != true or result.get("stale") != false):
		return "the render got %s, not a loaded fresh result" % _describe_reply(reply)
	if not stripped and (result.get("loaded") != false or not refused):
		return "the render got %s, not a GXC0121 refusal of the script" % _describe_reply(reply)
	return ""


# Turns the preview server on, waits for its discovery file, runs the session with a client, then
# turns the server off and waits for the file to go.
func _with_preview(session: Callable) -> String:
	ProjectSettings.set_setting(PREVIEW_SETTING, true)
	var discovery := await _wait_discovery_file(true)
	var failure := ""
	if discovery.is_empty():
		failure = _no_discovery_file()
	else:
		var client := PreviewClient.new(_tree)
		failure = await session.call(client, discovery)
		client.close()
	ProjectSettings.set_setting(PREVIEW_SETTING, false)
	var left := await _wait_discovery_file(false)
	if not left.is_empty():
		failure = _join(failure, "the discovery file %s is still there with the setting off" % left)
	return failure


func _discovery_folder() -> String:
	return OS.get_environment("LOCALAPPDATA").path_join("godot-xaml").path_join("editors")


# This editor's discovery file, or "" when there is none.
func _discovery_file() -> String:
	return _discovery_file_except("")


# This editor's discovery file other than the one named skip, or "" when there is none.
func _discovery_file_except(skip: String) -> String:
	var prefix := "%d-" % OS.get_process_id()
	# get_files_at logs an engine error for a folder that does not exist yet.
	if not DirAccess.dir_exists_absolute(_discovery_folder()):
		return ""
	for file_name in DirAccess.get_files_at(_discovery_folder()):
		if file_name == skip:
			continue
		if file_name.begins_with(prefix) and file_name.ends_with(".json"):
			return _discovery_folder().path_join(file_name)
	return ""


# Waits up to DISCOVERY_FRAMES frames for the file to be there (present) or gone; returns the path
# found at the end, "" when there is none.
func _wait_discovery_file(present: bool) -> String:
	for _frame in DISCOVERY_FRAMES:
		if _discovery_file().is_empty() != present:
			break
		await _tree.process_frame
	return _discovery_file()


func _no_discovery_file() -> String:
	return (
		"no discovery file for pid %d appeared in %s within %d frames"
		% [OS.get_process_id(), _discovery_folder(), DISCOVERY_FRAMES]
	)


# Opens the client on the port the discovery file names and pings with its token; returns
# {"failure": "", "info": <the file's object>}, or {"failure": <why>}.
func _preview_connect(client: PreviewClient, discovery: String) -> Dictionary:
	var info = JSON.parse_string(FileAccess.get_file_as_string(discovery))
	if not info is Dictionary:
		return {"failure": "the discovery file %s holds no JSON object" % discovery}
	var failure: String = await client.open(int(info["port"]))
	if not failure.is_empty():
		return {"failure": failure}
	var ping_params := {"token": info["token"], "project": info["project"]}
	var pinged: Dictionary = await client.request(1, "ping", ping_params)
	if not pinged.has("result"):
		return {"failure": "the ping got %s" % _describe_reply(pinged)}
	return {"failure": "", "info": info}


func _preview_session(client: PreviewClient, discovery: String) -> String:
	var connected := await _preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	var text := FileAccess.get_file_as_string(E13_PATH)
	var params := {"document": E13_PATH, "text": text, "width": 320, "height": 240, "scale": 2}
	# The first render of this editor, which is what registers the guard's loader.
	failure = guard.guard_failure(false, "before this editor's first render")
	var fresh: Dictionary = await client.request(2, "render", params)
	failure = _join(failure, _fresh_image_failure(fresh))
	failure = _join(failure, guard.guard_failure(true, "after this editor's first render"))
	# Asking must not itself drop the loader asked about.
	failure = _join(failure, guard.guard_failure(true, "asked again after that render"))
	if not failure.is_empty():
		return failure
	params["text"] = text.replace("</Control>", "")
	var stale: Dictionary = await client.request(3, "render", params)
	return _stale_image_failure(stale, fresh["result"]["image"])


# A reply without its image, which is too long to print.
func _describe_reply(reply: Dictionary) -> String:
	var shown := reply.duplicate(true)
	if shown.get("result") is Dictionary and shown["result"].has("image"):
		shown["result"]["image"] = "<%d base64 chars>" % str(shown["result"]["image"]).length()
	return JSON.stringify(shown)


func _fresh_image_failure(reply: Dictionary) -> String:
	var result = reply.get("result")
	if not result is Dictionary or result.get("stale") != false or not result.has("image"):
		return "the render got %s, not a fresh image" % _describe_reply(reply)
	var image := Image.new()
	var loaded := image.load_png_from_buffer(Marshalls.base64_to_raw(result["image"]))
	if loaded != OK:
		return "the render's image does not load as a PNG: %s" % error_string(loaded)
	if image.get_size() != E13_SIZE:
		return "the render's image is %s, not %s" % [image.get_size(), E13_SIZE]
	if _one_colour(image):
		return "the render's image is one colour, %s" % image.get_pixel(0, 0)
	return _front_pixel_failure(image, result["rects"])


func _one_colour(image: Image) -> bool:
	var first := image.get_pixel(0, 0)
	for y in image.get_height():
		for x in image.get_width():
			if not _same_colour(image.get_pixel(x, y), first):
				return false
	return true


func _same_colour(a: Color, b: Color) -> bool:
	return (
		absf(a.r - b.r) <= COLOR_TOLERANCE
		and absf(a.g - b.g) <= COLOR_TOLERANCE
		and absf(a.b - b.b) <= COLOR_TOLERANCE
	)


func _front_pixel_failure(image: Image, rects: Array) -> String:
	for rect in rects:
		if rect["path"] != E13_FRONT:
			continue
		var x := int(rect["x"] + rect["width"] / 2)
		var y := int(rect["y"] + rect["height"] / 2)
		var pixel := image.get_pixel(x, y)
		if _same_colour(pixel, E13_FRONT_COLOR):
			return ""
		return (
			"the pixel at (%d, %d), %s's centre, is %s, not %s"
			% [x, y, E13_FRONT, pixel, E13_FRONT_COLOR]
		)
	return "the render's rects %s have none whose path is %s" % [rects, E13_FRONT]


func _stale_image_failure(reply: Dictionary, fresh_image: String) -> String:
	var result = reply.get("result")
	if not result is Dictionary or result.get("stale") != true:
		return "the broken render got %s, not a stale result" % _describe_reply(reply)
	if result.get("image") != fresh_image:
		return "the broken render's stale image is not the fresh render's"
	return ""
