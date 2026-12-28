# Preview with scripts off: the guard for paths in strings, classes and the editor around it

Design for GXAML-301 (a shader `#include` can load a project script with scripts off), GXAML-302 (RichTextLabel BBCode can load a scripted resource), GXAML-306 (refuse editor-only and extension classes) and GXAML-307 (keep a scripts-off document out of the editor around it). It comes from a design review over the measurements in GXAML-301's comments ("the map" below: the case table, the grammars, the include bases).

Built: the class refusal (`XscnPreviewClasses`), the translation containment, the preview's own 3D world with the default sun and sky (`XscnPreviewWorld`), the dropped properties (`XscnPreviewReach`), the emptied NodePaths (`XscnPreviewPaths`), the two path finders of the core (`src/GodotXaml.Core/LoadPaths/`).

Also built: the judge over them (`XscnPreviewStrings`), its following of each shader file's includes (`XscnPreviewStrings.Verdicts`, `XscnPreviewShaderFiles`) and the `VisualShader` rule (`XscnPreviewVisualShaders`).

Also built: the judge of a text resource a string names, which is loaded with no stripped copy (`XscnPreviewStrings.NamedResources`; [`../DECISIONS.md`](../DECISIONS.md), "The preview server": Text resources a string names).

Also built: the judge's proof against the paths Godot asks its loaders for (GXAML-333; [The proof against Godot's loads](#the-proof-against-godots-loads)).

Built: the load guard (`XscnPreviewGuard`, `XscnPreviewGuardLoader`) with its canary and its stand-ins, and the report that feeds it the paths the judge accepts (`XscnPreviewReferences.ReportAccepted`, `XscnPreviewInstances.Accepts`). The guard is armed around the scripts-off build (`XscnPreviewScene.LoadStripped`).

Also built: the guard's editor checks, which drive the preview server in a real editor (E13, E16, E23 and E24 in `tools/editor-checks/addons/editor_checks/`). [The guard](#the-guard) and [Invariants and sites](#invariants-and-sites) say how the guard works.

The engine behaviour is read from source, and [Probes](#probes) records what runs on 4.7.2 and 4.8 showed.

Owner ruling: with scripts off, the preview refuses a shader include or a BBCode path that names a file that could run code, with `GXC0121` naming the path. Includes of `.gdshaderinc` files, images, and resources that hold no script still preview. A scene that uses a native-extension class is refused, naming the class.

Orchestrator decisions, open to the owner:

- The three-part design below is taken as recommended: the text judge decides, the load guard backs it up, containment closes the moments neither covers.
- The judge and the guard both ship, on one condition: a canary load proves the guard at arming and at disarming, and an unanswered canary refuses the preview. The headless checks run the check at disarming.
- The guard covers the build alone, not the scene's entry into the tree ([The guard](#the-guard)).
- A `.gd` or `.tscn` named by BBCode is refused too, although the type hint stops it today. An imported font is refused until GXAML-204 (preview a scene that uses a compressed imported font).

Owner ruling on the parsers: the ports of Godot's comment stripper, tokenizer and BBCode path scan live in the core library, `src/GodotXaml.Core`, as plain string code with one variant per Godot version. The core's xUnit suite replays them against paths recorded from each Godot version, and the preview's judge in the addon calls them.

Owner ruling on the release: the judge ships alone in this release (GXAML-331 to GXAML-333), and the guard in the one after it (GXAML-334).

Owner ruling on the order: GXAML-306 and GXAML-307 come first in the next release, right after GXAML-294.

## Why translation is contained

With the editor's View > Preview Translation on, a translated string holding an `[img]` path would run a project script through the preview server, with scripts off. `PackedScene.Instantiate` sets `text` while the node is outside the tree, and such a node translates in the main domain (`node.cpp:1387`), so the preview viewport's own domain cannot cover the build.

So the main domain is off for the build ([`DECISIONS.md`](../DECISIONS.md), "The preview server", Translation). The editor keeps that domain off unless Preview Translation is on, and remembers the choice per project.

## Recommendation

A mix in three parts: **A decides, B backstops, containment removes the moments neither covers.** Line numbers are 4.8's. What was not run under [Probes](#probes) is read from source; by diff, 4.7.2's `_load`, `_load_start` and `exists` are identical to 4.8's.

1. **Judge (A)**: the map's exact ports, run before anything is built. It is the only part that refuses in a correct build, and the only one that can point at the string.
2. **Guard (B)**: one front loader, armed on the main thread for the synchronous build outside the tree, and proved by a canary. It answers a path that is not known to be safe with a throwaway object; the preview is then refused with GXC0121 naming that path. [The guard](#the-guard) has its rules.
3. **Containment**: the main translation domain off for the build, a private one on the preview viewport while it is shown, and the scene freed as today.

**A alone fails open on drift.** It reimplements two engine parsers, the two engines already differ, and users run a new Godot before our fuzz does.

**B alone has holes an attacker who knows the project would pick:**
- A cache hit returns before any loader is asked (`resource_loader.cpp:799`). A `@tool` Texture2D subclass held by an open scene has `_draw_rect` and `_get_width` virtuals (`texture.cpp:142-150`), so `[img]` to it runs `_get_width` during the build and `_draw_rect` when the picture is drawn (probe 5).
- An in-flight load of the same path is attached to (`:768`, probe 1); the editor's thumbnail thread loads project files (`editor_resource_preview.cpp:72`).
- Loads once the preview enters the tree are unguarded. The loader is global, so arming it then would answer other plugins' and the editor's own main-thread loads with a stand-in; a scene opened in that frame would lose its scripts and could be saved that way.
- A built-in script in a `.tres` makes no load call, so the guard must classify file content anyway.
- It cannot veto: a null or error result falls through to the next loader (`:284-294`, the GXAML-203 behaviour). It cannot make `exists` false (`:1247`), and need not.

What B sees well: the remapped path (translation remap, uid, `.remap`), the type hint, the import target (`resource_importer.cpp:191` re-enters `_load`), and sub-loads, which stay on the calling thread (`resource_format_text.cpp:508`).

**Reporting.** The picture is refused whole in both cases, as the ruling says. The judge's issue sits at the string; the guard's says the path "was asked for while the preview was built", which marks a judge bug.

## The guard

A scope is `XscnPreviewGuard.Run` around a build. It is armed in `XscnPreviewScene.LoadStripped` alone, only for a scripts-off build and only after the judge accepted the document. `XscnPreviewServer` only asks whether one is open.

**Why not the entry into the tree.** Entering a tree makes Godot ask for nothing it did not ask for in the build: the only two loads it reaches are RichTextLabel's, which parsed the same text when it was set, and the shader preprocessor's. But every node that enters emits the editor tree's `node_added`, so other plugins' code would run under the guard, on every render.

Scene tiles need nothing either: `XscnPreviewTiles.Try` already builds each placed tile scene, nested ones included, inside the build.

**The order of the path rules** (`XscnPreviewGuard.Intercepts`, then `LoadsAsItIs`), where the first that fits decides:

1. The canary is answered.
2. A `.cs` or a `csharp://` path is intercepted.
3. A path that is not written in its own `LocalizePath` form is intercepted, since Godot opens it as written.
4. A temp text the addon wrote and allowed (`XscnPreviewGuard.Allow`) gets the real file.
5. A path this preview's judge accepted gets the real file, the stripped copies included.
6. A path that names no file gets the real file (`MayNameAFile`). A network path counts as naming one, and so does a file with only an `.import` or a `.remap` beside it.
7. A path `XscnPreviewReferences.ClassificationInPlace` keeps gets the real file.
8. Every other path is intercepted, as is one the guard fails to judge.

The classifier alone would refuse every preview that references a scene or a theme, since it calls each text file unsafe until a copy is stripped. One report function, `XscnPreviewReferences.ReportAccepted`, feeds the accepted paths to the preview being built, which `XscnPreviewInstances.Accepts` answers from, and to the checks' probe.

**What gets a stand-in**: every intercepted path but a `.cs` or a `csharp://` one. Each of those is recorded and answered with an error code, after which Godot loads the real script, and the preview is refused: the C# runtime loads a type's script at the first `new` of it, and a stand-in there ends the editor (`CSharpLanguage::tie_user_managed_to_unmanaged`, `CRASH_COND(script.is_null())`).

**The stand-in** is a `PackedDataContainer`, a class no project file holds:
- RichTextLabel's texture and font casts drop it, and the shader preprocessor reports a wrong type. A right-typed one would be held by the scene.
- A plain `Resource` has the class of a project's scripted data resources, so `Resource::copy_from` would take it on a reload and reset the live object.
- Its path cache is preset to the original path (the path before a remap, or an import target's source file), so `Resource::set_path` returns early and it does not enter the cache. It stays empty when a resource is already cached by that path, which setting another would drop.
- An import target behind a remap is cached under a path no loader is told, and a recorded `uid://` path is no cache key. So disarming looks for each stand-in by its own path and takes it out of the cache.

**Failing closed.** An exception in one of the loader's methods reaches Godot as an empty answer, and an error code from `_Load` makes it ask the next loader; either way the real file loads. So `Intercepts` and `Answer` catch everything and record it, and `Answer` falls back to a spare stand-in made at arming.

A load is recorded by `_Load`, not by `_RecognizePath`, which existence tests ask too; a path the guard fails to judge is recorded wherever that happens.

**One scope at a time.** The armed state is static, and `Run` throws while a scope is open (`XscnPreviewGuard.IsOpen`). A scope open when a server steps means a nested main-loop iteration inside a preview's build, so every preview server waits until it closes (`XscnPreviewServer.Step`).

**The canary** is a real `.tres` in the addon's temp folder, new for each scope and deleted at its end, loaded with the cache ignored. It is answered when the load gives the scope's own stand-in for it, and it is not recorded. A path that does not exist proves nothing: with the guard behind the text loader, the text loader fails and the guard still answers.

**Registration** is lazy: at arming, when the canary goes unanswered, the guard is added at the front and the canary asked again. A canary unanswered then, or at disarming, refuses the preview, even if adding the guard again would work. Adding it at plugin enable would not last, since the engine drops every scripted loader on each script class update, which a first scan and every C# assembly reload cause.

`XscnPreviewGuard.Remove` takes it out, only when present, since removing an absent loader prints an error. It asks Godot with a path no loader claims and repeats until the guard goes unasked, since a scope opened behind another front loader has added it a second time; when it cannot, it warns and leaves the loader.

The plugin calls `Remove` before an assembly reload and when it leaves the tree (`XscnEditorPlugin.OnBeforeSerialize`, `_ExitTree`): a guard left in place would come back alive after the reload, unknown to the new assembly. Turning the preview server's setting off leaves it. It is never a `[GlobalClass]`: the engine would add a second one at the back.

The editor checks do not show that the call before a reload is needed: E16 passes without it, since Godot drops scripted loaders around a reload by itself.

Unarmed or off the arming thread, `_RecognizePath` returns false without judging the path. `_Exists` always returns false. `_GetResourceUid` always returns -1, or the engine tries to open a `.uid` file for the guard on each uid query.

## Invariants and sites

1. Every string in every home is judged by both grammars, never by class or `bbcode_enabled`: `XscnPreviewStrings`, called by `XscnPreviewInstances.Judged` for the document and each stripped copy. A connection's bound values go with the connection.
2. Include candidates are judged under every known tokenizer variant (4.7.2 and 4.8), whatever engine runs. This replaces the map's invariant 3: a union needs no version switch and fails closed.
3. One classifier, `XscnPreviewReferences`: the judge resolves with `LoaderPath`, classifies each of `LoadedFiles` by `ClassificationInPlace`, reads each shader file among them for its includes and judges each text resource among them by its content; the guard uses the same classifier beside the accepted paths, and never re-enters `ResourceLoader`.
4. A candidate naming no file, sidecar or remap is safe (map decision 1).
5. A VisualShader's strings are judged by a rule of their own (`XscnPreviewVisualShaders`, over `GodotVisualShaderStrings`), since Godot joins them, replaces port names, and only then strips comments, so a comment in one string hides nothing for certain. It covers a `VisualShader`, a `VisualShaderGroup`, a `ShaderGraph`, their nodes and a class that may be one, and every write of a property:
   - A `nodes/` property has the form Godot writes, and every other part of a property's name between its slashes is an ASCII identifier. A node's `size`, ports and `expression` follow a `node` that is a sub-resource of a class that has them.
   - A port name or a parameter name is an ASCII identifier; a parameter, varying or input name may also be empty or `[None]`. A list of ports is written as Godot writes it. An enum name holds no double quote, backslash, `#`, `*` or line break.
   - A `VisualShaderNodeGlobalExpression` is judged as written, comments included: a double quote stands only on a line that is blanks, then `#include "path"`, then anything without a double quote. The path is not empty and holds no backslash, `#`, `*` or NUL. Each such path is judged like any other, and one in a group is a whole path. One whose node has a port is refused, since Godot writes its text again with the port names replaced.
   - Every other string holds no double quote, and a property that takes text has a String or a StringName or is refused: Godot turns any other value into text, and a resource's text starts with its unescaped name. A resource is accepted only on a property that holds one, and a container that holds a string, a resource or an object is refused.
   - A `VisualShader`'s own `code` and its `preview_params/` values are left out.
   - Anything else is refused with GXC0121. The cost: an `#include` inside a `VisualShaderNodeExpression`, a quoted word in a comment, a relative include in a group, and the `size`, ports or `expression` of a node kept in a file of its own, are refused.

   On any class, a value on `text`, `bbcode_text` or `code` that Godot would join or print into text (a container, a NodePath, a resource reference) is refused: Godot makes one text of it, so a path can be split over its items, a resource's unescaped name included, and Godot never saves one there. No other property hands a container's text to a loader.
6. The guard is armed only for a scripts-off build, on the main thread, around `XscnPreviewScene.LoadStripped`, and disarmed in `finally`. A canary proves it at both ends.
7. A guard record or an unanswered canary refuses the preview, by `BuiltScene.Refusal`, and frees the root, which never enters the tree. A stop of the server wins over the refusal.
8. No stand-in stays in Godot's cache once its scope closes, or outlives the refused root, but for one that a load on another thread attached to.
9. Translation is contained in two scopes, which together replace judging messages (map decision 4):
   - **Build scope**: the main domain's `Enabled` is false for the synchronous build and restored in `finally`, because a node outside the tree translates in the main domain. What this does to other threads that translate at that moment was not measured.
   - **Show scope**: the preview viewport has a private, empty domain, set before the root is added (`XscnPreviewServer`, `:770-780`). `translation_domain` is a bound method, not a property (`object.cpp:1985`), so no document can override it.

   Neither scope covers a scene tile, whose nodes are made outside the tree after the build scope has closed. So the strip also writes `auto_translate_mode` Disabled first on every node that may be a `RichTextLabel`, the only class that turns translated text into a load, and drops every other write of that mode.

   Accepted: a `TextMesh` is a resource and always translates in the main domain (`primitive_meshes.cpp:3696`), so its text is still looked up while Preview Translation is on. No load follows from it.
10. In tests, every path the recorder saw, but those of the texts the load route writes and the guard's canary, is one the judge lets load as it is on disk, and a refused document makes Godot ask for none.

## The proof against Godot's loads

`Checks.PreviewProof.cs` puts `RecordingLoader` in front of every loader, the guard's included, while a document previews with scripts off, so it notes each load and existence test, with the path as Godot remapped it. A path the judge missed is therefore noted before the guard answers it.

`XscnPreviewReferences.JudgedProbe` reports each path that may load as it is on disk: a safe one with the files that may load in its place, an importer's target the judge keeps, and a stripped copy. A script, a refused file and a file only a copy of which may load are never reported, so Godot asking for one fails the check.

The documents are hostile ones (text, visual shaders, references, sidecars and named resources), honest ones, the repo's own scenes and resources, and random ones put together from BBCode and shader code. Each hostile one is also previewed with scripts allowed, where Godot has to ask for the hostile file and run its script, so that a document which shows nothing cannot pass.

`VisualShader::add_node` cleans a parameter's name, so a visual shader input that hides a path in one makes Godot ask for nothing; the inputs used put it where Godot keeps it. Godot 4.8's `ShaderGraph::add_node` cleans none, so there such an input in a `VisualShaderGroup` does load the file, and the judge's rule on parameter names has to stay.

What the proof does not show:

- The checks run headless, so a load that only the editor or a renderer makes is not seen. Two such loads the check asks for itself: a visual shader's code, and a placeholder's scene.
- A path already in Godot's cache is not asked for. A document whose own files are cached before it previews fails the check; the repo's scenes and resources are not held to that.
- A query for a file's type, script class or uid does not reach the recorder, nor does a `.remap` or `.import` Godot opens itself, though a `Resource()` value inside one does.
- The scene `preview_move_layer.tscn` is left out, since freeing it outside an editor ends Godot with heap corruption.

## Actors and moments

| Moment and source | Covered by |
|---|---|
| Build, synchronous, main thread: each `text`, `bbcode_enabled` or `scroll_active` set re-parses (`rich_text_label.cpp:7572, 7606, 5561`); `Shader::set_code`; `ShaderMaterial::set_shader` forcing `get_rid` (`material.cpp:402`) | judge and guard |
| A VisualShader nothing compiled: its update is never queued (`modules/visual_shader/visual_shader.cpp:2314`) | no load on either engine; the judge still refuses its string |
| Enter tree: `NOTIFICATION_POST_ENTER_TREE` sends `TRANSLATION_CHANGED` (`node.cpp:188`), which parses the text again (`rich_text_label.cpp:2781`), so each path is asked for again | judge; the guard saw the same text in the build |
| Scene tile: `TileMapLayer` instances its tiles in a deferred update after the viewport entered the tree, and again on a later TileSet change (4.7.2 `scene/2d/tile_map_layer.cpp:1637`, 4.8 `modules/tilemap/tile_map_layer.cpp:1630`) | judge; the guard saw the same scenes in the tiles' trial, except after a later TileSet change |
| While shown: TRANSLATION_CHANGED or layout direction re-parses (`:2780`); an include's `changed` recompiles (`shader.cpp:64`) | judge only: same strings, same paths, given invariant 9 |
| Other threads: thumbnail, import and scan; RichTextLabel's `threaded` only shapes (`:4041`) | not the preview's; the guard ignores them |

## Case rows that must become tests

All the map's case-table rows, plus one per gap. The rows on what the guard answers, its canary, another thread and a held resource are checks in `Checks.PreviewGuard.cs` (C380 to C389, and C395 for a preview's own build), and C334 previews the proof's honest documents with it armed.

In a real editor, E23 holds a `@tool` texture in the cache and names it by `[img]`, E24 covers the `class_name` script row and E16 the assembly reload row. The first scan row has no check: a render waits while the editor scans and only a render adds the loader, so a first scan finds none to drop; E13 shows an editor's first render adding it.

| Case | Expect |
|---|---|
| `[img]` to a `@tool` scripted texture already loaded and held | refused by the judge |
| Same path with `LoadThreadedRequest` outstanding | refused, whatever the timing |
| VisualShader with a global-expression include, not assigned to a material | refused |
| A hostile file loaded inside a scope the check arms itself | the stand-in, and a refusal naming the file; no script runs |
| A path taken out of the accepted set | refused, naming it |
| Every honest document of the proof, with the guard armed | previews |
| The guard removed inside the scope; another loader in front that answers `.tres` | refused |
| A guard method that throws | refused; no script runs |
| The first `new` of a C# type inside the scope | the real script, and a refusal |
| A scripted resource reloaded inside the scope | keeps its values |
| Main translation domain switched on first; text is a key whose project translation holds `[img]evil.tres` | previews the key, nothing asked |
| `[img]` to a `.tres` with a built-in script | refused by content |
| `[img]res://p/icon.png` under the guard (asks for the `.godot/imported` file) | previews |
| `[img]icon.png` with a translation remap to `evil.tres` | refused, naming the target |
| A referenced `.tscn` whose RichTextLabel names `evil.tres` | refused |
| `evil\⏎Z\⏎.gd` | both `evil.gd` and `evilZ.gd` judged on either engine |
| `resource_access_flags = 31` with an OS path (4.8) | refused |
| After a guard refusal | `HasCached(path)` is false; a normal load returns the real type |
| Guard registered but unarmed; guard armed with a worker-thread load | the real resource both times |
| First scan of a project with no `.godot`, then a build | the guard answers the canary |
| A `class_name` script added, then a build | the guard answers the canary |
| An assembly reload, then a build | the guard answers the canary |
| A build whose canary goes unanswered | refused |
| `[b]hello[/b]`; a Label whose text is `#include "x.gd"` naming no file; `safe.gdshaderinc` | preview |

- **Where the ports live.** They are pure string functions in `src/GodotXaml.Core/LoadPaths/`, where xUnit replays an engine-recorded corpus per Godot version (string to asked paths). The fuzz with the recorder stays as a Godot-side check.
- **Fixtures.** The map's rig ran `--scene`, which is game mode. In the editor only `@tool` scripts run on load (`gdscript.cpp:853, 889`), so editor-check fixtures need `@tool`; the rule stays "holds a script". A draw marker goes in `_draw_rect`, which is what RichTextLabel's drawing reaches.

## Upkeep per Godot version

- Diff the tokenizer and comment stripper in `shader_preprocessor.cpp` and the four load sites in `rich_text_label.cpp`; add a variant if they changed.
- Rerun the census, fuzz and corpus; the stand-in and fall-through tests re-prove `_load` and `set_path`.
- Extend ARCHITECTURE's "Take a new Godot version's loader extensions" row.

## Siblings: one structure

- **Judges**: an ordered list run by `Judged` over one document walk: text Godot reads differently, classes and `Object()` values (GXAML-306) with node names, then strings (GXAML-301, GXAML-302), then references. GXAML-306 goes before strings, because refusing every `Object()` removes the inline-Object include base and every string home inside an `Object()` value.
- **Build scope**: switches the main translation domain off around `LoadAndInstantiate`, with the guard armed around both.
- **Show scope** in the server: the private translation domain, and GXAML-307's windows and 3D world.

No abstraction beyond that list and two scope types.

## Leave out

- Arming the guard while the scene enters the tree or is shown.
- A switch in the product that turns the judge off for a check: a check arms a scope itself, or takes a path out of the accepted set.
- A guard without the canary.
- Forcing deferred shader work inside the build: calling `GetCode()` would cause the only load there is.
- Right-typed stand-ins, and drawing without the image.
- Adding and removing the loader per render.
- Judging translation messages, a version switch, and enumerating the cache.
- Imported fonts (GXAML-204).
- A foreign plugin's loader registered at the front later; note it in DECISIONS.

## Strongest argument against

The guard could be test-only, as the rig's recorder was. The fuzz says the ports miss nothing, so in the product the guard adds a global hook that crosses into C# on loader queries across the editor, with assembly-reload and thread risks, it is silently removed on every script class update, and it is blind exactly where a careful attacker aims. My answer is that it is what makes an engine version we have not fuzzed fail closed.

The probes showed no crash and little cost, so the judge and the guard both ship, on the condition that a canary proves the guard at arming and at disarming and an unanswered canary refuses the preview. The headless checks run the check at disarming. Without the canary the judge ships alone, since a guard registered once would give confidence without protection. The judge stays the only cover for the warm cache and for a load already in flight.

The limits of that evidence: one Windows machine and a small number of large-project runs, which a rare race would not show in. A worker thread querying loaders across a reload logs `Handle is not initialized` errors; the addon's own loaders already have this race, and the guard adds to it.

## Probes

Each ran on 4.7.2 and 4.8 in a windowed editor, and both engines gave the same answers.

1. **Stand-in with a preset path**: `HasCached` is false after a guarded load, by path and by `uid://`, and the next normal load returns the real type. A load of a path with a `LoadThreadedRequest` outstanding is not asked, and its script runs.
2. **Translation domains**: the preview's scene root inherits `godot.editor` from the host plugin. A private viewport domain does not cover the build; with Preview Translation on, only switching the main domain off keeps a translated `[img]` from running a project script.
3. **Unassigned VisualShader**: it never asks by itself, in the build or in later frames. Calling `GetCode()` makes it ask.
4. **First scan and import of a large project**: a guard registered once is gone before the scan ends. Kept registered, it showed no crash and a small fraction of a second of thread time inside C#.
5. **Warm cache**: a held `@tool` texture is not asked, and runs `_get_width` in the build and `_draw_rect` when shown. A cold one answered with the stand-in runs nothing, and entering the tree asks for it again.
6. **Assembly reload**: no live guard is left at the front, nor after a `class_name` script is added. Adding it again when a canary goes unanswered puts one back.

## The editor around the preview, measured (GXAML-306, GXAML-307)

Measured in a real editor on Godot 4.7.2 and 4.8 through the preview server; tables and sites are in GXAML-307's comments. All four claims of GXAML-307 hold, and more was found:

- A `resource_path` in the document registers its resource under a project path, and the user's next ordinary scene save writes it out: existing `.tres` files were overwritten and new files created.
- `RemoteTransform2D`, `RemoteTransform3D` or `BoneAttachment3D` can move nodes of the scene the user has open, and the next save writes the change.
- A `ProjectSettings` or `AudioServer` node, an `Object(ProjectSettings)` value, or a native `PopupMenu` in an instanced `.tscn` crashes the editor.
- A `ViewportTexture` with the path `/root` puts a picture of the whole editor in the reply.
- On Godot 4.8 an autoplaying audio player sounds. `XROrigin3D.world_scale` and `ShaderGlobalsOverride` change the editor's own state.

What the preview must do:

- **Classes**: a node type is an instantiable core-API class that is a Node, a resource type one that is a Resource, and neither is a Script. Core API alone is not enough, since `ProjectSettings` and `AudioServer` are core. Every `Object(...)` value is refused; Godot does save one for metadata holding a plain object, so the message names the property and the class. With scripts off a `CameraTexture` is refused by name (owner's ruling), since its constructor turns on the computer's cameras.
- **Dropped in every home** (instances, referenced resources and `_bundled` too): `resource_path`, `force_native`, `use_native_dialog` and the other native-window flags, `world_scale`, audio `autoplay` and `playing`, `ShaderGlobalsOverride` values. A window is drawn in the picture with `exclusive = false`, and a `StatusIndicator` is hidden.
- **Own world**: the preview viewport gets its own World3D and embeds sub-windows.
- **NodePaths** that are absolute, or climb too far, are emptied; the preview still draws. A scene file's root may not climb at all and every other node may climb one level, in text and in a `_bundled`; where the text does not give the starting node, the path is judged as the root's own. The rule, what counts as a path, what is dropped or refused beside it, and why no exact depth is judged: [`../DECISIONS.md`](../DECISIONS.md), "The preview server": NodePaths.
- **`ProcessMode = Disabled`** on the preview viewport is a second defence, with scripts off only, and every node's own `process_mode` is dropped, since it outranks a disabled parent's (`Node::_can_process`). Measured in the editor on 4.7.2 and 4.8.0: scene tiles, BBCode text, containers, windows, buttons and `AnimatedSprite2D` draw the same bytes; 2D and CPU particles are drawn about one step earlier, and the BBCode wave, rainbow and shake effects at time 0.

These five are orchestrator decisions, open to the owner, and so are refusing old class names such as `Spatial` in a `.tscn` and refusing an editor-API node in a user's own tool scene (documented in the limitations page).

**Light in its own world** (owner's ruling, on the mock [`canvases/preview-unlit-3d/index.html`](canvases/preview-unlit-3d/index.html)): a 3D scene previews with the editor's default sun and sky, which it borrowed from the editor's world before. As in the editor's 3D view, a scene with a `DirectionalLight3D` of its own gets no added sun, and one with a `WorldEnvironment` no added sky.

The values are `Node3DEditor::_load_default_preview_settings`'s and `_preview_settings_changed`'s (`editor/scene/3d/node_3d_editor_plugin.cpp`), never the user's changed ones, and the added nodes are the preview's own, outside the document's tree. Rendered with them in a viewport of its own world, the mock's scenes came out byte-identical to today's preview.

- Sun: rotation (-60°, 150°, 0), white, energy 1, shadows on with 4 splits, shadow distance 100.
- Sky: a procedural sky, top colour (0.385, 0.454, 0.55), ground colour (0.2, 0.169, 0.133), the horizon computed from the two, energy 1.
- Environment: linear tonemapping, glow on except under the Compatibility renderer, no ambient occlusion, no global illumination.

Editor check E19 (`check_preview_leaves_project`, `tools/editor-checks/addons/editor_checks/preview_checks.gd`) holds the preview to this in a real editor: it marks the open scene unsaved and saves it after the hostile previews, with no garbage collection between, since the project files are written at that save.
