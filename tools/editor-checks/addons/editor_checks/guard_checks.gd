## The editor checks of the preview guard: each returns "" for a pass or why it failed, as the
## plugin's own checks do. The preview server's checks own the session helpers used here.
extends RefCounted

const PreviewClient := preload("res://addons/editor_checks/preview_client.gd")
const GUARD_PROBE_PATH := "res://fixtures/GuardProbe.cs"
const HELD_TEXTURE_PATH := "res://fixtures/HeldTexture.tres"
const HELD_SCRIPT_PATH := "res://fixtures/HeldTexture.gd"
const HELD_MARKERS := ["gx_e23_size", "gx_e23_draw"]
const E23_PATH := "res://fixtures/E23.xscn"
const E23_TEXT := (
	'<Control xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="E23">'
	+ '<RichTextLabel Name="Text" BbcodeEnabled="True" Size="300, 200" '
	+ 'Text="[img]res://fixtures/HeldTexture.tres[/img]" /></Control>'
)

var _checks
var _preview
var _tree: SceneTree
# Held for the whole run: loading a C# script that has no live resource updates the script classes,
# which drops every scripted loader, the one asked about too.
var _probe_script: Script = load(GUARD_PROBE_PATH)


func _init(checks: EditorPlugin, preview: RefCounted) -> void:
	_checks = checks
	_preview = preview
	_tree = checks.get_tree()


# A scripts-off render of E13.xscn that loads fresh and unrefused, which the guard allows only with
# its canary answered at both ends of the build.
func guarded_render_failure(client: PreviewClient, id: int, when: String) -> String:
	var text := FileAccess.get_file_as_string(_preview.E13_PATH)
	var params := {"document": _preview.E13_PATH, "text": text, "width": 320, "height": 240}
	var reply: Dictionary = await client.request(id, "render", params)
	return _preview._leaves_loaded_failure("E13.xscn %s" % when, reply)


# Why the guard's loader is not registered as expected, "" when it is. A new probe each time, so
# the one asked is of the assembly now loaded.
func guard_failure(registered: bool, when: String) -> String:
	if _probe_script.new().IsGuardRegistered() == registered:
		return ""
	return "%s the guard's loader is %sregistered" % [when, "not " if registered else ""]


# A @tool texture the editor already holds is one no loader is asked for, so only the judge of the
# document keeps its methods from running.
func check_preview_held_texture() -> String:
	var held: Resource = load(HELD_TEXTURE_PATH)
	var failure := _held_precondition(held)
	if not failure.is_empty():
		return "precondition: %s" % failure
	_clear_held_markers()
	failure = await _preview._with_preview(_held_texture_session)
	for _i in 5:
		await _tree.process_frame
	return _checks._join(failure, _held_markers_failure("some frames after the render"))


# The texture is held and its methods run when called, so their not running under a preview means
# something.
func _held_precondition(held: Resource) -> String:
	if held == null or not ResourceLoader.has_cached(HELD_TEXTURE_PATH):
		return "%s is not held in the resource cache" % HELD_TEXTURE_PATH
	var script: Script = held.get_script()
	if script == null or script.resource_path != HELD_SCRIPT_PATH:
		return "%s does not hold the script %s" % [HELD_TEXTURE_PATH, HELD_SCRIPT_PATH]
	_clear_held_markers()
	held.get_width()
	var item := RenderingServer.canvas_item_create()
	held.draw_rect(item, Rect2(0, 0, 16, 16), false)
	RenderingServer.free_rid(item)
	var unset := HELD_MARKERS.filter(func(marker): return not Engine.has_meta(marker))
	if not unset.is_empty():
		return "calling %s's methods did not set %s" % [HELD_TEXTURE_PATH, unset]
	return ""


func _clear_held_markers() -> void:
	for marker in HELD_MARKERS:
		if Engine.has_meta(marker):
			Engine.remove_meta(marker)


func _held_texture_session(client: PreviewClient, discovery: String) -> String:
	var connected: Dictionary = await _preview._preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	var params := {"document": E23_PATH, "text": E23_TEXT, "width": 320, "height": 240}
	var reply: Dictionary = await client.request(2, "render", params)
	failure = _preview._class_refusal_failure(HELD_TEXTURE_PATH, reply)
	return _checks._join(failure, _held_markers_failure("after the render"))


func _held_markers_failure(when: String) -> String:
	var failure := ""
	for marker in HELD_MARKERS:
		if Engine.has_meta(marker):
			failure = _checks._join(failure, "the Engine meta %s is set %s" % [marker, when])
	return failure


# A new class_name script makes Godot drop every scripted loader, the guard's too, and the next
# preview adds it again.
func check_preview_new_class() -> String:
	var failure: String = await _preview._with_preview(_new_class_session)
	return _checks._join(failure, await _checks._delete_listed_class())


func _new_class_session(client: PreviewClient, discovery: String) -> String:
	var connected: Dictionary = await _preview._preview_connect(client, discovery)
	var failure: String = connected["failure"]
	if not failure.is_empty():
		return failure
	failure = await guarded_render_failure(client, 2, "before the new class")
	failure = _checks._join(failure, guard_failure(true, "before the new class_name script"))
	if failure.is_empty():
		failure = await _checks._add_listed_class()
	if not failure.is_empty():
		return failure
	failure = guard_failure(false, "after the class list update")
	failure = _checks._join(failure, await guarded_render_failure(client, 3, "after the new class"))
	return _checks._join(failure, guard_failure(true, "after a render with the new class"))
