extends Node
## The main scene of a game exported with real export templates: checks that the game loads .xscn
## and .xres content. The first argument after -- is the uid of scene.xscn. The checks are
## tools/export-probe/probe.gd's main mode, which cannot run here itself: an official export
## template ignores --script.
## Prints GAME <id> PASS or GAME <id> FAIL <detail> per check, then GAME DONE <passed>/<total>.

const CASES := "res://checks/cases/"
const SCENE := CASES + "scene.xscn"
const THEME := CASES + "theme.xres"
const PARENT := CASES + "parent.xscn"
const CHILD := CASES + "child.xscn"
const GAME := "res://checks/exported/game.xscn"
const SCENE_SHAPE := "Root: Label, Panel, Button"

var _passed := 0
var _total := 0


func _ready() -> void:
	var args := OS.get_cmdline_user_args()
	_check_scene(args[0] if args.size() > 0 else "")
	_check_theme()
	_check_parent()
	_check_remap_target("P8", THEME)
	_check_main_scene()
	print("GAME DONE %d/%d" % [_passed, _total])
	get_tree().quit(0 if _passed == _total else 1)


func _check_scene(scene_uid: String) -> void:
	_report("P1", FileAccess.file_exists(SCENE + ".remap"), "no %s.remap" % SCENE)
	_check_remap_target("P2", SCENE)
	_report("P3", not FileAccess.file_exists(SCENE), "%s was shipped" % SCENE)
	var shape := _scene_shape(SCENE)
	_report("P4", shape == SCENE_SHAPE, "got %s" % shape)
	var uid_shape := _scene_shape(scene_uid) if scene_uid != "" else "no uid given"
	_report("P6", uid_shape == SCENE_SHAPE, "%s gave %s" % [scene_uid, uid_shape])


## Checks that the file's .remap is in the pack and names a file that is in the pack too.
func _check_remap_target(id: String, path: String) -> void:
	var target := _remap_target(path)
	_report(
		id, target != "" and FileAccess.file_exists(target), "%s.remap names '%s'" % [path, target]
	)


## The file a .remap names, or an empty string when there is no .remap.
func _remap_target(path: String) -> String:
	var remap := ConfigFile.new()
	if remap.load(path + ".remap") != OK:
		return ""
	return String(remap.get_value("remap", "path", ""))


## Why the file was not shipped as Godot binary only, or an empty string when it was.
func _shipping_problem(path: String) -> String:
	if FileAccess.file_exists(path):
		return "%s was shipped" % path
	var target := _remap_target(path)
	if target == "" or not FileAccess.file_exists(target):
		return "%s.remap names '%s'" % [path, target]
	return ""


## The root's name and its children's names, as "Root: A, B", or why the scene did not load.
func _scene_shape(path: String) -> String:
	var packed: Variant = ResourceLoader.load(path)
	if not packed is PackedScene:
		return "%s did not load as a PackedScene" % path
	var root: Node = packed.instantiate()
	var names: Array[String] = []
	for child in root.get_children():
		names.append(String(child.name))
	var shape := "%s: %s" % [root.name, ", ".join(names)]
	root.free()
	return shape


func _check_theme() -> void:
	var theme: Variant = ResourceLoader.load(THEME)
	if not theme is Theme:
		_report("P5", false, "%s did not load as a Theme" % THEME)
		return
	_report("P5", theme.default_font != null, "%s has no default_font" % THEME)


## The game holds the addon's own loader, which would load a raw .xscn too, so both files must also
## be shipped converted.
func _check_parent() -> void:
	for path in [PARENT, CHILD]:
		var problem := _shipping_problem(path)
		if problem != "":
			_report("P7", false, problem)
			return
	var packed: Variant = ResourceLoader.load(PARENT)
	if not packed is PackedScene:
		_report("P7", false, "%s did not load as a PackedScene" % PARENT)
		return
	var root: Node = packed.instantiate()
	var has_inner := root.has_node("Inst/Inner")
	var found := root.name == &"Parent" and has_inner
	var tree := "%s with Inst/Inner %s" % [root.name, "present" if has_inner else "missing"]
	root.free()
	_report("P7", found, "got %s" % tree)


## The game booted into game.xscn through its .remap: this node is that scene's root, and its raw
## text was not shipped.
func _check_main_scene() -> void:
	var target := _remap_target(GAME)
	var shipped := FileAccess.file_exists(GAME)
	var booted := scene_file_path == GAME and target != "" and FileAccess.file_exists(target)
	_report(
		"P9",
		booted and not shipped,
		(
			"root from '%s', remap names '%s', raw .xscn shipped: %s"
			% [scene_file_path, target, shipped]
		)
	)


func _report(id: String, passed: bool, detail: String) -> void:
	_total += 1
	if passed:
		_passed += 1
		print("GAME %s PASS" % id)
	else:
		print("GAME %s FAIL %s" % [id, detail])
