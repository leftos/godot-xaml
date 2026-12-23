# Preview with scripts off: the guard for paths in strings, classes and the editor around it

Design for GXAML-301 (a shader `#include` can load a project script with scripts off), GXAML-302 (RichTextLabel BBCode can load a scripted resource), GXAML-306 (refuse editor-only and extension classes) and GXAML-307 (keep a scripts-off document out of the editor around it). It comes from a design review over the measurements in GXAML-301's comments ("the map" below: the case table, the grammars, the include bases). Nothing here is built; the engine behaviour is read from source, and the probes at the end say what a run must confirm first.

Owner ruling: with scripts off, the preview refuses a shader include or a BBCode path that names a file that could run code, with `GXC0121` naming the path. Includes of `.gdshaderinc` files, images, and resources that hold no script still preview. A scene that uses a native-extension class is refused, naming the class.

Orchestrator decisions, open to the owner:

- The three-part design below is taken as recommended: the text judge decides, the load guard backs it up, containment closes the moments neither covers. If probe 4 shows a cost or a crash, the judge ships alone and the recorder stays in the checks.
- The ports of Godot's comment stripper, tokenizer and BBCode path scan are pure functions with no Godot reference. They live in the addon, in files of their own that the core test project compiles by link, so xUnit reaches them and the core's public surface does not grow.
- A `.gd` or `.tscn` named by BBCode is refused too, although the type hint stops it today. An imported font is refused until GXAML-204 (preview a scene that uses a compressed imported font).

Owner ruling on the order: GXAML-306 and GXAML-307 come first in the next release, right after GXAML-294.

Order of work: GXAML-306 (it removes every string home inside an `Object()` value); GXAML-307; the probes; the judge with GXAML-301 and GXAML-302; the guard. One at a time, since all four edit the same addon files and `godot/checks/Checks.cs`, and after the second landing of GXAML-294 (remove the 4.8 betas' scene format), which edits them too.

## Recommendation

A mix in three parts: **A decides, B backstops, containment removes the moments neither covers.** Everything below is read from source (4.8 line numbers), not run; the probes at the end list what a run must confirm. By diff, 4.7.2's `_load`, `_load_start` and `exists` are identical to 4.8's.

1. **Judge (A)**: the map's exact ports, run before anything is built. It is the only part that refuses in a correct build, and the only one that can point at the string.
2. **Guard (B)**: one front loader, armed only for the synchronous build on the main thread. It classifies each path Godot really asks for with the same classifier and answers an unsafe one with a throwaway object; the preview is then refused with GXC0121 naming that path.
3. **Containment**: a private translation domain on the preview viewport, deferred shader work forced inside the build, the scene freed as today.

**A alone fails open on drift.** It reimplements two engine parsers, the two engines already differ, and users run a new Godot before our fuzz does.

**B alone has holes an attacker who knows the project would pick:**
- A cache hit returns before any loader is asked (`resource_loader.cpp:799`). A `@tool` Texture2D subclass held by an open scene has `_draw` and `_get_width` virtuals (`texture.cpp:142-150`), so `[img]` to it would draw it in the preview (probe 5).
- An in-flight load of the same path is attached to (`:768`); the editor's thumbnail thread loads project files (`editor_resource_preview.cpp:72`).
- Loads after the build are unguarded. The loader is global, so arming it while the scene is shown would answer the editor's own main-thread loads with a stand-in; a scene opened in that frame would lose its scripts and could be saved that way.
- A built-in script in a `.tres` makes no load call, so the guard must classify file content anyway.
- It cannot veto: a null or error result falls through to the next loader (`:284-294`, the GXAML-203 behaviour). It cannot make `exists` false (`:1247`), and need not.

What B sees well: the remapped path (translation remap, uid, `.remap`), the type hint, the import target (`resource_importer.cpp:191` re-enters `_load`), and sub-loads, which stay on the calling thread (`resource_format_text.cpp:508`).

**The stand-in is a plain `Resource`, never the asked type.**
- RichTextLabel's `Ref&lt;Texture2D&gt;` and `Ref&lt;Font&gt;` casts drop it (`rich_text_label.cpp:6403, 6272`); the preprocessor reports "resource type is wrong" (`shader_preprocessor.cpp:716` on).
- A right-typed stand-in is held by the scene, and `_run_load_task` registers it in ResourceCache under the unsafe file's path, so every editor load of that path meanwhile gets it.
- Preset `SetPathCache(originalPath)` on the stand-in: `Resource::set_path` then returns early (`resource.cpp:80`) and it never enters the cache (probe 1).

**Reporting.** The picture is refused whole in both cases, as the ruling says. The judge's issue sits at the string; the guard's says the path "was asked for while the preview was built", which marks a judge bug.

**Registration.** Add the guard once at plugin enable. Adding and removing per render shifts the static `loader[]` with no lock (`:1270-1283`) while worker threads iterate it. Unarmed or off the main thread, `_RecognizePath` returns false after one volatile read. Custom loaders are appended (`:1672`), so the addon's own loaders sit behind it.

## Invariants and sites

1. Every string in every home is judged by both grammars, never by class or `bbcode_enabled`: `XscnPreviewInstances.Judged` (`:94`) and each stripped copy (`:394`), over `XscnPreviewText.PropertyAndBindValues`.
2. Include candidates are judged under every known tokenizer variant (4.7.2 and 4.8), whatever engine runs. This replaces the map's invariant 3: a union needs no version switch and fails closed.
3. One classifier: the judge and the guard both call `XscnPreviewReferences.Classification` (`:435`) on `PlaceholderPath` (`:347`); the guard never re-enters `ResourceLoader`.
4. A candidate naming no file, sidecar or remap is safe (map decision 1).
5. A VisualShader string is self-contained: refuse one where the comment stripper or tokenizer ends inside a quote or comment (map decision 2), and judge containers joined as well as by element.
6. The guard is armed only inside `XscnPreviewScene.LoadAndInstantiate` (`:106`) on the scripts-off path, on the main thread, and disarmed in `finally`.
7. A guard record refuses the preview and frees the root: `Instantiate` (`:65`).
8. The stand-in is plain, path-preset and unreferenced after the call.
9. The preview viewport has a private, empty translation domain: `XscnPreviewServer` (`:770-780`). `translation_domain` is a bound method, not a property (`object.cpp:1985`), so no document can override it. This replaces judging messages (map decision 4).
10. In tests, every path the recorder saw was predicted by the judge.

## Actors and moments

| Moment and source | Covered by |
|---|---|
| Build, synchronous, main thread: each `text`, `bbcode_enabled` or `scroll_active` set re-parses (`rich_text_label.cpp:7572, 7606, 5561`); `Shader::set_code`; `ShaderMaterial::set_shader` forcing `get_rid` (`material.cpp:402`) | judge and guard |
| First flush after the build: a VisualShader no material forced (`visual_shader.cpp:2320`) | judge; guard only if the build calls `GetCode()` on it |
| Enter tree: `set_text` returns early (`:7560`; 4.7.2 `:2706`) | no load |
| While shown: TRANSLATION_CHANGED or layout direction re-parses (`:2780`); an include's `changed` recompiles (`shader.cpp:64`) | judge only: same strings, same paths, given invariant 9 |
| Other threads: thumbnail, import and scan; RichTextLabel's `threaded` only shapes (`:4041`) | not the preview's; the guard ignores them |

## Case rows that must become tests

All the map's case-table rows, plus one per gap:

| Case | Expect |
|---|---|
| `[img]` to a `@tool` scripted texture already loaded and held | refused by the judge; with the judge bypassed, the recorder shows no ask |
| Same path with `LoadThreadedRequest` outstanding | refused, whatever the timing |
| VisualShader with a global-expression include, not assigned to a material | refused; with the judge bypassed, the ask lands inside the build scope |
| Text is a key whose project translation holds `[img]evil.tres` | previews the key, nothing asked |
| `[img]` to a `.tres` with a built-in script | refused by content |
| `[img]res://p/icon.png` under the guard (asks for the `.godot/imported` file) | previews |
| `[img]icon.png` with a translation remap to `evil.tres` | refused, naming the target |
| A referenced `.tscn` whose RichTextLabel names `evil.tres` | refused |
| `evil\⏎Z\⏎.gd` | both `evil.gd` and `evilZ.gd` judged on either engine |
| `resource_access_flags = 31` with an OS path (4.8) | refused |
| After a guard refusal | `HasCached(path)` is false; a normal load returns the real type |
| Guard registered but unarmed; guard armed with a worker-thread load | the real resource both times |
| `[b]hello[/b]`; a Label whose text is `#include "x.gd"` naming no file; `safe.gdshaderinc` | preview |

- **Where the ports live.** They are pure string functions; put them where xUnit reaches them and replay an engine-recorded corpus per Godot version (string to asked paths). Whether that is the core is the owner's call, since it touches the core's boundary. The fuzz with the recorder stays as a Godot-side check.
- **Fixtures.** The map's rig ran `--scene`, which is game mode. In the editor only `@tool` scripts run on load (`gdscript.cpp:853, 889`), so editor-check fixtures need `@tool`; the rule stays "holds a script".

## Upkeep per Godot version

- Diff the tokenizer and comment stripper in `shader_preprocessor.cpp` and the four load sites in `rich_text_label.cpp`; add a variant if they changed.
- Rerun the census, fuzz and corpus; the stand-in and fall-through tests re-prove `_load` and `set_path`.
- Extend ARCHITECTURE's "Take a new Godot version's loader extensions" row.

## Siblings: one structure

- **Judges**: an ordered list run by `Judged` over one document walk: text Godot reads differently, references, classes and `Object()` values (GXAML-306), then strings (GXAML-301, GXAML-302). GXAML-306 goes before strings, because refusing every `Object()` removes the inline-Object include base and every string home inside an `Object()` value.
- **Build scope** around `LoadAndInstantiate`: arms the guard. GXAML-307's `resource_path` registration belongs here; it asks the same thing, what the build left in the editor's cache.
- **Show scope** in the server: the translation domain, and GXAML-307's windows and 3D world.

No abstraction beyond that list and two scope types.

## Leave out

- Arming the guard while the scene is shown.
- Right-typed stand-ins, and drawing without the image.
- Adding and removing the loader per render.
- Judging translation messages, a version switch, and enumerating the cache.
- Imported fonts (GXAML-204).
- A foreign plugin's loader registered at the front later; note it in DECISIONS.

## Strongest argument against

The guard could be test-only, as the rig's recorder was. The fuzz says the ports miss nothing, so in the product the guard adds a global hook that crosses into C# on every loader query in the editor, with assembly-reload and thread risks, and it is blind exactly where a careful attacker aims. My answer is that it is what makes an engine version we have not fuzzed fail closed. If probe 4 shows a cost or a crash, ship the judge alone and keep the recorder in checks.

## Probes

1. Stand-in with `SetPathCache` preset: is `HasCached` false after a guarded load, on both engines?
2. Which translation domain does the scene root get under the preview host (the editor root is `godot.editor`, `main.cpp:4651`; the edited scene root is the main one, `editor_node.cpp:9121`), and does a private domain return the key under `auto_translate_mode = Always`?
3. Does an unassigned VisualShader's update ask after `Instantiate` returns?
4. Guard registered through a first scan and import of a large project: calls, time, no crash.
5. The warm-cache hole in the editor with the judge bypassed: no ask, marker written on draw.
6. An assembly reload with the guard registered: one live instance at the front afterwards.

## The editor around the preview, measured (GXAML-306, GXAML-307)

Measured in a real editor on Godot 4.7.2 and 4.8 through the preview server; tables, sites and the check outline are in GXAML-307's comments. All four claims of GXAML-307 hold, and more was found:

- A `resource_path` in the document registers its resource under a project path, and the user's next ordinary scene save writes it out: existing `.tres` files were overwritten and new files created.
- `RemoteTransform2D`, `RemoteTransform3D` or `BoneAttachment3D` can move nodes of the scene the user has open, and the next save writes the change.
- A `ProjectSettings` or `AudioServer` node, an `Object(ProjectSettings)` value, or a native `PopupMenu` in an instanced `.tscn` crashes the editor.
- A `ViewportTexture` with the path `/root` puts a picture of the whole editor in the reply.
- On Godot 4.8 an autoplaying audio player sounds. `XROrigin3D.world_scale` and `ShaderGlobalsOverride` change the editor's own state.

What the preview must do:

- **Classes**: a node type is an instantiable core-API class that is a Node, a resource type one that is a Resource, and neither is a Script. Core API alone is not enough, since `ProjectSettings` and `AudioServer` are core. Every `Object(...)` value is refused; Godot does save one for metadata holding a plain object, so the message names the property and the class.
- **Dropped in every home** (instances, referenced resources and `_bundled` too): `resource_path`, `force_native`, `use_native_dialog` and the other native-window flags, `world_scale`, audio `autoplay` and `playing`, `ShaderGlobalsOverride` values. A window is drawn in the picture with `exclusive = false`, and a `StatusIndicator` is hidden.
- **Own world**: the preview viewport gets its own World3D and embeds sub-windows.
- **NodePaths** that leave their own scene are emptied; the preview still draws.
- **`ProcessMode = Disabled`** on the preview viewport is a second defence, once particles and `AnimatedSprite2D` are seen to draw the same.

These five are orchestrator decisions, open to the owner, and so are refusing old class names such as `Spatial` in a `.tscn` and refusing an editor-API node in a user's own tool scene (documented in the limitations page).

**Light in its own world** (owner's ruling, on the mock [`canvases/preview-unlit-3d/index.html`](canvases/preview-unlit-3d/index.html)): a 3D scene previews with the editor's default sun and sky, which it borrowed from the editor's world before. As in the editor's 3D view, a scene with a `DirectionalLight3D` of its own gets no added sun, and one with a `WorldEnvironment` no added sky.

The values are `Node3DEditor::_load_default_preview_settings`'s and `_preview_settings_changed`'s (`editor/scene/3d/node_3d_editor_plugin.cpp`), never the user's changed ones, and the added nodes are the preview's own, outside the document's tree. Rendered with them in a viewport of its own world, the mock's scenes came out byte-identical to today's preview.

- Sun: rotation (-60°, 150°, 0), white, energy 1, shadows on with 4 splits, shadow distance 100.
- Sky: a procedural sky, top colour (0.385, 0.454, 0.55), ground colour (0.2, 0.169, 0.133), the horizon computed from the two, energy 1.
- Environment: linear tonemapping, glow on except under the Compatibility renderer, no ambient occlusion, no global illumination.

The editor check must mark the open scene unsaved and save it after the hostile previews, with no garbage collection between: the project files were written at that save, so a check without it passes today.
