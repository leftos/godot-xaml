# Limitations

What godot-xaml does not do, or does differently from a `.tscn`.

## Platform

- **Godot 4.7 or 4.8 with .NET, tested on 4.7.2 and 4.8 stable.** The addon is C#, so the GDScript-only build of Godot cannot load it.
- **Android on Godot 4.7:** the addon needs .NET 10, and Godot 4.7 exports Android without a Gradle build only for a project whose Android target is `net9.0`, so an Android export needs **Use Gradle Build** on. Godot 4.8 targets `net10.0` and has no such limit.
- **One metadata file per Godot version.** Property types and enum names come from the metadata shipped with godot-xaml, for Godot 4.7 and 4.8: a file's `x:Godot` marker picks the version, and a file without one takes the running editor's, or outside the editor its project's.

  A later Godot version that renames or retypes a property can change how a file reads; such a release of godot-xaml will say so and say how to upgrade, with `godot-xaml upgrade` ([Upgrading to a new Godot version](upgrading.md)).

## Format

- **The scene format of the Godot 4.8 betas is not supported.** 4.8 stable reverted it, and a file holding it is refused. A `.tscn` or `.tres` gives a message starting `Godot 4.8 stable cannot load this:`, which says what to do: change `format=5` to `format=4` when the file has no `[resource]` section and no `[node]` inside a `[sub_resource]`, delete a scene's `[resource]` section, or move a built-in scene written as `[node]` sections into its own `.tscn` and instance it.

  A `.xscn` or `.xres` gives [`GX0122`](../format/diagnostics.md#gx0122-48-beta-scene-format). A built-in `PackedScene` stored as `_bundled` is not affected.
- **Order inside a script's exports, and inside a TileSet's own properties, is not kept.** An `.xscn` sorts attributes alphabetically. Converting back to `.tscn` restores Godot's order for everything else, but for the next item.
- **Some of an AnimationTree's parameter order is not kept.** Converting back lists a node's own parameters before its children's, and children by name. Godot's order can differ, and is lost, for blend space points whose names do not sort in index order, a custom animation node's children and own parameters, and blend tree nodes that were not added in name order.
- **godot-xaml 0.7.0 and older cannot read a grouped Theme** (a file with `x:ThemeType`), so update all your godot-xaml tools together.
- **godot-xaml 0.7.0 and older cannot read a hex color** in an attribute or an `x:Prop`, so update all your godot-xaml tools together.
- **An editor save drops a stored default.** The conversion keeps a property a `.tscn` stores at its class's default, but Godot's own saver omits a default, so saving the scene in the editor writes it without.
- **Hand formatting is not kept.** Every save writes the canonical layout; comments are kept.
- **Script properties are untyped.** The format cannot know an `[Export]` or `@export` property's type without the script, so its value is Godot's value text, strings quoted (`title='"Main menu"'`).
- **`Signal` and `Callable` values** can only be empty (`Signal()`, `Callable()`), as in any saved Godot file.

## Projects

- **Files Godot loads before any addon stay `.tscn` and `.tres`:** the files named by the project settings for the custom theme and font, the default bus layout, the custom mouse cursor, the default environment and the translations, and what they reference. No loader for `.xscn` exists that early.
- **A project never opened in the editor loses a global class resource's `script_class` on `convert --back`.** The CLI reads the class from `.godot/global_script_class_cache.cfg`, which a fresh clone lacks, so the `.tres` header gets no `script_class=` and the run warns `GXC0106`; Godot writes it back on the next save. Import the project first (open it in the editor, or `godot --headless --path <project> --import`) to keep it.

  A project with `application/config/use_hidden_project_data_directory=false` keeps the cache in `godot/`, and the CLI reads it there.
- **A path a script builds at runtime is not rewritten** by `convert --project`; it warns about them (`GXP0006`).
- **Files outside the project, code that tests a `.tscn` extension, and code that reads scene files as text are not rewritten** by `convert --project`, which edits only the project's scripts and `project.godot` where a string is exactly a converted path. A project's tests and tools beside the game are the usual case ([Converting a project](converting.md#what-it-does-not-rewrite)).
- **`godot-xaml check` does not run the conversion a load runs.** It reports parse problems and theme type warnings; problems found while converting a file for a load (`GXC` codes) show in the editor's Output panel.
- **`check` does not follow which theme reaches a scene.** A `theme_type_variation` passes when any theme of the project has the type, even one the scene never gets.
- **`check` does not see every theme type, or every use of one.** It does not read a binary `.res` theme that only a script loads, or a theme in a folder Godot ignores, and it does not see a type a script adds to a theme, so a variation naming one warns [`GXT0010`](../format/diagnostics.md#gxt0010-unknown-theme-type). A base type that is an extension class no scene has a node of, as one only code creates, warns too.

  A type named only by joining strings, or only in a script built into a scene, is listed as unused ([`GXT0011`](../format/diagnostics.md#gxt0011-unused-theme-type)).
- **The first open after installing** does not list `.xscn` and `.xres` files; the second does ([Working in the editor](editor.md#the-first-open)).
- **The editor loads each changed `.xscn` in full to read its node groups** (for Project Settings > Global Groups), where Godot reads a `.tscn` as text. It does this on the first open of a project without `.godot/scene_groups_cache.cfg` (on a fresh clone that is the second open, since the first lists no `.xscn`), after a file scan for each new or changed scene, and on each save or update of a scene for that one file.

  It runs on the main thread, so the editor waits under "Updating Scene Groups". A `.xscn` costs about fifty times what it costs as `.tscn`, which Godot reads as text: on a desktop, 200 scenes take about two and a half seconds against 50 milliseconds, roughly ten seconds for a thousand scenes. A broken `.xscn` logs its load errors at each of these points. Godot 4.7.2 gives a loader no cheaper way to answer.
- **A headless export exits 0** even when a file failed to convert; check the log for `ERROR: godot-xaml:` ([Exporting a game](export.md)).

## Tooling

- **The language server has no editor extension yet.** It provides diagnostics, formatting, hover, completions, go to definition on [theme names](../format/README.md#theme-names), matching-tag highlight, tag auto-close (in a client that sends on-type formatting) and folding over the Language Server Protocol, as a native executable for win-x64, win-arm64, linux-x64, linux-arm64, osx-x64 and osx-arm64 ([Getting started](getting-started.md#editor-support)).

  The Visual Studio and VS Code extensions that launch it, and a live preview pane in Visual Studio, are planned for later releases.
- **Some completions are narrow.** A path such as an `x:Instance`'s `Scene` or a `Script` offers nothing until `res://` is typed, and it then lists every file in the folder, whatever type the attribute takes. In an `x:Connect`, only `Signal` is completed, with the signals of the node's Godot class: a script's own signals, a scene instance's and `GodotSignal` get none. An `x:ThemeType` whose `Name` and `Base` lead to no Godot class gets no item completions.
- **The macOS zips are notarised but not stapled.** A bare executable cannot hold a stapled ticket, so a Mac's first launch of the server checks the ticket with Apple online.
- **The live preview pane in Visual Studio is not released.** The editor side of the preview exists: a [server in the Godot editor](editor.md#live-preview-server) renders `.xscn` text for a client, and is off by default.
- **The live preview can show an old shader.** A shader or shader include whose scene is open in the editor stays old in the picture until the editor has the focus.
- **With scripts off the live preview refuses some scenes that run in the game.** A `[Tool]` scene of yours that holds an editor-API node, a scene or resource that uses a native extension's class, one with a `CameraTexture`, and one with an `Object(...)` value (Godot saves one for metadata holding a plain object) are refused with [`GXC0121`](../format/diagnostics.md#gxc0121-instance-not-stripped), as is a scene with a built-in scene nested in another as a sub-resource, or one saved while a file its built-in scene instances was missing.

  Allowing scripts previews them ([Live preview server](editor.md#live-preview-server)).
- **With scripts off the live preview refuses text that names a file that could run code.** A shader `#include`, or a BBCode `[img]`, `[font]` or `[dropcap]`, that names a script, a scene, or anything else the preview would not load, is refused with [`GXC0121`](../format/diagnostics.md#gxc0121-instance-not-stripped), wherever the text sits, even in a label with BBCode off.

  Images, names of files that do not exist and clean shader files preview. Also refused are a network or pipe path, an array, dictionary, `NodePath` or resource set as a `text`, `bbcode_text` or `code` value, a sub-resource id holding `/`, `\` or `:`, and a text or path too long to check.

  A `.tres` or `.xres` resource named this way previews when it, and everything it names, holds no script and nothing else the preview would strip. A `.tres` must also be as Godot saved it, with whole `res://` paths: nearly every one Godot 4 saved is, but one edited by hand or saved with relative paths may not be.

  Refused too are a resource with any other extension, one a remap or a translation stands in for, one with an `.import` or `.remap` file beside it, one that references a missing file Godot has no loader for, such as a picture never imported, one that leads back to itself, and one past the preview's limits on size and nesting.

  Each `.gdshader` or `.gdshaderinc` the scene would load is read and its includes are followed. It is refused when they reach a file that could run code, when it includes itself, is not plain UTF-8 or holds a 0 byte, has an `.import` sidecar, or passes the preview's limits on the number, size and nesting cost of shader files and text resources.

  Allowing scripts previews them.
- **With scripts off the live preview keeps Godot from opening some files by a property.** It is refused with [`GXC0121`](../format/diagnostics.md#gxc0121-instance-not-stripped) when a texture's or a video stream's path names a network share or a pipe or is too long to check, and when an SVG drawing kept in the document holds an embedded picture or the word `image` anywhere.

  So is a font kept inside the document that has SVG glyphs or is WOFF or WOFF2, and a Godot 3 font that names its file by `font_path`. So are a few rare `.remap` and `.import` sidecar arrangements. Allowing scripts previews these.

  A FileDialog shows its default folder, and a MultiplayerSpawner's list of spawnable scenes is left out, with nothing refused.
- **With scripts off a hostile file can still hang or crash the editor.** The preview promises only that no project code runs, and it does not render in a separate Godot process. It refuses, with [`GXC0121`](../format/diagnostics.md#gxc0121-instance-not-stripped), the hangs and crashes that are simple to spot in the text.

  Those are a ring in a visual shader's connections, a shader mode that is negative or otherwise not a whole number Godot can take, a shader macro that grows too long and, before Godot 4.8, a drawing whose text holds `src`. An honest file with such a drawing or a macro past the limits is refused as well. Allowing scripts previews these.
- **With scripts off the live preview refuses files on a network share.** A scene, a resource or a `.remap` or `.import` file in your project that names a file on a network share or a pipe is refused with [`GXC0121`](../format/diagnostics.md#gxc0121-instance-not-stripped), a script included, without contacting the share. On Linux and macOS, an absolute path outside the addon's temp folder counts as one.

  Also refused is a `.image` file holding an SVG drawing with the word `image` anywhere or too large to check, or an image in a format other than png, jpg, jpeg, webp, tga, bmp, hdr, exr and svg. Allowing scripts previews these.

  A scene, shader or mesh on a share still loads outside the preview from `.xscn`, but its instances' properties may come in a different order.
- **With scripts off the live preview refuses some visual shaders that run in the game,** with [`GXC0121`](../format/diagnostics.md#gxc0121-instance-not-stripped). Refused are a double quote in an expression, a title or a description, a comment's included, and so an `#include` inside an Expression node.

  In a Global Expression node a double quote stands only on an `#include "path"` line, and the node is refused if it has a port. In a visual shader group that path must be a whole one, such as `res://...`.

  A shader whose Expression, Global Expression, group or other resizable node is a resource file of its own is refused too. So are a port or parameter name that is not a plain identifier, an enum name with a double quote, backslash, `#`, `*` or line break, and text inside an array or dictionary, such as in metadata.

  The shader's saved preview values do not get it refused. Allowing scripts previews these.
- **With scripts off the live preview can leave out an override.** An override whose target was renamed or moved in its own scene is missing from the preview, in a built-in scene too, though Godot itself can find it by its node id.
- **With scripts off some links between nodes do not work in the live preview.** A link (a `NodePath`) that climbs two or more levels, out of an instanced scene, or up from an inline resource or an animation track does not work in the picture, and nor does an absolute one.

  A mesh whose skeleton is two levels up is drawn unposed. A position that such a link had already set is saved in the file, so it shows.
- **With scripts off an old Godot 3 menu shows no items in the live preview.** A `PopupMenu` whose items are still saved in Godot 3's `items` property is drawn without them.
- **With scripts off the live preview is silent, with no tray icon or native dialogs.** Audio and video players do not start, a StatusIndicator puts no icon in the tray, and file dialogs and menus are never the system's native or global ones.

  The exception is a scene tile that shows an instanced StatusIndicator by overriding it, which can still put its icon in the tray. In a sandboxed editor (Flatpak, the macOS sandbox), a scene that shows an instanced FileDialog by overriding it can still open the system's dialog, and other file dialogs are left out of the picture.
- **With scripts off the live preview draws the BBCode wave, rainbow and shake effects standing still.**
- `godot-xaml check` and `format` are the tools outside the editor.
