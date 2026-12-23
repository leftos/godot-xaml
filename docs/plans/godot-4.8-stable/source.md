Status: a map read at bb3342b. Since fixed: the bare `[resource]` on the way back (b52bbd8), A2 the metadata (5cc299d) and the family gaps but `observer` (367affd; GXAML-308 has the rest). A1 is the site list of GXAML-294, except that `tscn48/` and `converted48/` now also hold cases Godot 4.8 stable saved, which stay.

PROTOCOL: 1 overlay: none (no docs/agents/explore.md), read CLAUDE.md; 2 docs/README.md: done (output truncated in the middle of the glossary/architecture dump); 3 Task Index: done, no row for an engine version bump; 4 design docs: DECISIONS.md read (middle part truncated), research note rows via grep; 5 source: done; 6 tree search: done (git grep for citations, rg over both engine trees). Nothing was run in Godot: every behaviour claim is from source. Repo HEAD moved from bb3342b to c35108b during the run (metadata version ordering only; no cited file touched).

Paths: repo = X:/dev/godot-xaml, stable = F:/Godot/src-4.8-stable, beta2 = F:/Godot/src-4.8-beta2.

# Headline

4.8 stable REMOVED the two text-format constructs godot-xaml's 4.8 support was built on: a scene's own `[resource]` section, and a built-in PackedScene saved as nested `[node]` sections. The text format is back to 4.7's: a built-in PackedScene is a `_bundled` dictionary and a scene's own properties are not saved. This is a GXAML-290 blocker, not a relabel.

# A. Beta 2 to stable: what matters

## A1. [resource] and embedded scenes are gone (BLOCKER)
- beta2 F:/Godot/src-4.8-beta2/scene/resources/resource_format_text.cpp:2114-2139 writes them (`_parse_nodes`, `[resource]` in a scene); stable F:/Godot/src-4.8-stable/scene/resources/resource_format_text.cpp:699-703 rejects: "Unexpected 'resource' tag in a scene file". `_parse_nodes` is deleted; `load()` no longer reads `[node]` after a PackedScene sub-resource (stable :851 is the only `_parse_node_tag` call); the saver no longer skips `_bundled` and breaks out before the main resource when saving a scene (stable :1860).
- Stable's loader and saver here equal 4.7.2's apart from error messages and the typed-container constructor.
- Broken today on stable: `src/GodotXaml.Core/Conversion/XscnToTscn.Scene.cs:105-108` writes `[resource]` for ANY scene with a PackedScene sub-resource (even an empty one) under 4.8 metadata. The .tscn text then fails to load, both in the addon (`godot/addons/godot_xaml/XscnLoading.cs:231-241` strips it only when the running Godot is older than 4.8) and after `convert --back`. `x:Scene` and embedded scenes convert to text stable cannot load.
- Smallest change (stop the breakage): `XscnFormatVocabulary.ScenesSince` (`src/GodotXaml.Core/Xscn/XscnFormatVocabulary.cs:97`, `ReadsScenes` :130-139) can no longer be true for any released Godot. Either remove x:Scene/embedded scenes entirely, or keep reading them only to report GXC0123 / GX0122 for every version. In both, the back conversion never writes `[resource]` or nested nodes, and a PackedScene keeps `_bundled`. Owner decision.
- Sites of the construct (rg for x:Scene|SceneProperties|.Scene|FourEight|GXC0123|NestedScene|EmbeddedScene|SceneRoot; broad pattern, per-file hit counts, not line-audited):
  - Core: Tscn/{TscnDocument, TscnReader, TscnReader.Sections, TscnWriter}.cs; Xscn/{XscnModel, XscnContext, XscnFormatVocabulary, XscnTreeReader, XscnTreeReader.Attributes, XscnTreeReader.Elements, XscnTreeReader.Format, XscnWriter.Elements}.cs; Conversion/{TscnToXscn, TscnToXscn.Scene, XscnToTscn, XscnToTscn.Resource, XscnToTscn.Scene, ConversionCodes, InstancedClasses, PreviousComments, PreviousKeys, TscnReferences, XscnIdState, XscnPathRewriter}.cs; Diagnostics/XscnDiagnostic.cs.
  - Hosts: godot/addons/godot_xaml/{XscnLoading, XscnSaveRoute, XscnPreviewInstances, XscnPreviewScene, XscnPreviewServer, XscnReferenceWalk}.cs; src/GodotXaml.Cli/{UpgradeCommand, ConvertCommand, InputFiles}.cs; src/GodotXaml.LanguageServer/{CompletionHandler, DocumentStore, HoverHandler, NameRules, TagCompletions}.cs.
  - Tests and harness: tests/fixtures/tscn48/ and converted48/ (all the scene ones and scene_holder are beta2 output stable cannot load; blend2d_scripted stays valid); Core.Tests TscnReaderTests, TscnWriterTests, XscnWriterTests, XscnParserTests, SceneForwardTests(.FourEight, .Issues), SceneBackTests.FourEight, SceneRoundTripTests, ResourceForwardTests, ResourceConversionTests, PropertyOrderTests, XscnPathRewriterTests; godot/checks/Checks.cs (C159-C180, e.g. :320-345, :8077-8275); godot/compare.ps1:73-90, godot/compare/Compare.cs; godot/test-checks.ps1:979-987; tools/scene-fixtures/{generate.ps1, generate.gd, scene48_cases.gd, README.md}.
  - Docs: docs/DECISIONS.md "Godot 4.8 scenes"; docs/ARCHITECTURE.md Task Index rows at :24-27 and :140, :255-257, :305-308, :407, :413; docs/format/README.md:47, :309-338, :505-507; docs/format/diagnostics.md (GX0122, GX0123, GXC0123, :118, :311); agents/skill/godot-xaml/reference.md:17-18, :83-84; CHANGELOG.md:7-8; the glossary entries Embedded scene, Nested scene, Scene properties.

## A2. Line3D renamed to abstract LineBase3D
- beta2 F:/Godot/src-4.8-beta2/scene/register_scene_types.cpp:681 `GDREGISTER_CLASS(Line3D)`; stable :681 `GDREGISTER_ABSTRACT_CLASS(LineBase3D)`. Trail3D now inherits it; enum types are `LineBase3D.*`.
- Affects metadata/godot-4.8.json:42087 (and :83506, :83599), metadata/docs/godot-4.8.json, `godot/checks/Checks.cs:149` (C152 uses `<Line3D>` as "a class 4.7 lacks"), `tests/GodotXaml.Core.Tests/Conversion/StableKeyTests.cs:54,67`, research note :19.
- Change: regenerate both metadata files with the stable engine; use Trail3D in the two tests.

## A3. Other metadata deltas (all handled by regeneration)
doc/classes member diff (beta2 vs stable, doc/ and modules/*/doc_classes): only Line3D to LineBase3D, ProjectSettings `application/run/use_game_mode` removed, two ProjectSettings added. Hint strings: `PhysicalBone3D.mass` range 0.001 (scene/3d/physics/physical_bone_3d.cpp:906), `Shortcut.events` excludes InputEventShortcut (core/input/shortcut.cpp). Visual shader gains a light_vertex port. Regenerate metadata/godot-4.8.json and metadata/docs/godot-4.8.json and rewrite the research note.

## A4. MeshLibrary navigation_mesh_transform fix
stable scene/resources/3d/mesh_library.cpp:420 binds the navigation transform setters (beta2 :420 bound mesh_transform's). Names and order unchanged. No repo change.

## A5. SDK, packages, harness
- Stable packages: F:/Godot/4.8-stable/*/GodotSharp/Tools/nupkgs has Godot.NET.Sdk / GodotSharp / GodotSharpEditor 4.8.0.
- `godot/test-checks.ps1:102,693` use the literal 4.8.0-beta.2 (stub data, still passes; relabel to 4.8.0). `godot/compare.ps1:50` and test-checks :979-987 version lines (stub data). Version parsing is major.minor, unaffected.
- GodotTools ProjectUtils (csproj Sdk rewrite) and target framework logic unchanged; only Microsoft.Build.Locator was bumped.

## Beta2 vs stable: compared and found unchanged (identical after CR strip)
variant_parser.cpp/.h, ucaps.h, ustring.cpp/.h, node_path.cpp, color.cpp, string_name.h, resource.cpp, resource_loader.cpp, resource_saver.cpp, resource_importer.cpp, resource_uid.cpp, naming_utils.cpp, editor_export_plugin.cpp, editor_plugin.cpp, editor_file_system.cpp, dependency_editor.cpp, editor_run.cpp, editor_run_bar.cpp, editor_resource_picker.cpp, grisu2 code (only README and patch path text differ). Every other _get_property_list / PropertyListHelper registration (ADD_PROPERTY diff over scene, servers, modules, core shows only the items above). Importer classes and recognized extensions: no difference.
Changed but irrelevant: animation.cpp (interpolation), animation_mixer.cpp (track weights), tile_set.cpp (ordered_insert, same order), bindings_generator.cpp (LineBase3D enum list only), csharp_script.cpp (_set now honours a false return; path change refreshes exports; rg finds no _Set override in the addon), editor_export_platform.cpp (autoload uid paths resolved), project_settings.cpp refresh_global_class_list (now merges after a PCK mount), core_bind.cpp (ClassDB.class_call_static errors), font.cpp (BMFont validation), renderer_viewport.cpp (XR only), subviewport_container.cpp (min size from children; preview rects just follow the engine), viewport.cpp (shortcut propagation), Node.replace_by lost a parameter (no user in the addon), Control layout/TabContainer runtime fixes.

# B. 4.7.2 to stable: not handled by godot-xaml yet

All of B existed in beta2 too. Family gaps in `src/GodotXaml.Core/Conversion/DynamicPropertyFamilies.cs` (each breaks byte-identical round trip order; B7 and B8 can also break load order). Each needs a 4.8 fixture.

1. Theme sounds: stable scene/resources/theme.cpp:172-177 lists `<type>/sounds/<name>`; repo :600 regex lacks `sounds`. Add `|sounds`.
2. PopupMenu / MenuButton `indeterminate`: scene/gui/popup_menu.cpp:3726, menu_button.cpp:224, between checked and id; repo :428 `PopupItemKeys` lacks it. Add after "checked". OptionButton unchanged.
3. MeshLibrary `item/N/category`: scene/resources/3d/mesh_library.cpp:409, between name and mesh; repo :461-472 `MeshLibraryItemKeys` lacks it. Add. (Now a PropertyListHelper; other order same.)
4. CopyTransformModifier3D / ConvertTransformModifier3D `settings/N/global`: copy_transform_modifier_3d.cpp:99 (after invert), convert_transform_modifier_3d.cpp:165 (after reference/range_max); repo :366 `CopyKeys`, :369-381 `ConvertKeys`. Insert before "relative".
5. IterateIK3D `settings/N/joints/M/use_rest_for_limitation`: iterate_ik_3d.cpp:133 (after limitation/rotation_offset); repo :216-224 `IterateJointKeys`. Append.
6. Skeleton3D `bones/N/skin_scale`: skeleton_3d.cpp:242 (after scale, before bone_meta); repo :46-58 `BoneKeys`. Insert after "scale".
7. New class BoneSpaceAdjuster3D: scene/3d/bone_space_adjuster_3d.cpp:81-105, `settings/N/{bone_name,bone,use_bone_skin_scale,bone_scale}`, sized by `setting_size` (:220); its _set fails before resize (:42). No row. Add SizedFirst with that key order.
8. New resource VisualShaderGroup (registered modules/visual_shader/register_types.cpp:68): visual_shader_group.cpp:353-358 lists `input_port_N/{name,type}` (sized by input_port_count), `output_port_N/{name,type}` (output_port_count), then `nodes/<id>/{node,position,size,input_ports,output_ports,expression}` and `nodes/connections` (shader_graph.cpp:176-194; note no graph-type segment). shader_graph.cpp:86-88 creates a node only on `node`; ports must precede nodes and connections. No rows. Add two SizedFirst rows, an OnKey row (reuse VisualShaderNodeKeys) and a connections row after them.
No change needed: AudioEffectEQ (hint suffix), Window/Control theme_override_sounds (metadata carries the items, e.g. godot-4.8.json:8791), VisualShader (same names, now via ShaderGraph), AudioStreamRandomizer (file moved), ColorPicker ADD_ARRAY removed (no stored family found), AnimationNodeBlendSpace2D.triangles (already rowed at :697-699).

9. Text loader now rejects a `[node]` with no name: stable resource_format_text.cpp:201-207 "Missing 'name' field from node tag" (4.7.2 accepted it). Repo `src/GodotXaml.Core/Tscn/TscnReader.Sections.cs:173` keeps the unassigned name. Change: report a load error when reading for 4.8 (or leave, if the reader's version-less leniency is intended), pinned by TscnReaderTests (:208).
10. New imported type .stex (StreamedTexture2D): stable scene/resources/streamed_texture.cpp:627 loader claims "stex", written by ResourceImporterStreamedTexture. `godot/addons/godot_xaml/XscnPreviewReferences.cs:168-197` `OwnLoaderExtensions` lacks it, so by the code at :455-464 a scripts-off preview reaches a .stex with no .import sidecar (the imported target) as UnknownExtension and refuses it. Add "stex"; update the comment and DECISIONS list. Not run.
New resource base extensions: none (RES_BASE_EXTENSION sets equal).
Text format: no new constructs in stable. Object() pretty print is already handled (GodotValueWriter.cs:131). Typed containers write the same text (write_container_type refactor). ucaps Unicode 18 already in GodotCaseTables.g.cs; naming_utils.cpp identical to 4.7.2.

# C. Places naming beta 2 paths or line numbers

Path / version mentions (repoint to stable):
- CLAUDE.md:19; docs/DEVELOPMENT.md:65; docs/ARCHITECTURE.md:63 (symbols GodotSharpEditor._EnablePlugin :459 and EnsureGodotSdkIsUpToDate still exist) and :409 (Sdk string 4.8.0-beta.2 becomes 4.8.0 by inference; not run).
- tools/case-tables/generate.ps1:37 default '4.8-beta2' and GodotCaseTables.g.cs:2 header (table content unchanged; rerun to relabel).
- tools/scene-fixtures/README.md:16 (engine path); godot/compare.ps1:50 (example version line); godot/test-checks.ps1:102, :693, :979-987.
- README.md:32, :74; docs/guide/getting-started.md:17; CHANGELOG.md:9; docs/README.md:11; docs/research/2026-11-06-godot-4.8-beta2-metadata.md (:5, :9-11 are a dated record).
- tests/.../TscnWriterTests.cs:346 ("saved by Godot 4.8 beta 2").

Line citations into 4.8:
- HOLD: variant_parser.cpp (file unchanged, incl. GodotValueWriter.cs:131 ":2084-2109"), ustring/node_path/color/resource/resource_loader and the other unchanged files above; scene/3d/light_3d.cpp:612-615 (research :68); packed_scene.cpp:2700 (_bundled binding, XscnToTscn.cs:141).
- SHIFTED: spin_box.cpp:840-848 (research :77) is now :848-853. packed_scene.cpp 4.8 :1441-1463 (XscnToTscn.cs:299) shifts +3.
- SHIFTED in resource_format_text.cpp (XscnToTscn*.cs "4.8 :" numbers): _find_resources is stable :1596-1660 (cited 4.8 :1614-1710 / :1631 / :1636-1676 / :1642-1676 / :1645: about -18); save() starts :1703; :1986 and :1871-1873 / 2228-2233 / :830-833 need re-reading.
- GONE (the code does not exist in stable): 4.8 citations of resource_format_text.cpp :186-408, :402-408, :674-681, :697-836, :758-764, :822-828, :859-899, :1721-1866, :2073-2075, :2114-2139 in TscnDocument.cs:94, TscnReader.Sections.cs:22-23, :99, :158, :255, :287, :318, :346, :362, :367; TscnWriter.cs:10-11, :47-48, :80, :164, :181, :196; XscnToTscn.cs:210; XscnToTscn.Scene.cs:105; TscnReaderTests.cs:394-540; TscnWriterTests.cs:266, :346, :360; tools/scene-fixtures/scene48_cases.gd:53, :67, :93, :111, :121.
- Citations without a version tag are 4.7.2's; not re-checked.

# OPEN DECISIONS
1. x:Scene and embedded scenes: delete the feature (model, fixtures, checks, docs, diagnostic codes), or keep parsing them and refuse under every version. Also whether a beta2-written .tscn/.xscn holding them gets a migration (stable cannot load the .tscn; decoding to _bundled is new work) or only an error. CHANGELOG.md:7-8 shows whether it is unreleased.
2. Whether the four new-in-4.8 items in B (BoneSpaceAdjuster3D, VisualShaderGroup, stex, missing-name) are in GXAML-290; recommended yes.
3. Whether DynamicPropertyFamilies rows keyed on 4.8 need a version gate: an added key in an existing list does not (4.7 files lack it).

# DOC DRIFT
- docs/DECISIONS.md "Godot 4.8 scenes" (and docs/format/README.md:309-338, ARCHITECTURE.md:255-257) say 4.8 writes [resource] and nested scenes; stable resource_format_text.cpp:699-703, :1860 do not. Docs wrong; owner DECISIONS.md.
- docs/DECISIONS.md:105 lists theme-override families without sounds; metadata/godot-4.8.json:8791 has theme_override_sounds. Doc incomplete; owner DECISIONS.md.
- CLAUDE.md:19 still names beta2 "until 4.8 stable replaces both"; stable is installed. Owner CLAUDE.md.
- DynamicPropertyFamilies.cs header comment says "Read from the Godot 4.7.2 source", which is why the 4.8 families are missing (code comment, not a doc file).

# TASK INDEX GAP
Row "Move godot-xaml to a new Godot version": CLAUDE.md engine paths; scene/resources/resource_format_text.cpp and packed_scene.cpp diff (format); every _get_property_list and PropertyListHelper diff against DynamicPropertyFamilies.cs; new loaders against XscnPreviewReferences.cs extension lists; tools/metadata-dump, tools/class-docs, tools/case-tables; tools/scene-fixtures 4.8 regeneration; godot/checks, godot/compare.ps1; docs/guide/upgrading.md, README.md, CHANGELOG.md.

# MISSING ENTRY POINT
none
