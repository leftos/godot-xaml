extends RefCounted
## The Godot 4.8 cases, which generate.gd runs with --four-eight: the dynamic property families
## Godot 4.8 added to classes 4.7 has, the classes with families that only 4.8 has, the 4.7 cases
## that 4.8 saves with keys of its own, and a built-in scene.
##
## Each case is a static function that takes the generator and builds its scene or resource
## through the generator's helpers (_root, _add, _save_scene, _save), returning an error or "".
## generate.gd preloads this file under Godot 4.7 too, where a 4.8 class or method name does not
## parse, so the cases reach both by name: ClassDB.instantiate and Object.set.

const FamilyCases := preload("res://family_cases.gd")


## "" when the running engine suits the mode, else the message generate.gd reports.
static func version_error(four_eight: bool) -> String:
	var version := Engine.get_version_info()
	var major: int = version.major
	var minor: int = version.minor
	if four_eight:
		if major == 4 and minor >= 8:
			return ""
		return "the 4.8 cases need Godot 4.8 or newer, running %s" % version.string
	if major == 4 and minor == 7:
		return ""
	return (
		"the 4.7 cases need Godot 4.7, running %s; pass --four-eight for Godot 4.8" % version.string
	)


## Clears res://cases and runs the 4.8 cases in order; the out-dir is left alone, since each case
## overwrites its own file and the folder holds files these cases do not write. "" when every case
## succeeded.
static func run(generator) -> String:
	var error: String = generator._clear(ProjectSettings.globalize_path("res://cases"))
	if not error.is_empty():
		return error
	for step in steps(generator):
		error = step.call()
		if not error.is_empty():
			return error
	return ""


## The 4.8 cases, in the order they run.
static func steps(generator) -> Array[Callable]:
	return [
		theme_sounds.bind(generator),
		popup_indeterminate.bind(generator),
		mesh_library_category.bind(generator),
		bone_modifiers_48.bind(generator),
		visual_shader_group.bind(generator),
		animation_tree_48.bind(generator),
		generator.as_four_eight.bind(generator._bone_chain_settings),
		generator.as_four_eight.bind(generator._two_bone_ik_modifiers),
		generator.as_four_eight.bind(generator._animation_player_library),
		built_in_scene_48.bind(generator),
	]


## A Theme of 12 types, each with a sound, a colour and an icon: Theme::_get_property_list
## (theme.cpp) sorts every kind into one list by name, so a type's sounds/ comes after its
## colors/ and icons/.
static func theme_sounds(generator) -> String:
	var icon := FamilyCases._icon()
	var sound := FamilyCases._audio_stream()
	var theme := Theme.new()
	for index in 12:
		var type := "Type%d" % index
		theme.set(type + "/sounds/click", sound)
		theme.set_color("font_color", type, Color(0.08 * index, 0.5, 0.25))
		theme.set_icon("icon", type, icon)
	return generator._save("theme_sounds.tres", theme)


## A PopupMenu and a MenuButton of 12 items each, check items past ten among the indeterminate
## ones: popup_menu.cpp and menu_button.cpp register indeterminate between checked and id.
## PopupMenu::set_item_indeterminate unchecks the item, so no item stores both.
static func popup_indeterminate(generator) -> String:
	var root: Control = generator._root("Control")
	var icon := FamilyCases._icon()
	FamilyCases._gui_popup_menu(generator, root, icon)
	FamilyCases._gui_menu_button(generator, root, icon)
	for index in [1, 2, 5, 10]:
		root.get_node("PopupMenu").set("item_%d/indeterminate" % index, true)
	for index in [1, 7, 10]:
		root.get_node("MenuButton").set("popup/item_%d/indeterminate" % index, true)
	return generator._save_scene("popup_indeterminate", root)


## A MeshLibrary of 12 items, each with a category beside every other key off its default:
## mesh_library.cpp registers category between name and mesh.
static func mesh_library_category(generator) -> String:
	var library := FamilyCases._mesh_library()
	for index in 12:
		library.set("item/%d/category" % index, "Category %d" % (index % 3))
	return generator._save("mesh_library_category.tres", library)


## A Skeleton3D of a 12-bone chain, each bone with a skin scale and one with bone_meta, holding a
## CopyTransformModifier3D and a ConvertTransformModifier3D of 12 settings with global off its
## default, a FABRIK3D of 12 joints that use the rest for their limitation and a
## BoneSpaceAdjuster3D of 12 settings. Orders: each class's _get_property_list (skeleton_3d.cpp,
## copy_transform_modifier_3d.cpp, convert_transform_modifier_3d.cpp, iterate_ik_3d.cpp and
## bone_space_adjuster_3d.cpp).
static func bone_modifiers_48(generator) -> String:
	var skeleton: Skeleton3D = generator._root("Skeleton3D")
	for index in 12:
		skeleton.add_bone("bone_%d" % index)
		skeleton.set_bone_parent(index, index - 1)
		skeleton.set_bone_rest(index, Transform3D(Basis(), Vector3(0, 0.25 * (index + 1), 0)))
		skeleton.set("bones/%d/skin_scale" % index, Vector3(1.0, 1.25 + 0.25 * index, 1.0))
	skeleton.set_bone_meta(3, "tag", "spine")
	generator._add(skeleton, "Target", "Node3D")
	_transform_modifiers(generator, skeleton)
	_iterate_ik(generator, skeleton)
	_space_adjuster(generator, skeleton)
	return generator._save_scene("bone_modifiers_48", skeleton)


## The copy and convert modifiers, 12 settings each. Every setting refers to a bone, since
## _validate_dynamic_prop hides global and relative for any other reference type.
static func _transform_modifiers(generator, skeleton: Node) -> void:
	var copy: Node = generator._add(skeleton, "Copy", "CopyTransformModifier3D")
	var convert: Node = generator._add(skeleton, "Convert", "ConvertTransformModifier3D")
	for modifier: Node in [copy, convert]:
		modifier.set("setting_count", 12)
		for setting in 12:
			var prefix := "settings/%d/" % setting
			modifier.set(prefix + "amount", 0.0625 * (setting + 1))
			modifier.set(prefix + "apply_bone", setting)
			modifier.set(prefix + "reference_type", 0)
			modifier.set(prefix + "reference_bone", 11 - setting)
	for setting in 12:
		var prefix := "settings/%d/" % setting
		copy.set(prefix + "copy", 1 + setting % 6)
		copy.set(prefix + "axes", 6 - setting % 6)
		copy.set(prefix + "invert", 1 + setting % 7)
		convert.set(prefix + "apply/transform_mode", 1 + setting % 2)
		convert.set(prefix + "apply/range_max", 0.125 * (setting + 1))
		convert.set(prefix + "reference/transform_mode", 2 - setting % 2)
		convert.set(prefix + "reference/range_max", 0.25 * (setting + 1))
		for modifier: Node in [copy, convert]:
			modifier.set(prefix + "global", setting % 3 != 1)
			modifier.set(prefix + "relative", setting % 2 == 1)
			modifier.set(prefix + "additive", setting % 4 < 2)


## A FABRIK3D of one 12-joint chain, every joint with the shared cone limitation, without which
## IterateIK3D::_validate_dynamic_prop hides the limitation/ keys.
static func _iterate_ik(generator, skeleton: Node) -> void:
	var cone := JointLimitationCone3D.new()
	cone.angle = 1.5
	cone.resource_scene_unique_id = "JointLimitationCone3D_c0n34"
	var fabrik: Node = generator._add(skeleton, "Fabrik", "FABRIK3D")
	fabrik.set("setting_count", 1)
	fabrik.set("settings/0/target_node", NodePath("../Target"))
	fabrik.set("settings/0/root_bone", 0)
	fabrik.set("settings/0/end_bone", 11)
	fabrik.set("settings/0/joint_count", 12)
	for joint in 12:
		var prefix := "settings/0/joints/%d/" % joint
		fabrik.set(prefix + "rotation_axis", joint % 3)
		fabrik.set(prefix + "limitation", cone)
		fabrik.set(prefix + "limitation/right_axis", 1 + joint % 6)
		fabrik.set(prefix + "limitation/rotation_offset", Quaternion(0, 0.6, 0, 0.8))
		fabrik.set(prefix + "use_rest_for_limitation", joint % 4 != 1)


## A BoneSpaceAdjuster3D of 12 settings, every third one taking the bone's skin scale, which
## hides its bone_scale. The class lists its settings only with use_bone_skin_scale_for_all_bones
## off, and BoneSpaceAdjuster3D::_set refuses an index past setting_size.
static func _space_adjuster(generator, skeleton: Node) -> void:
	var adjuster: Node = generator._add(skeleton, "Adjuster", "BoneSpaceAdjuster3D")
	adjuster.set("use_bone_skin_scale_for_all_bones", false)
	adjuster.set("setting_size", 12)
	for setting in 12:
		var prefix := "settings/%d/" % setting
		adjuster.set(prefix + "bone_name", "bone_%d" % setting)
		adjuster.set(prefix + "bone", setting)
		adjuster.set(prefix + "use_bone_skin_scale", setting % 3 == 2)
		adjuster.set(prefix + "bone_scale", Vector3(1.0, 1.5 + 0.25 * setting, 1.0))


## A Resource whose metadata/group is a VisualShaderGroup of 12 input and 12 output ports: group
## input and output nodes at ids 2 and 3, constants at 4 to 9, 11 and 12 and an Expression at 10,
## wired from the group's input through the Expression to its output. The group lists its ports,
## then its graph's nodes by id and the connections (visual_shader_group.cpp, shader_graph.cpp);
## ShaderGraph::_set creates a node only on its node key, and a connection needs both nodes' ports.
static func visual_shader_group(generator) -> String:
	var group: Resource = ClassDB.instantiate("VisualShaderGroup")
	group.resource_scene_unique_id = "VisualShaderGroup_gr0up"
	group.set("group_name", "Blend")
	for side: String in ["input", "output"]:
		group.set(side + "_port_count", 12)
		for port in 12:
			group.set("%s_port_%d/name" % [side, port], "%s_%c" % [side, 97 + port])
			group.set("%s_port_%d/type" % [side, port], 1 + port % 5)
	for id in range(2, 13):
		var node := _group_node(id)
		node.resource_scene_unique_id = "%s_gn%03d" % [node.get_class(), id]
		group.set("nodes/%d/node" % id, node)
		group.set("nodes/%d/position" % id, Vector2(40 * id, 20 + 10 * id))
	group.set("nodes/10/size", Vector2(320, 180))
	group.set("nodes/connections", PackedInt32Array([2, 0, 10, 0, 10, 0, 3, 3, 12, 0, 3, 11]))
	var holder := Resource.new()
	holder.set_meta("group", group)
	return generator._save("visual_shader_group.tres", holder)


## The group's node at the given id.
static func _group_node(id: int) -> VisualShaderNode:
	match id:
		2:
			return ClassDB.instantiate("VisualShaderNodeGroupInput")
		3:
			return ClassDB.instantiate("VisualShaderNodeGroupOutput")
		10:
			var expression := VisualShaderNodeExpression.new()
			expression.add_input_port(0, VisualShaderNode.PORT_TYPE_SCALAR, "input_a")
			expression.add_output_port(0, VisualShaderNode.PORT_TYPE_VECTOR_3D, "result")
			expression.expression = "result = vec3(input_a);"
			return expression
	var constant := VisualShaderNodeFloatConstant.new()
	constant.constant = id * 0.5
	return constant


## An AnimationTree on a blend tree that holds a blend space, a one shot, a state machine and a
## nested blend tree, with a stored parameter in each. AnimationTree::_update_properties_for_node
## (animation_tree.cpp) lists a node's own parameters, then its children's, and Godot 4.8 adds
## observer to the one shot, the transition and the blend spaces. The names a scene's text cannot
## order otherwise are chosen to fit: a blend tree's nodes are added in name order after output,
## and blend points sort in index order.
static func animation_tree_48(generator) -> String:
	var root: Node = generator._root("Node")
	var tree: AnimationTree = generator._add(root, "Tree", "AnimationTree")
	var blend := _with_id(AnimationNodeBlendTree.new(), "r00t0") as AnimationNodeBlendTree
	blend.add_node("pose", _pose_space(), Vector2(0, 0))
	blend.add_node("shot", _with_id(AnimationNodeOneShot.new(), "sh0t0"), Vector2(200, 0))
	blend.add_node("states", _state_machine(), Vector2(0, 200))
	blend.add_node("sub", _sub_tree(), Vector2(0, 400))
	blend.connect_node("shot", 0, "pose")
	blend.connect_node("shot", 1, "states")
	blend.connect_node("output", 0, "shot")
	tree.tree_root = blend
	var values := {
		"pose/blend_position": Vector2(0.25, 0.5),
		"pose/aim/strength/blend_amount": 0.75,
		"shot/active": true,
		"shot/internal_active": true,
		"shot/request": AnimationNodeOneShot.ONE_SHOT_REQUEST_FIRE,
		"states/conditions/go": true,
		"states/Run/blend_position": 0.5,
		"sub/space/blend_position": 0.375,
		"sub/switch/current_state": "second",
		"sub/switch/transition_request": "second",
		"sub/switch/current_index": 1,
	}
	for key: String in values:
		tree.set("parameters/" + key, values[key])
	return generator._save_scene("animation_tree_48", root)


## A Resource whose metadata holds a built-in PackedScene: a Node2D with a Sprite2D Body sharing
## the CanvasItemMaterial with the holder and its Timer child, the Timer connected persistently to
## the root, packed with a resource name and a meta of its own. Godot 4.8 saves the packed scene
## as one _bundled sub-resource.
static func built_in_scene_48(generator) -> String:
	var shared := CanvasItemMaterial.new()
	shared.light_mode = CanvasItemMaterial.LIGHT_MODE_UNSHADED
	shared.resource_scene_unique_id = "CanvasItemMaterial_sh4r3"
	var root: Node2D = generator._root("Node2D")
	root.position = Vector2(4, 2)
	var body: Sprite2D = generator._add(root, "Body", "Sprite2D")
	body.modulate = Color(1, 0.5, 0.25, 1)
	body.material = shared
	body.add_to_group("tagged", true)
	var timer: Timer = generator._add(body, "Timer", "Timer")
	timer.wait_time = 2.5
	timer.timeout.connect(root.queue_redraw, CONNECT_PERSIST)
	var inner := PackedScene.new()
	var packed_error := inner.pack(root)
	root.free()
	if packed_error != OK:
		return "cannot pack built_in_scene_48 (%s)" % error_string(packed_error)
	inner.resource_name = "Inner"
	inner.set_meta("note", "kept")
	inner.resource_scene_unique_id = "PackedScene_1nn3r"
	var holder := Resource.new()
	holder.set_meta("material", shared)
	holder.set_meta("scene", inner)
	return generator._save("built_in_scene_48.tres", holder)


## The node with the fixed sub-resource id <class>_<suffix>.
static func _with_id(node: Resource, suffix: String) -> Resource:
	node.resource_scene_unique_id = "%s_%s" % [node.get_class(), suffix]
	return node


## A BlendSpace2D whose first point is a blend tree with a parameter of its own.
static func _pose_space() -> AnimationNodeBlendSpace2D:
	var aim := _with_id(AnimationNodeBlendTree.new(), "a1m00") as AnimationNodeBlendTree
	aim.add_node("strength", _with_id(AnimationNodeBlend2.new(), "str3n"), Vector2(0, 0))
	aim.connect_node("output", 0, "strength")
	var space := _with_id(AnimationNodeBlendSpace2D.new(), "p0s30") as AnimationNodeBlendSpace2D
	space.add_blend_point(aim, Vector2(-1, 0), -1, &"aim")
	space.add_blend_point(_clip("idle", "1dl30"), Vector2(1, 0), -1, &"idle")
	space.add_blend_point(_clip("walk", "w4lk0"), Vector2(0, 1), -1, &"walk")
	return space


## A state machine that enters its Run state, a BlendSpace1D, on the condition go.
static func _state_machine() -> AnimationNodeStateMachine:
	var machine := _with_id(AnimationNodeStateMachine.new(), "st4t3") as AnimationNodeStateMachine
	machine.add_node("Run", _line_space("run", "run00"), Vector2(400, 100))
	var enter := AnimationNodeStateMachineTransition.new()
	_with_id(enter, "3nt3r")
	enter.advance_mode = AnimationNodeStateMachineTransition.ADVANCE_MODE_AUTO
	enter.advance_condition = &"go"
	machine.add_transition("Start", "Run", enter)
	return machine


## A blend tree of a BlendSpace1D wired into a two-input Transition.
static func _sub_tree() -> AnimationNodeBlendTree:
	var switch := _with_id(AnimationNodeTransition.new(), "sw1tc") as AnimationNodeTransition
	switch.input_count = 2
	switch.set_input_name(0, "first")
	switch.set_input_name(1, "second")
	var sub := _with_id(AnimationNodeBlendTree.new(), "sub00") as AnimationNodeBlendTree
	sub.add_node("space", _line_space("jog", "sp4c3"), Vector2(0, 0))
	sub.add_node("switch", switch, Vector2(200, 0))
	sub.connect_node("switch", 0, "space")
	sub.connect_node("output", 0, "switch")
	return sub


## A BlendSpace1D of two clips.
static func _line_space(prefix: String, suffix: String) -> AnimationNodeBlendSpace1D:
	var space := _with_id(AnimationNodeBlendSpace1D.new(), suffix) as AnimationNodeBlendSpace1D
	space.add_blend_point(_clip(prefix + "_a", prefix + "_a"), -1.0, -1, &"a")
	space.add_blend_point(_clip(prefix + "_b", prefix + "_b"), 1.0, -1, &"b")
	return space


## An AnimationNodeAnimation of the named animation.
static func _clip(animation: StringName, suffix: String) -> AnimationNodeAnimation:
	var clip := _with_id(AnimationNodeAnimation.new(), suffix) as AnimationNodeAnimation
	clip.animation = animation
	return clip
