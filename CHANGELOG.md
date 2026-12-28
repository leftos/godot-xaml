# Changelog

## Unreleased

### Added

- A preview of a 3D scene without a camera shows the scene through a camera of its own, where it was flat grey.
- A theme's colors and sizes can name another item of the theme, as `Colors.font_color="{Palette.blood}"`, take its value and keep the name through a save in Godot.
- `godot-xaml snap-colors` moves colors saved with rounded decimals onto their hex value, once; `--check` only lists them.
- `check` warns about a `ThemeTypeVariation` no theme of the project has and theme types nothing uses; `--warnings-as-errors` makes warnings fail.
- The language server completes and describes a Theme's types (`x:ThemeType`), their items, values and named colors and sizes.
- Go to definition on a theme's named color or size, such as `{Palette.blood}`, opens the place where the theme sets it.
- Project Settings lists `godot_xaml/preview_server/allow_scripts`, off by default, under Advanced Settings.

### Changed

- Themes are written grouped by type in `x:ThemeType` elements, a resource used once in place; godot-xaml 0.7.0 and older cannot read them.
- Colors are written as hex, `#rrggbb` or `#rrggbbaa`, where hex holds them exactly; godot-xaml 0.7.0 and older cannot read it.
- A `resource_name` that holds a dot no longer becomes an `x:Key`; the entry is keyed by its type and a number.
- The preview server compresses a preview's picture off the editor's main thread, so a large preview holds the editor for less time.
- A preview reply holds at most 16 MiB; a larger picture is left out, with the reason in the reply's new `imageOmitted` field.
- With scripts off, a preview refuses a visual shader wired in a ring, a shader macro that grows without end and similar files that would hang or crash the editor.
- With scripts off, a preview also watches what Godot loads while it is built, and refuses a file that could run code and that its text check missed.
- An `x:` name godot-xaml does not know now says that a newer godot-xaml may have written the file.

### Fixed

- A save keeps the comments of an `x:Resources` entry that moves to the one place that uses it.
- On Godot 4.8, a scripts-off preview no longer lets a SpinBox's plural format evaluate a translation's plural rule, which could run a script.
- A preview shows an edit made outside the editor to a shader, shader include or resource it uses, where it kept the old one until C# collected garbage.
- A preview of a tile map whose scene tile builds nothing shows an error naming the tile, where it ended the editor.
- A file that holds a built-in scene with a wrong index opens, where it ended the editor.
- An owner on a scene's first node no longer ends the editor.
- On macOS and Linux, `convert --project` no longer refuses a project whose scene is a link to a read-only file.

## 0.7.0 - 2026-12-23

### Added

- A capitalised attribute that names no property of its element's class warns with `GX0124`, unless the element has a script that may declare it.
- The language server completes `{Key}` values in theme-override attributes and shows their docs on hover.
- The language server closes tags as you type, where the editor sends on-type formatting, highlights a tag's partner and folds elements.
- The language server offers `x:Godot` on a document's root tag.
- The language server completes `res://` paths in values, scene tags from a prefix's folder, and signal names in `x:Connect`.

### Changed

- A file in the scene format of Godot 4.8's betas, which 4.8 stable cannot load, gets one error saying how to fix it.
- `GodotXaml.Core` no longer has the members that held that format, and `TscnDocument` holds `Nodes`, `Connections` and `Editables` itself, without `TscnScene`.

### Fixed

- The editor no longer dies at random while a scene loads.
- Turning the addon off and on again can no longer crash the editor.
- With scripts off, the live preview refuses a scene whose built-in scenes or odd text could hide a scene or script it would load.
- With scripts off, the live preview keeps no signal connections and plays no animations, which could run project code or change the project.
- With scripts off, the live preview refuses editor classes, native-extension classes, `CameraTexture` and `Object(...)` values, which could crash the editor or act on it.
- With scripts off, the live preview refuses a malformed built-in scene that would crash the editor.
- With scripts off, a visual shader's saved preview values can no longer load a project script in the live preview.
- With scripts off, a previewed scene can no longer move nodes of the scene you have open or show the editor in its picture.
- With scripts off, the live preview refuses a scene whose shaders or BBCode text name a file that could run project code.
- With scripts off, the live preview no longer contacts a network share that a scene, or a file it uses, names.
- The live preview draws a 3D scene in its own world, not the editor's, with the default sun and sky where it has none.
- The live preview draws a scene's windows and dialogs in the picture instead of opening them on the desktop.
- With scripts off, a previewed document can no longer make the editor's next scene save overwrite or create project files.
- With scripts off, the live preview plays no sound and opens no native menu, dialog or tray icon.
- With scripts off, nothing in a previewed scene runs by itself, such as a timer or a physics body.
- With scripts off, the live preview shows a label's translation key, never its translated text, which could load a project script.
- On Godot 4.8, the live preview shows a scene that uses a streamed `.stex` texture.
- Reading a `.tscn` follows Godot 4.8's loader: a node with no `name` is an error naming its line.
- `godot-xaml upgrade` no longer warns `GXT0008` for a property the newer Godot lists dynamically, such as `AnimationNodeBlendSpace2D.triangles`.
- `godot-xaml upgrade` leaves files already at the `--to` version as they are, so a partly upgraded project can be finished.
- The CLI and language server find the project's Godot version when a setting before it spans several lines.
- `convert --project` and `upgrade` leave a project's visible `godot/` data folder alone.
- Converting back to `.tscn`, an animation library file is typed `AnimationLibrary` and an `.escn` file `PackedScene`.
- Saving or formatting declares only the scene namespaces the file's tags use.
- Converting back to `.tscn` or `.tres` writes the properties Godot 4.8 added, such as a theme's sounds, in Godot's order.
- Converting back to `.tscn` writes an animation tree's parameters in Godot's order.
- The language server no longer offers a flags value's zero member beside others, or half-replaces a value that spans lines.

## 0.6.1 - 2026-12-22

### Fixed

- On Godot 4.8 stable, a scene holding a built-in scene loads again; before, it saved with no error and then failed to load.
- `convert --back` for Godot 4.8 writes a `.tscn` holding a built-in scene in the form 4.8 stable loads.
- Godot 4.8 projects get 4.8 stable's classes, property typing and hover docs, so `Line3D`, which only the betas had, warns `GX0107`.

## 0.6.0 - 2026-11-22

### Added

- Godot 4.8 scenes with their own properties or embedded scenes convert to `.xscn` and back unchanged, as `x:Scene` and a scene inside its `PackedScene`.
- A Godot older than 4.8 refuses to load or preview a `.xscn` or `.xres` holding 4.8 scene content, with `GXC0123` naming the running version.
- Godot 4.8 projects get 4.8's classes, property typing and hover docs, taken from Godot 4.8 beta 2.

### Changed

- The addon needs a project that targets .NET 10 or later, and a build on an older target stops with one error that says so.
- Saving a `.xscn` keeps a file's missing `x:Uids` table and node ids, so a tool's one-attribute edit diffs as that attribute.
- The CLI reads a file with no `x:Godot` marker with its project's Godot version, warning `GXT0009` when it lacks that version's metadata.
- The editor reads a file with no `x:Godot` marker with the running Godot's version, and every editor save stamps the running version.

### Fixed

- With scripts off, the live preview refuses a scene that instances another scene given inline rather than by file, which could load project scripts.
- Converting back to `.tscn`, a reference to a `.glb`, `.gltf`, `.fbx`, `.blend`, `.dae` or `.obj` file gets its scene or mesh type, without warning GXC0101.
- Converting a `.xres` back keeps its global class's `script_class` in a project whose data folder is the visible `godot/`.

## 0.5.0 - 2026-11-04

### Added

- Every `.xscn` and `.xres` the tools write names its Godot metadata version in a root `x:Godot` attribute; godot-xaml 0.4.0 cannot read a marked file.
- The CLI, language server and editor read each file with the metadata its `x:Godot` names, and never restamp one naming a version they lack.
- `godot-xaml upgrade` moves a project's `.xscn` and `.xres` files to a newer Godot version's metadata, all or nothing, with a `--check` mode.

### Changed

- Converting a `.tscn` keeps every property it stores, even at its default, and `format` keeps a default a hand-written `.xscn` spells.
- `convert --project` and `upgrade` back up the originals in a folder beside the project, so the project's own scans never find the copies.

### Fixed

- Saving a `.xscn` the writer cannot write fails with `Error.InvalidData` and an error naming the file, whatever the writer refused.
- A hover on a `{Key}` reference finds an `x:Resources` entry whose key holds an escaped character such as `&amp;`.
- Flags completion treats each space-separated word as its own part, so completing after a word no longer replaces it.
- The addon's lock fields no longer fail a host project's info-level `dotnet format` check (IDE0330).
- Completion and hover follow the reader's namespace rules, and a typed space offers completions only between attributes or in a flags value.
- `convert --project` no longer warns about the addon's own files, and its summary counts every warning a roll-up line stands for.
- Converting back to `.tres`, a font's baked textures, glyphs and kerning pairs keep Godot's order, each glyph's keys in the order Godot writes them.
- Converting a `.xres` back to `.tres` keeps its global class's `script_class` once the project has been opened in the editor.
- The macOS language-server zips hold the executable at their root, as the other platforms' zips do.

## 0.4.0 - 2026-11-04

### Added

- A language server, a native executable for Windows, Linux and macOS on each release, gives `.xscn` and `.xres` diagnostics, formatting, hover and completions.
- With the project setting `godot_xaml/preview_server/enabled` on, the Godot editor runs a local preview server that renders unsaved `.xscn` text, scripts off.

### Fixed

- Converting back, shader parameters, global shader overrides and blend shapes keep Godot's order, even from a same-run mesh `.xres`; an unreadable source warns `GXC0122`.
- Converting back, TileMap layers, MeshLibrary items and surface material overrides keep Godot's order past the tenth, with each layer's and item's keys in Godot's order.
- Converting back to `.tres`, audio bus layouts, EQ bands, stream randomizers, label outlines, skins, skeleton profiles and font caches keep Godot's order past the tenth entry.
- Converting back to `.tres`, a TileSetAtlasSource keeps each tile's keys together in Godot's order, tiles by coordinates and alternatives by id.
- Converting back to `.tres`, a VisualShader's `flags/` keep the order Godot saves for its shader mode, not always Spatial's.
- Converting back to `.tscn`, a Control inside a Container gets the `layout_mode` Godot saves for it, and a TabContainer's tabs and a GraphNode's slots keep Godot's order past the tenth.
- Converting back to `.tscn`, the items of a TabBar, PopupMenu, ItemList, OptionButton, MenuButton or FileDialog keep Godot's order past the tenth, each item's keys in the order Godot writes them.
- A `.xscn` or `.xres` nested more than 512 elements deep reports `GX0120` instead of crashing whatever reads it.
- A raw `.xres` inside a pack a game mounts reports its class and script class, as one on disk does.
- The addon's temp folder no longer keeps the half-written files a save interrupted by a crash leaves behind.
- Converting back to `.tscn`, a Skeleton3D bone's Godot 3 keys come after its other keys, `pose` before `bound_children`, as Godot reads them.

## 0.3.0 - 2026-11-03

### Added

- `XresFormatLoader.RefreshGlobalClasses()`, called after mounting a pack, lets `.xres` files whose script is one of the pack's global classes report and load as that class.

### Changed

- On Linux and macOS, the addon's temporary converted files live in your own private cache folder instead of the temp folder every account shares.

### Fixed

- Loading and saving `.xscn` and `.xres` files no longer leaves engine values for .NET's garbage collector, which could crash Godot as it quits.

## 0.2.1 - 2026-11-03

### Changed

- The addon's `AGENTS.md` and the agent skill install the CLI as a local tool at the addon's version, run as `dotnet godot-xaml`.

### Fixed

- A file that loads with parse warnings shows them in Godot's Output as warnings, and a failed load reports its warnings as warnings, not errors.
- A failed load removes converted temp files that earlier failed loads kept more than a day ago.
- An `.xres` whose script declares a global class appears in Quick Load and typed drops for that class, and loads by its class name.

## 0.2.0 - 2026-11-03

### Added

- `LineMap` turns a 0-based line and column back into an offset, exactly or clamped as the language server protocol reads positions.
- `GodotXaml.Core.Projects` finds a file's Godot project, maps `res://` paths to disk and back, and reads the project's Godot version; `GodotMetadata.LoadBundledForProject` picks matching metadata.
- `GodotMetadata` lists a class's ancestors and every property and signal it has, inherited ones included.
- `XscnParser.ContextAt` says what an offset of an `.xscn` or `.xres` is on, broken text included, and `XscnFormatVocabulary` lists the format's `x:` elements and attributes.

### Fixed

- A TileSet whose tiles have terrains keeps them: converting back no longer writes a tile's terrain before its terrain set, which made Godot drop it.
- Converting back writes TileSet layers, tile proxies and scene tiles in Godot's order.
- A property Godot registers with a type its getter does not return (SpringBoneCollision3D `BoneName`) is written as a plain attribute on every class, not `x:Prop`.
- A scene whose built-in sub-resource another scene borrowed, by Make Local or a drag, keeps that entry's `x:Resources` comment when saved after the other scene.
- A scene saved through a `res://` path containing `..` keeps its keyed sub-resources' `x:Resources` comments.
- Converting back writes PhysicalBone3D joint constraints and SoftBody3D attachments in Godot's order.
- Converting back writes slash-named properties such as Environment's `glow_levels/1` and joint `params/` at their place in Godot's order.

## 0.1.1 - 2026-11-03

### Fixed

- A scene whose AnimationPlayer has a default animation library converts to an `.xscn` that reads back.
- An `.xscn` edited outside the editor loads its new content at once, instead of the cached old scene until .NET collected garbage.
- Converting back to `.tscn` numbers a node's file references and orders placeholder properties as Godot does, and names `.json`, `.po`, `.mo`, `.gdextension` and `.ogv` types.
- Converting back writes animation tracks, bones, blend points, transitions, shader nodes, replication properties, tile patterns, IK and spring-bone chains and skeleton modifications in Godot's order.
- Converting back places names a class adds itself (`libraries/`, `shader_parameter/`, `current`) in that class's place, so an AnimationPlayer's libraries load before its current animation.
- `godot-xaml check` and every host report a second format prefix, an empty property element, an empty `x:Key` and a placeholder at the scene's root.
- A signal-named attribute on an instance that fails as a property now suggests `<x:Connect>`.
- A property Godot registers with a type its getter does not return (`Oversampling` on `AudioEffectPitchShift`) is written as an attribute of its default's kind instead of `x:Prop`.
- A `.tscn` property name holding a control character is reported as error GXC0119 instead of crashing the conversion.
- A scene holding another scene's built-in sub-resource, through Make Local or a drag in the inspector, keeps its own `x:Resources` keys and comments on save.
- Converting back warns (GXC0120) when `x:Uids` gives one path two different uids, as `convert` can make by rewriting one file's path onto another's.
- The core's `.tscn` reader rejects and reads a bare resource header, cross-typed name and path fields, and a first-node placeholder as Godot does.
- `convert` mints the same new ids for a project in any checkout, seeding them from each file's `res://` path.
- `convert --project` keeps as text the files that scripts of startup resources name, so they load before the addon.
- `convert`'s reference scan reads entity-encoded attribute values and whole attribute names, and an `x:Uid` entry split over lines.
- `godot-xaml` reads `@name` as a path, takes every argument after `--` as a path, and refuses NUL-holding input such as BOM-less UTF-16.
- C# names follow Godot's own case tables and count characters as Godot does, for names beyond ASCII.

### Changed

- The guides cover launching a `.xscn` with `--scene`, re-importing after the addon arrives, and the CRLF tool manifest a local install writes.

## 0.1.0 - 2026-11-02

### Added

- `.xscn` scenes and `.xres` resources: Godot scenes as nested XAML, named after Godot's C# API, with enum values by name.
- A Godot editor addon that opens, edits and saves `.xscn` and `.xres` files, keeping comments, resource keys and uids across saves.
- Exported games load `.xscn` and `.xres` as Godot binary: no addon code runs on a load, and no XML ships.
- The `godot-xaml` command-line tool checks, formats and converts files, printing problems in the form editors and CI read.
- `godot-xaml convert` turns `.tscn` and `.tres` into `.xscn` and `.xres` and back, rewriting references between the files it converts.
- `convert --project` converts a whole project all or nothing, backs up the originals, edits scripts' paths, and leaves files Godot loads before addons as text.
- The `GodotXaml.Core` NuGet package reads, writes and converts the formats from C#, with documentation for IntelliSense.
- Documentation: user guides, a format reference covering every value type and diagnostic code, and an agent guide shipped with a Claude Code skill.
