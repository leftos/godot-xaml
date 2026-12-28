# Decisions

The owner's decisions about godot-xaml and the engine facts behind them. Read this before reversing one; a reversal edits the entry in place.

## The format is the only committed file

A scene is committed as `.xscn` and a resource as `.xres`; no `.tscn` or `.tres` sits beside it in the repo. The Godot addon registers a `ResourceFormatLoader` and a `ResourceFormatSaver` for both, so the Godot editor opens, edits and saves them directly, and visual editing in Godot keeps working.

Why it is possible, from the Godot 4.7.2 source (`F:\Godot\src-4.7.2`):

- A script can register both: `ResourceLoader.add_resource_format_loader` and `ResourceSaver.add_resource_format_saver` are bound in `core/core_bind.cpp`, and the virtuals cover uids (`_get_resource_uid`, `_set_uid`), dependencies (`_get_dependencies`) and the FileSystem dock's move and rename (`_rename_dependencies`) in `core/io/resource_loader.h` and `core/io/resource_saver.h`.
- The editor's scene Open and Save dialogs list the extensions every registered loader and saver reports for `PackedScene` (`ResourceLoader::get_recognized_extensions_for_type` and `ResourceSaver::get_recognized_extensions` in `editor/editor_node.cpp`).
- "Run current scene" passes the scene as `--scene <path>` (`EditorRun::run` in `editor/run/editor_run.cpp`), which takes any extension. Only a bare positional path on the command line must end in `.scn`, `.tscn`, `.escn`, `.res` or `.tres` (`main/main.cpp`).
- Export converts only `.tscn` and `.tres` to binary (`EditorExportPlatform::export_project_files` in `editor/export/editor_export_platform.cpp`, its `force_binary` test), so the addon converts `.xscn` and `.xres` itself at export ("Exported games load binary through a remap").
- Other places in the editor match `.tscn` by name, none of them on the open, edit, save or run path (for example the large-file warning in `EditorNode::_save_scene` in `editor/editor_node.cpp` and the FileSystem dock's open action in `editor/docks/filesystem_dock.cpp`).

## The addon registers from C#, as global classes

The loader and saver are C# classes marked `[GlobalClass]` and `[Tool]`, with bases `ResourceFormatLoader` and `ResourceFormatSaver`. No `EditorPlugin` adds them and no GDScript shim is needed.

An `EditorPlugin` that adds them by hand does not last: on every script-class update the editor removes every script-backed loader and saver and re-adds only global classes (`EditorFileSystem::_update_script_classes` in `editor/file_system/editor_file_system.cpp`, `ResourceLoader::add_custom_loaders` and `remove_custom_loaders` in `core/io/resource_loader.cpp`, `ResourceSaver::add_custom_savers` and `remove_custom_savers` in `core/io/resource_saver.cpp`).

And an assembly reload recreates script instances only for tool scripts (`CSharpLanguage::reload_assemblies` in `modules/mono/csharp_script.cpp`).

Measured on Godot 4.7.2 .NET with the GXAML-3 spike; `godot/editor-checks.ps1` runs the same checks on the real addon:
- **Headless.** `--import` and a game run both find the C# global classes. A `.xscn` loads, instances inside a `.tscn`, saves and reloads, and runs with `--scene` the way F6 does.
- **In the editor.** These all passed:
  - The Open and Save dialogs' extension lists hold `xscn`.
  - A `.xscn` opens as a scene tab, is edited and saved back as `.xscn`, and runs as the current scene.
  - It is instanced into a `.tscn`, which records its path and uid.
  - A move resolves through the uid sidecar.
  - It still saves as `.xscn` after a C# rebuild with the scene open, and reopens after an editor restart.
- **Rebuild.** Running a scene builds C# first (`EditorRunBar::_run_scene` in `editor/run/editor_run_bar.cpp` calls `EditorNode::call_build`, into GodotTools' `_Build`). The editor then reloads the assembly when its file is newer (`GodotTools/HotReloadAssemblyWatcher.cs`, `CSharpLanguage::is_assembly_reloading_needed` in `modules/mono/csharp_script.cpp`).

  The spike saw the build rewrite the assembly and the scene save correctly afterwards, but no script can observe the reload itself, so the addon's tests prove it with a counter that the reloaded assembly resets.
- **First import.** A brand-new project's first import writes no `.uid` sidecar for a `.xscn`: the first file scan runs before the C# global classes register, so no loader claims the file yet, and the file does not show in the FileSystem dock at all, even with a sidecar. The second open shows it and writes the sidecar. The addon must give every `.xscn` a uid before a scene references it.
- **By hand.** The owner checked the rest in the editor, and both passed:
  - Renaming a `.xscn` in the FileSystem dock renames its `.uid` sidecar too, rewrites the `.tscn` that instances it (path and uid), and the instance still loads.
  - The Open Scene dialog lists `*.xscn` and shows the file.

## A project installs the addon by copying it, with one package reference

A project copies `addons/godot_xaml/` and adds one `PackageReference` to `GodotXaml.Core`. An update raises the package version and recopies the folder. The folder is copied because Godot registers a global class only from the game project's own sources: a `.cs` file inside a NuGet package gets a `res://` path outside the project.

A later `godot-xaml install` CLI verb can automate both steps. The folder's `.editorconfig` turns off IDE0130 and CS8632, so a host project that treats warnings as errors builds it; the steps are in the README.

## XAML syntax with C# names

The format is XML in the XAML style: an element per node, its type as the tag, its properties as attributes. Names are those of Godot's C# API: PascalCase properties (`CustomMinimumSize`, `SizeFlagsHorizontal`) and C# enum member names as values (`MouseFilter="Ignore"`, `StretchMode="KeepAspectCentered"`, `SizeFlagsHorizontal="ExpandFill"`), never the backing integers a `.tscn` stores.

- `Name="%Press"` marks a unique name (`unique_name_in_owner`), the way `GetNode("%Press")` reads it.
- The writer never omits a property the document holds, so a conversion is lossless and `godot-xaml format` (and the language server's formatting) keeps a default that a hand-written `.xscn` spells. The one exception is a value the parent decides: `layout_mode` under a `Container` is always Container, so it is omitted and the back conversion restores it. Outside a Container `layout_mode` is always written: its default comes from an unparented instance, and Godot's loader honours a value that is written (`Control::_get_layout_mode` in `scene/gui/control.cpp`).
- Enum names come from Godot itself, dumped to a metadata file by a headless Godot run, so tools outside Godot (the language server, Visual Studio) can name them too. A property's hint string is not enough: it holds display names (`mouse_filter`'s hint is `Stop,Pass (Propagate Up),Ignore`) and leaves out combined constants such as `ExpandFill`, so the dump takes the enum's members from `ClassDB.class_get_enum_constants`, linked to the property by its enum type.

## Attribute values are typed by the metadata

A property whose type the metadata knows is written in compact XAML text: vectors as their components (`CustomMinimumSize="640, 0"`), `Color` as hex where hex is exact and four floats elsewhere (`Modulate="#ff8000"`, `Modulate="1, 1, 1, 0.5"`), strings and `StringName`s unquoted (`ThemeTypeVariation="TitleLabel"`), `NodePath`s as the bare path, and files as `res://` paths.

A color is written `#rrggbb`, or `#rrggbbaa` when it is not opaque, in lower case, only when all four channels read back to the very same floats; every other color stays four floats. The owner's ruling: hex covers every color in scenes and resources, attributes and value text alike, with the opacity as the last two digits and no form that puts the opacity beside the hex.

Hex is written only where it is exact because a save must not change a value: Godot holds a channel as a float32, and hex holds only the steps from 0 to 255. Rejected: a save that rounds a near color to the nearest step, which would change a color nobody edited.

A near color moves onto hex only when asked, by `godot-xaml snap-colors`: Godot's text and files saved before hex hold colors at six decimals, which hex does not hold exactly. A color is near when its red, green and blue are each within 0.000001 of a step of 255 (`n/255`), as a step written with six decimals is, and its opacity is from 0 to 1; any other color is left whole and named.

A color given by a theme name moves as the item it names does, and is not listed: the named item's entry stands for it.

The opacity rounds further, to the nearest step from any distance: an opacity is typically a fraction such as `0.92` that no step holds, and the change is at most half a step.

`.tscn` and `.tres` text never holds hex, and `PackedColorArray` stays flat floats. A value of a `Color` or untyped property that starts with `#` is read by godot-xaml itself (`XscnValueText`), as 3, 4, 6 or 8 hex digits in either case, and anything else there is an error.

Godot's tokenizer is not enough for it: it gives the end of the text for a hex color no character follows (`VariantParser::get_token` in `core/variant/variant_parser.cpp`) and black for one of a wrong length (`Color::html` in `core/math/color.cpp`). godot-xaml 0.7.0 and older cannot read hex in an attribute or an `x:Prop`.

Every other value is written as Godot's own value text, exactly as a `.tscn` holds it: transforms, bases, quaternions, arrays, dictionaries, packed arrays, and every property of a script (`[Export]`), whose type the core cannot know (`Target='NodePath("../..")'`).

The property's type decides how its text is read, never the text's first character. A property the metadata types as `String` or `StringName` is always literal text, so `Text="[b]Bold[/b]"` and `Text="{0} items"` need no escape. A property with no known type (a script property, or one Godot declares as any Variant) is always Godot value text, its strings quoted (`Title='"[Esc] to close"'`).

On an element whose class the core cannot know without opening another file (an instanced scene, `<x:Override>`), a property is typed by its C# name across every Godot class: when every class that has the name agrees on its type and enum, the value is compact text (`AnchorsPreset="FullRect"`, `CustomMinimumSize="640, 0"`); when they disagree (`Position`, `Size`, `Mode`), it is Godot value text (`Position="Vector2(10, 20)"`).

This typing depends on the metadata of one Godot minor version, so a new version can change how a file is read: a name that becomes ambiguous, or a property whose type or enum changes. The root's `x:Godot` marker names the metadata a file was written with; an unmarked file is valid. A marked file is rejected by godot-xaml 0.4.0, so a project updates all its godot-xaml tools together.

An unmarked file takes the version of the Godot that loads it: the addon reads and writes it with the running engine's major.minor, the CLI and the language server with the `config/features` version of the file's `project.godot`, and a file outside any project with the newest bundled version. A version godot-xaml does not carry falls back to the newest it carries, with one warning. A `--metadata` file still wins in the CLI.

The editor follows the engine on save, as Godot resaves a `.tscn` in its own version: a save writes with the running engine's metadata and stamps its marker, so a project moved to a newer Godot upgrades file by file as files are saved.

The save follows the running engine in both directions, so a file saved in an older editor is restamped with the older version, as Godot resaves a `.tscn` in its own version. A marker godot-xaml does not carry (written by a newer godot-xaml) still refuses a write. `godot-xaml upgrade` moves a whole project at once.

Each Godot release that changes typing is met by that upgrader, which reads a project's files with the metadata their marker names (`--from` for an unmarked file; a marker that names neither `--from`'s version nor `--to`'s is an error) and writes them with `--to`'s. A property the new version lacks is kept as a script property, an attribute under its Godot name with its value text, and warned about.

The owner's ruling: a file already at `--to`'s version is accepted whatever `--from` says, and left alone. It is left byte for byte, and without `--from` too; that part was decided for the owner, because laying a file out is `format`'s job.

The exception is a property the new version's class, or an ancestor, lists dynamically (`AnimationNodeBlendSpace2D.triangles` under 4.8): it is written the same way with no `GXT0008`, since that Godot still sets and saves it, so nothing is lost.

`TypingDiff.Between` lists every property whose typing differs between two metadata versions, and a test runs it on each pair of consecutive bundled versions, so whether a release needs an upgrade step is always known.

Booleans are written `True` and `False` (either case is read), and a float has no trailing `.0` (`AnchorRight="1"`), as vector components already have none.

## The 4.8 betas' scene format is refused

godot-xaml does not read, convert or write the scene format the Godot 4.8 betas wrote. Godot 4.8 stable reverted it, so no released Godot loads such a scene (4.8-stable `scene/resources/resource_format_text.cpp`: `ResourceLoaderText` refuses a `resource` tag in a scene file and a format above 4).

- A `.tscn` holds it as a `[resource]` section with the scene's own properties, or as a built-in `PackedScene` sub-resource followed by its own `[node]`, `[connection]` and `[editable]` sections instead of a `_bundled` dictionary; a header may say `format=5`, and a beta's file may also say `format=3`. A `.tscn` or `.tres` holding it is refused with a message that starts `Godot 4.8 stable cannot load this:`.
- An `.xscn` or `.xres` holds it as an `x:Scene` element or as nodes inside a `PackedScene` element. Each such document gets one `GX0122`, under 4.7 and 4.8 metadata alike.
- A bare `PackedScene` sub-resource (no `_bundled`) followed by a scene's first `[node]` is not by itself the betas' format: Godot 4.7.2 leaves `_bundled` out of an unpacked `PackedScene`, and the main scene's nodes follow it. A later `[sub_resource]` or `[resource]` section shows that those nodes were the built-in scene's.
- A built-in scene in Godot 4.8 stable is a `PackedScene` with a `_bundled` value, as in 4.7. It converts, as value text (`_Bundled='…'`), which `upgrade` does not decode.
- The scripts-off preview refuses with `GXC0121` an `instance=` value other than an `ExtResource` (a `SubResource` scene, or a scene given inline), which it cannot strip and which could load a scripted file as written.

Rejected: keeping support for the betas' format, under 4.8 metadata. No released Godot loads what it writes, and it asks every walker of a document to handle a second home for nodes.

## The repo works on Godot 4.8 and keeps 4.7.2 tested

The default engine is Godot 4.8: the addon project, the central GodotSharp packages, the gate's engine (`.gate/toolchain.toml`) and a harness run on the builder's engine are on 4.8.0. Godot 4.7.2 is the extra test run, and CI builds the addon on both SDKs, because projects on Godot 4.7 stay supported.

Under Godot 4.7.2, a headless run of a project whose addon was built on the 4.8 SDK prints nothing after the engine line and hangs, so the SDK must match the engine. The harness builds the addon on its engine's own `Godot.NET.Sdk` (`Invoke-EngineBuild` in `godot/Harness.psm1`).

## Format elements and attributes take the `x:` prefix

The default XML namespace is Godot's classes. Everything the format adds rather than Godot's property list takes the reserved `x:` prefix: the tables (`<x:Uids>`, `<x:Resources>`), the elements `<x:Instance>`, `<x:Override>`, `<x:Connect>`, `<x:Prop>` and `<x:ThemeType>`, and the attributes `x:Editable`, `x:Groups`, `x:Index`, `x:InstancePlaceholder`, `x:NodePaths`, `x:Owner`, `x:OwnerUidPath`, `x:ParentIdPath`, `x:UniqueId` and `x:Key`, and on the root alone `x:Godot`.

A script property named `Index` or `Groups` therefore never clashes with them. `Name` and `Script` stay unprefixed, since they are Godot's own `name` and `script`.

## Overrides inside an instance are named by path

A node inside an instanced scene that the scene changes is written as `<x:Override Path="Centre/Panel">`, a child of the instance element, holding only the changed properties; nodes the scene adds under it nest inside it. The path is relative to the instance, so the core parses the file without opening the instanced scene to learn the type of each node on the way.

The way back still reads the instanced scene, through the host's scene lookup, but only to put an instanced node's properties in Godot's order. `x:Editable="True"` on the instance element is the `.tscn`'s `[editable path=…]`.

## Slash-named properties are dotted attributes

A Godot property whose name holds a `/` (`theme_override_constants/separation`, `metadata/_tab_index`, `shader_parameter/albedo`) is written as a dotted attribute: the part before the slash in PascalCase, the key after it verbatim, since keys are free strings that would not survive a case change (`ThemeOverrideConstants.separation="12"`, `Metadata._tab_index="0"`).

A value that needs an element, such as an inline resource, uses the same name as a property element (`<VBoxContainer.ThemeOverrideStyles.panel>`). A key that is not a legal XML name falls back to `<x:Prop Name="…" Value="…" />` with the Godot name verbatim; so does an empty key (`libraries/`, an AnimationPlayer's default library), since `<AnimationPlayer.Libraries.>` names no property.

The value follows the typed-values rule. Each theme-override family has one fixed type (`Control::_get` in `scene/gui/control.cpp`: colors are `Color`, constants and font sizes `int`, fonts `Font`, icons `Texture2D`, styles `StyleBox`, and from 4.8 sounds `AudioStream`), so the metadata file records each family's type and the core writes them in compact text (`ThemeOverrideColors.font_color="#ffcc00"`).

`metadata/…` and `shader_parameter/…` values have no fixed type, so they are written as Godot value text.

A Theme's own slash-named items are not written this way: they are grouped by type ("Theme types are a view over the Theme's flat properties").

## Signals are attributes on the emitter

A connection is written on the node that emits the signal, like XAML's `Click="Handler"`. The common case, received by the scene root with default flags, is an attribute named by the signal's C# name whose value is the method (`<Button Name="Update" Pressed="on_update_button_pressed" />`).

Any other receiver, non-default flags, binds or unbinds use an element on the emitter, `<x:Connect Signal="Pressed" To="Panel" Method="Hide" Flags="Deferred, OneShot" Binds='[1, "a"]' />`, as does a signal whose name clashes with a property. The method name is the script's own and is never renamed.

`Signal` holds the C# name everywhere, mapped by the emitter's class, or on an instance, an override or an unknown class by the one Godot name every engine class with that C# name agrees on.

A C# script's signal keeps its PascalCase name in Godot (`Finished`), which that mapping would read back as an engine signal (`finished`), so where `Signal` would read back as a different signal the writer uses `GodotSignal="Finished"`, holding Godot's own name verbatim. An `<x:Connect>` with both `Signal` and `GodotSignal` is `GX0118`; one with neither is `GX0108`.

## Shared sub-resources live in an `x:Resources` table

A sub-resource used once is written inline, as a property element. One used by several properties, or referenced from inside Godot value text (an array or dictionary), sits in an `<x:Resources>` table at the top of the root with an `x:Key`, like XAML's resource dictionaries. An attribute refers to it as `{Key}`; Godot value text refers to it as `SubResource("Key")`.

Inlining a shared resource twice would make Godot load two separate objects. A resource used once on a property that no property element can hold (a key that is not an XML name, a theme item set twice) sits in the table too, referenced from `<x:Prop>`.

## Theme types are a view over the Theme's flat properties

A Theme is written grouped, one `<x:ThemeType>` per theme type, with a once-used resource in place. The element is a reader and writer view: an item's value stays in `XscnResource.Properties` under its Godot name, so every walker of the properties (the path rewriter, the reference walk, the save route, `upgrade`, the way back, the key and comment keeping) works unchanged. Beside them the Theme holds a record per element with its name, comments and span, and no value. The flat form still reads.

`XscnThemeItemNames` is the one codec between Godot names and the element's attributes, over a closed table of kinds with a fixed type each. `XscnThemeLayout` is the one judge of what is grouped: the writer lays a Theme out by it and the conversion decides by it which sub-resources go in place and which types keep their comments, so the two never disagree. An item is grouped only when its text is a theme name or reads back equal; any other stays an `x:Prop`, since a conversion is lossless.

A type has one element and an item one home, so a breach is a read error rather than last-wins. A sub-resource goes in place only when used once, by a bare reference, on a sayable item of an object kind whose name is not repeated, and on no cycle. No conversion mints a dotted `x:Key`, since the dot inside `{…}` belongs to item references; a dotted one a file holds is kept, with a warning. godot-xaml 0.7.0 and older cannot read the element.

A named color or size is a reference to one of the theme's own items, such as `{Palette.blood}`, not an entry in a list of its own: Godot stores no names for values, while the theme's items are ordinary ones that C# can read.

The writer writes a property's name without comparing it with its value: whoever builds the model answers for the two agreeing. An `x:Prop` that sets no theme item takes no name, so the value is written there. `XscnThemeNames` is the one rule for what a name is, for the reader, the writer and the save's carry ([Canonical formatting on save](#canonical-formatting-on-save)) alike.

Orchestrator decisions, open to the owner:

- A name counts only where a color or a whole number goes, so an object slot's `{…}` stays an `x:Resources` key.
- It names an item of the nearest enclosing Theme. A table entry of a root Theme that is no Theme itself belongs to the root.
- A color, constant or font size item looks in its own kind; any other color in the colors and any other whole number in the constants.
- An item may name an item that is itself a name. A ring is an error.

Rejected:

- **Types that hold their items**: a second home for values, which every walker of the properties would compile without learning and fail silently on.
- **No record at all**: a comment before a type would have to sit on its first item, which forces that item to `x:Prop` and moves when the item is deleted.

## Canonical attribute order: Name, Script, then alphabetical

The canonical writer puts `Name` first and `Script` second, then every other property in ordinal alphabetical order, then the `x:` attributes. The order needs no metadata, so a new Godot minor version never reorders a file. The root's `x:Godot` marker is placed with the namespace declarations, before `Name`.

The way back (`.xscn` to `.tscn`) restores Godot's property order instead, because a `.tscn` sets properties in file order and some depend on it (`control.cpp` anchors and grow direction, `base_button.cpp` `toggle_mode` before `button_pressed`).

An instance and an `InstancePlaceholder` take their class order from their scene's root; a node of an unknown type, or either of those with no scene lookup, keeps its source order. A node's ext_resources are numbered in this order too.

`PropertyOrder` sorts a section's properties stably: each class base first, with its own list; `theme_override_*` by the metadata's `ThemeOverrides` index, after Control's or Window's own list; then `script`; then the slash-named names the dynamic-family table does not place, so a script's own come after it; then script exports, then `metadata/*`.

A dynamic name, one a class adds in `_get_property_list` and so absent from the metadata, goes in its declaring class's place: after that class's own list and theme overrides, before the next class down the chain and before `script`. The classes and their name patterns come from a hand table, `DynamicPropertyFamilies`, read from the Godot source, since the metadata dump cannot list them. A name a newer Godot adds in `_get_property_list` that an older version binds in ClassDB (`AnimationNodeBlendSpace2D.triangles`, bound in 4.7) is absent from the newer metadata only: under the older version's metadata the class list ranks it first, and the table row places it under the newer one. A name the table does not place keeps the shape rule: a slash name goes after `script`.

An instanced node, an inherited root and an `x:Override` take their class from the instanced scene, read through the host's scene lookup (`ConversionOptions.SceneFiles`), and then sort as any node of that class, so a script export stays after `script`. With no lookup, or a scene the lookup cannot read, the section keeps source order, and a scene it cannot read is warning GXC0118, naming the file and why.

A class is never guessed from a section's names: a guess put a script export named like a class property ahead of `script`, where Godot drops it (`SceneState::instantiate` ignores a failed `set`). A placeholder and an unknown type keep source order.

A Theme's items come back in code-point order of their Godot names, as `Theme::_get_property_list` (`scene/resources/theme.cpp`) lists them, whatever the order in the `.xres`.

Order among script exports cannot be restored from the alphabetical `.xscn`, nor can the order of a family Godot lists in the order its entries were added (VisualShader `varyings/` and AnimationNodeBlendTree `nodes/`, which their `_get_property_list` walk in insertion order): `ResourceBackTests` compares such names as a set, from a reviewed list in the test.

VisualShader `modes/` and `flags/` come back in the shader mode's render-mode order (`ShaderTypes`, `servers/rendering/shader_types.cpp`); `flags/` follows the section's last integer `mode` (each `VisualShader::set_mode` clears the flags), Spatial's when `mode` is absent or not an integer, and keeps source order for Fog, TextureBlit, an out-of-range or negative mode and a flag the mode does not list.

Every row of `DynamicPropertyFamilies` states one of these kinds, and a test walks the metadata to check each claim:

`AnyOrder` (each name sets its value on its own, and the family keeps no index or key order), `SizedFirst` (a named count property, ranked before the family, sizes the entries; a row may carry the declaring class's key order and a nested level), `OnKey` (Godot lists entries by number in a fixed key order, creating an entry on its creating key or on any key), `ByMode` (the key order is one of several, chosen by a sibling property's integer value, so a name's rank may read a sibling property and not its pattern alone:

VisualShader `flags/` by `mode`), `Ranked` (a ranker method computes the family's whole rank; the row's listed class is optional: a ranker that reads a class list names it, and a metadata file without that class raises `InvalidDataException`, while one that reads none leaves it null), `ByName` (Godot lists the names in code-point order, as its `AlphCompare` sorts them), `ByMatchedName`, `BySource` (the order comes from the contents of a sibling property's resource) and `ByPath`.

`ByMatchedName` gives the same order as `ByName` to a family no literal prefix starts, which the row's pattern names: a Theme's items.

The `OnKey` families and the sized families whose keys reset one another are the exceptions to source order:

Animation tracks on `type`, Skeleton3D bones on `name`, blend points on `node`, AnimationNodeTransition inputs on `name` (`AnimationNodeTransition::_set`; its `input_count` is editor-only and never stored), VisualShader nodes on `node` (`VisualShader::_set`), VisualShaderGroup nodes on `node` too (`ShaderGraph::_set`), SceneReplicationConfig properties on `path` (`SceneReplicationConfig::_set`, which creates an entry only when its index equals the count so far) TileSet patterns (`TileSet::_set` with `add_pattern`, which appends at the next index), TileMap `layer_N/` (`TileMap::_set` adds layers up to the index on any key; each layer's keys in registration order: name, enabled, modulate, y_sort_enabled, y_sort_origin, z_index, navigation_enabled, tile_data) and MeshLibrary `item/N/` (`MeshLibrary::_set` creates an item on any key; items by id, each item's keys in `_get_property_list` order: name, category (4.8), mesh, mesh_transform, mesh_cast_shadow, shapes, navigation_mesh, navigation_mesh_transform, navigation_layers, preview).

They come back entry by entry in numeric order, each entry's creating key first and its other keys in the declaring class's own `_get_property_list` order. A VisualShader goes graph by graph in Godot's type order (vertex, fragment, light, start, process, collide, start_custom, process_custom, sky, fog, texture_blit), each graph's nodes by id, then its connections, as `VisualShader::_get_property_list` lists them (its nodes are an `RBMap` by id).

An AnimationTree's `parameters/` are a `ByPath` row (`AnimationTree::_update_properties_for_node`, `animation_tree.cpp`): a node's own parameters before its children's, sibling names by code point, and one node's keys in the order its class lists them (`request` before `observer`; `current_state`, `transition_request`, `current_index`). A key the row does not list, a state machine condition included, follows the listed ones in source order.

Siblings Godot lists in another order still come back by code point, an accepted limit, since the true order needs the `tree_root` resource: the points of a blend space whose names do not sort in index order, a custom animation node's children, and the nodes of a blend tree that were not added in name order.

A TileSetAtlasSource comes back tile by tile (`DynamicPropertyFamilies.AtlasTileRank`, a `Ranked` row; `scene/resources/2d/tile_set.cpp`): tiles by (x, y), x first, numeric. Each tile holds `size_in_atlas`, `next_alternative_id`, `animation_columns`, `animation_separation`, `animation_speed`, `animation_mode`, then `animation_frame_N/duration` by N, then each alternative by numeric id (its marker, then its TileData keys), then unknown keys.

A TileData's keys go as the class properties in the metadata's list order, then occlusion layers (the compatibility key `occlusion_layer_N/polygon` first in its layer, then `polygon_M/polygon` by M), physics layers (`linear_velocity`, `angular_velocity`, then per polygon `points`, `one_way`, `one_way_margin`), `terrains_peering_bit` sides in Godot's neighbour order, navigation layers and custom data, every number numeric.

The owner ruled tiles by coordinates and alternatives by id, since the text keeps no record of the order Godot created them in; `UnorderedNames`' "TileSetAtlasSource tiles" entry in `ResourceBackTests` hides only tile and alternative order, moving whole tile and alternative blocks. The writer's alphabetical order stays.

Three more `Ranked` rows read no class list. An AudioBusLayout comes back bus by bus (`BusRank`; `servers/audio/audio_server.cpp`): each bus's keys, then its effects `effect/M/` by number, each effect's keys in order. An AudioEffectEQ's `band_db/<freq>_hz` come back by frequency (`BandRank`), the order every preset adds its bands in (`eq_filter.cpp`). A FontFile's `cache/N/` come back entry by entry (`FontCacheRank`;

`scene/resources/font.cpp`): the entry's keys, then its sizes by number, each size's metrics in order, then its textures by number (`offsets` before `image`), its glyphs by id (each glyph's keys as `advance`, `offset`, `size`, `uv_rect`, `texture_idx`) and its kerning pairs by their first, then second, number. Godot lists several sizes of one entry, the glyphs of a size and its kerning pairs in the order of the text server's HashMaps, which the text keeps no record of, so they come back in this canonical order and not in Godot's; the textures and a glyph's keys are in Godot's own order.

AudioStreamRandomizer `stream_N/`, LabelSettings `stacked_outline_N/` and `stacked_shadow_N/`, Skin `bind/N/`, SkeletonProfile `groups/N/` and `bones/N/`, and MeshInstance3D `surface_material_override/N` (by surface index) are sized families carrying their class's key order. Every entry list past ten comes back in numeric order.

Four more families come back in Godot's order. `instance_shader_parameters/` (CanvasItem, GeometryInstance3D) and ShaderGlobalsOverride `params/` are `ByName` rows: Godot lists them sorted by `AlphCompare`, so they come back in code-point order. ShaderMaterial `shader_parameter/` and MeshInstance3D `blend_shapes/` are `BySource` rows, read from the sibling `shader` or `mesh` through `SourceOrders`, a per-conversion cache.

A shader gives its local uniforms in declaration order, regrouped by `group_uniforms` as `ShaderMaterial::_get_property_list` does: groups in first-appearance order, and the ungrouped bucket where its first uniform appeared. `instance uniform` and `global uniform` are left out, as are uniforms hinted `hint_screen_texture`, `hint_normal_roughness_texture`, `hint_depth_texture` or `hint_blit_source0` to `3`. A shader with a preprocessor directive (a `#` with only blanks or comments before it on its line) keeps source order. A mesh gives an ArrayMesh's `_blend_shape_names` index.

The source is inline, an `x:Resources` entry by key, or an external `.gdshader` or text ArrayMesh read through the scene lookup (`ISceneFiles`) when the conversion has `SceneFiles` and `SourceKey`. Each file is read once per conversion, keyed by referrer, reference and the uid from `x:Uids`, then the reference's own uid.

A mesh file is parsed by the key the host serves it under: a text `.tres` as a `.tres`, and an `.xres` key as a resource, so `convert --back` orders `blend_shapes/` from the `.xres` converted in the same run. Anything unreadable keeps source order: a missing file, no lookup, a `.res` or `.glb` mesh, a `.tres` shader or a parse failure.

A missing file or a mesh that does not parse is warning GXC0122, once per file and reason at the first section that meets it; no lookup, a shader only the preprocessor could read, and a file that is not an ArrayMesh or has no blend shape names stay silent.

`UnorderedNames` hides three more families whose order the text cannot restore, because Godot walks a HashMap: FontFile `language_support_override/` and `script_support_override/` (the order the overrides were set in), BoneMap `bone_map/` (the order the profile's bones were added in), and the FontFile sizes of a cache entry with the glyph blocks and kerning pairs within a size (the text server's size, glyph and kerning HashMaps), which hides size order within an entry and glyph-block and kerning-pair order within a size, nothing else.

A sized family whose keys reset one another comes back in the declaring class's own order, with one nested level: a name ranks by entry, key, sub-entry, sub-key (the `subindex` and `subkey` groups of the row's pattern, with a `SubKeyOrder`). SpringBoneSimulator3D's `settings/N/` keys and the IterateIK3D subclasses' (CCDIK3D, FABRIK3D, JacobianIK3D) and SplineIK3D's are such: `SpringBoneSimulator3D::set_root_bone` and `ChainIK3D::set_root_bone` (and `set_end_bone`) with no skeleton zero the joints, and the spring collision setters are gated on `enable_all_child_collisions`, so a key set early loses what a later one restores. Entry and sub-entry lists (joints, collisions) past 9 come back in numeric order. IterateIK3D comes back in three passes in Godot's order: every setting's `target_node`, then each setting's chain keys, then every setting's joint keys (`settings/N/joints/M/`). SplineIK3D comes back in two: path and tilt keys, then chain keys.

A sized family whose keys reset nothing also carries its class's order once a fixture holds it, because the owner's ruling keeps every round trip byte-identical and Godot saves in `_get_property_list` order, not the `.xscn`'s alphabetical one. TwoBoneIK3D, LimitAngularVelocityModifier3D `chains/`, BoneTwistDisperser3D (its `joints/M/` as the nested level) and the BoneConstraint3D subclasses carry it: AimModifier3D, CopyTransformModifier3D and ConvertTransformModifier3D come back in two passes, every setting's BoneConstraint3D keys, then every setting's own keys. BoneTwistDisperser3D's `_validate_dynamic_prop` stores `end_bone_direction` only once `extend_end_bone` is set, and `twist_from` only while `twist_from_rest` is false, so its fixture sets both pairs.

## One error-tolerant XML parser

The core parses `.xscn` and `.xres` with GuiLabs.Language.Xml (formerly Microsoft.Language.Xml; Apache-2.0, targets net8.0 and netstandard2.0), a full-fidelity parser that keeps every span and builds a tree from half-typed text. Every host uses it: the Godot loader treats any error node as a load error, and the language server reports errors as diagnostics and keeps going. One parser means one set of parsing rules everywhere.

A comment is legal XML only between elements, never inside a start tag (XML 1.0, production `STag`), so a comment attaches to the element it precedes.


## The language server's LSP library

The language server speaks LSP through StreamJsonRpc, with hand-written LSP types for the messages it uses and source-generated JSON. StreamJsonRpc is the RPC layer Visual Studio itself depends on, so it carries no abandonment risk, and a small set of its own types keeps the server trimmable and NativeAOT-compatible.

Rejected: OmniSharp.Extensions.LanguageServer (its 0.19 line rests on Newtonsoft.Json and reflection, so it is not AOT-compatible, and its 1.0 is unlisted on nuget.org), Microsoft.VisualStudio.LanguageServer.Protocol (unmaintained since 2022, LSP 3.16 era) and CLaSP (a single prerelease, consumed by Roslyn from source).
## Canonical layout

- A start tag stays on one line when it fits in 100 columns; otherwise every attribute goes on its own line, indented 4 spaces from the tag.
- Elements indent 2 spaces. No XML declaration; UTF-8 without a BOM, LF line ends, a final newline.
- Inside an element: `<x:Uids>` first, then `<x:Resources>`, then property elements, then child nodes in scene order.

## Integer properties with a hint but no enum

Nine integer properties carry an enum-style hint with no C# enum behind it (`layout_mode`, `anchors_preset`, `ProgressBar.fill_mode` and others). They are written by the hint's display name for the stored index, in PascalCase (`AnchorsPreset="FullRect"`, `LayoutMode="Anchors"`); the reader also accepts the integer.

## Where the rest of a `.tscn` goes

- `unique_id` is kept as `x:UniqueId`, the last attribute, wherever the `.tscn` has it, so a save from the editor does not churn ids and 4.7's id paths keep resolving.
- An inherited scene is a root element whose tag names a scene (`<c:Modal …>` at the root); no marker, since a root cannot be an instance.
- `Script="res://…"` is an attribute, as the inspector shows it.
- Groups are `x:Groups="a, b"`, sorted as Godot sorts them.
- A node's `index`, a non-root `owner`, `instance_placeholder`, `node_paths` and 4.7's `parent_id_path` and `owner_uid_path` are kept as `x:` attributes (`x:Index`, `x:Owner`, `x:InstancePlaceholder`, `x:NodePaths`, `x:ParentIdPath`, `x:OwnerUidPath`), and a connection's `from_uid_path` and `to_uid_path` as `FromUidPath` and `ToUidPath` on its `<x:Connect>`, each written only where the `.tscn` has it, so a conversion without a running Godot round-trips.

  An instance placeholder, which a `.tscn` writes with no `type`, is an `<InstancePlaceholder>` element holding `x:InstancePlaceholder="res://…"`, the class Godot builds it as; its properties are never dropped as defaults, since Godot saves them against the instanced scene.
- Not stored: `load_steps` (4.7.2 no longer writes it), `format` (chosen again on conversion back), `script_class` (it follows from the script), and `ext_resource` and `sub_resource` ids (references are paths and keys; ids are made again on conversion back). The scene's own uid lives in its `.uid` sidecar.

## The metadata file

- The dump tool is a GDScript run by headless Godot (`godot --headless --script`), with no build step, so it shares no files with the C# core.
- Its output is JSON, one file per Godot minor version (`metadata/godot-4.7.json`), with a top-level `version` key (`<major>.<minor>`) that `GodotMetadata.LoadBundled` checks against the version the file is bundled as. Each class lists only its own properties and signals, with a link to its parent; names containing `/` are not properties. Each class also records the inherited defaults it changes (`defaultOverrides`), since Godot saves a property only when it differs from the default for the node's own class (`Button` has `focus_mode` All).

  The exception is `themeOverrides`, which a class that is `Control` or `Window` or inherits one carries as its full list, inherited items included: each `theme_override_<family>/<item>` entry with its type, hint and hint string, read from an instance, so the file records each family's type and the item names. Defaults are stored as Godot's own value text (`Vector2(0, 0)`), the grammar a `.tscn` uses, so the core reads them with its `.tscn` value reader.

## Test fixtures are synthetic

The `.tscn`/`.tres` reader and writer are tested on small scenes and resources made for the tests, one per section and value type, then re-saved by headless Godot 4.7.2 so the expected bytes are 4.7.2's own; those in `tests/fixtures/tscn48/` are saved by Godot 4.8, so theirs are 4.8's.

They are committed. A node's `unique_id` cannot be pinned from a script, so regenerating the scene fixtures rewrites those numbers, and a built-in scene's `node_ids`, and nothing else. The owner's projects are not copied into this public repo: the converter runs on them in place (GXAML-8).

## Canonical formatting on save

Every save, by the Godot editor or the formatter, writes one fixed layout, like gofmt: diffs come only from real changes. Comments are kept, attached to the node or attribute they precede; hand line breaks and attribute order are not.

A save goes through `.tscn` text, which holds no comments, so they are carried over from the file being replaced. A node keeps its comments across a rename or a move: it is matched by its `x:UniqueId` first, then by its path from the root. A comment the save cannot carry is dropped with a warning naming it, never silently.

A save keeps a theme's names the same way. Godot holds only values, so `PreviousNames` carries each `{Type.item}` over from the file being replaced: a property keeps its name while it stands where a name is read, the item it names is still in that Theme with a value of its kind, and the property holds its old value or that item's new value. Any other property is written as its value, and no name is made up.

When a palette color is changed in Godot and the theme is saved, the items that pointed at it follow the palette (the owner's ruling): they keep the name and take the new color. An item set to another color gets that color, without the name.

A value Godot leaves out because it equals the class default, such as a StyleBox color, is judged as that default and can keep its name; a theme item has no default, so one that is gone stays gone. A renamed item or type and a new copy of a StyleBox match nothing and keep no name. Where the names would lead back to themselves, one of them gives way to its value.

The open theme takes the followers' new values too, after a save over the theme's own file (or its scene's) without `ChangePath`, or a save that takes over the paths, so Godot shows what the file says and a second save without a reload keeps the names. Ctrl+Z does not undo that step by itself (the owner's ruling). Any other save, and one that fails, leaves the open theme as it was.

A save keeps an `x:Resources` key: the saver pairs a sub_resource with the previous document's entry by id first (the id the conversion back gives the entry, the same conversion the loader ran, and the type must agree), so an edited resource keeps its key and every reference, and its comments carry. A resource with no id hit falls back to the same `resource_name` or equal properties.

Only a sub-resource the saved file owns pairs by id, because Godot's text saver re-mints the second of two repeated ids and a sub-resource from another file can carry the same id.

When an id pairs, the original keeps the key and a value-equal duplicate takes `Type1`; a resource whose type changed under the same id gets a new key; a keyed entry used once goes inline and drops its key, which no duplicate then takes, and its comments move to the inline resource.

The first save of a hand-written file writes it in this canonical form, with no attempt to keep the file's own spelling: an instance written `x:Instance` becomes its scene's namespace tag, and a relative reference is written as its `res://` path, since loading resolves it before Godot sees the scene. A scene namespace no tag uses is not written (the owner's ruling). Comments still carry.

A file's id state is kept: when the file being replaced has no `x:Uids` table the save writes none, and when none of its nodes has an `x:UniqueId` the save writes none, so a tool's one-attribute edit (godot-mcp's `attach_script`) diffs as that attribute. Godot mints a `unique_id` for every node it packs (`PackedScene::pack`), so the save drops them on the way back. A file in which some nodes carry an id is written with an id on every node.

From then on a save of an unchanged scene changes nothing, so the one-time diff is the cost of a single form; keeping each file's own spelling would leave two forms of one scene.

## References: paths inline, XML namespaces for scenes

- A file is referenced by its `res://` path where it is used (`Texture="res://Art/frame.png"`).
- Each referenced file's uid is kept in an `<x:Uids>` table the tools maintain, so a move made outside the editor can still be resolved.
- A scene folder maps to an XML namespace (`xmlns:c="res://Scenes/Components/"`), so an instanced scene is a tag: `<c:Modal Name="%Confirm" />`.
- An inline sub-resource is a XAML property element (`<PanelContainer.ThemeOverrides><StyleBoxFlat … /></PanelContainer.ThemeOverrides>`).

## C# throughout

One C# core (parser, writer, metadata, `.tscn` conversion) serves the Godot addon, the CLI, the language server and the Visual Studio extension. The Godot addon is C#; the target is Godot 4.7+ .NET.

## The core's implementation choices

Choices the format rulings above leave to the core, made by the orchestrator while the core was built; they are open to the owner like any orchestrator decision.

- **Tags** are the C# class names (`CpuParticles2D`), following "XAML syntax with C# names".
- **Script properties** keep their stored name verbatim (`rowScene`); one that collides with an engine property's C# name uses `x:Prop`.
- **The `x:` namespace** is `https://github.com/leftos/godot-xaml/format/1`, which doubles as the format version. There is no default `xmlns`: unprefixed tags are Godot classes.
- **Scene namespaces.** The project root folder is `xmlns:res="res://"`. A tag's file extension comes from the matching `<x:Uids>` path, else `.xscn`. A file name that is not an XML name uses `<x:Instance Scene="res://…">`. Namespace declarations sit only on the root, and the writer declares only those a written tag uses, one declared by hand included (the owner's ruling).
- **Diagnostics** live in `GodotXaml.Core.Diagnostics`: stable `GX` codes, UTF-16 offsets, a line map giving 0-based positions for the language server and 1-based ones for the loader. Any error fails a Godot load.
- **Unknown elements.** An unknown class tag (a GDExtension class) is kept as a node of unknown type with a warning. An unknown `x:` element or attribute is an error and is not kept.
- **A getter's type wins.**

  Godot registers some properties with a type their getter does not return (`oversampling` is registered as float with `ADD_PROPERTY` in `AudioEffectPitchShift::_bind_methods` while `AudioEffectPitchShift::get_oversampling` returns int; `theme_type_variation` is declared String with a StringName default), and it saves the getter's value (`SceneState::_parse_node` in scene/resources/packed_scene.cpp); ClassDB's default is the raw getter value too (`ClassDB::class_get_default_property_value`).

  The metadata dump records each property's getter return type where it differs from the registered one (`getterType`), and an attribute is typed by that getter type wherever the metadata has one, on a known class (with or without defaults) and on an element of unknown class alike, and by the declared type otherwise, so such a value is an attribute and converts back as Godot writes it, and a value written in the declared type still reads.
- **Flags** are written as .NET's `[Flags]` text joined with `", "`; leftover bits mean the integer. FLAGS-hint integers without an enum take bit `1 << i` unless the hint gives `:value`. A hint display name becomes PascalCase by splitting on anything not a letter or digit. An empty hint means the integer.
- **References.** An explicit null is `{x:Null}`. A file inside Godot value text is `Resource("res://…")`; `ExtResource(…)` is rejected in `.xscn`.
- **Rect2, Plane, AABB** are Godot value text.
- **Quoting.** Values use `"`, or `'` when they hold `"` and no `'`. `&`, `<`, the quote character, newline, carriage return and tab are written as references; reading decodes per XML.
- **Order details.** `xmlns` declarations first on the root; `x:Key` first on a resource; signal attributes join the alphabetical run; `x:` attributes alphabetical with `x:UniqueId` last; property elements and `x:Prop` by name (a Theme's grouped by type); `x:Connect` in model order (connection order is call order); `<x:Uids>` by path; `<x:Resources>` in model order; no blank lines.
- **Connection flags.** Persist is implied and never written in `Flags`; a connection without Persist writes the integer.
- **Property elements** name their own tag as owner (`<c:Modal.Theme>`, `<x:Override.Theme>`).
- **A value that does not fit its type's compact form** (an int in a float property, a script property on an instance whose stored name matches an engine property of another type) is written as `<x:Prop Name="…" Value="…" />` with Godot value text. The codec decides by reading its own attribute text back and comparing, so every round trip is exact. On an untyped attribute or `x:Prop`, `Resource("res://…")` alone reads as a file and `{Key}` as a resource key.
- **Groups.** A group name holding a comma or edge whitespace makes `x:Groups` fall back to Godot array text.
- **Uids** are `<x:Uid Path="res://…" Value="uid://…" />` entries.
- **Connections.** `<x:Connect>` names its signal with `Signal`, or with `GodotSignal` (Godot's name verbatim) where `Signal` would read back as another signal; it carries `FromUidPath` and `ToUidPath` as comma-separated integers; `To` defaults to `.`; Persist is implied and flag names come from `Object.ConnectFlags`.
- **Attribute values** are entity-decoded by the parser, not the XML library. A bad reference is the library's `GX0001` and the value is kept as written.
- **Library errors** become `GX0001`. An element's diagnostics span its tag name, a value's diagnostics span the value. The warnings are `GX0107` (unknown class) and, by the owner's ruling, `GX0124` (a capitalised name that is no property of the class, on an element with no script), which spans the attribute's or property element's name.
- **The `x:` prefix** is whatever the root binds to the format URI. An element with an undeclared prefix is kept as an unknown node; such an attribute is dropped.
- **Signal attributes.** An attribute on a known class with no engine property of that C# name is recognised as a signal.
- **`x:Key`** is accepted only on an `x:Resources` entry; a repeated one is `GX0116`.
- **`x:Groups` and `x:NodePaths`** split on commas, or read as Godot array text when the value starts with `[`.
- **Comments** attach to the next node, property, connection, uid or resource read. Trailing ones attach to the element, property element or table they end. When the element they precede is not read, they carry over to the next element read.
- **The `.tscn` reader follows the newer loader.** The reader takes no Godot version, so where 4.7's and 4.8's text loaders differ it takes 4.8's behaviour and error texts (the connection tag's `Missing 'from' field …` and its siblings start with a capital). A `[node]` with no `name` field is refused (`Missing 'name' field from node tag`): 4.7.2 goes on with a name index it never set, and 4.8 calls the file corrupt (`scene/resources/resource_format_text.cpp`, the node tag).
- **A document with no root** gets a stand-in root and `GX0004`.
- **Writer entry.** `XscnWriter.Write(document, metadata)` returns the text: LF, a final newline, no XML declaration, 2-space indent. A start tag stays on one line up to 100 columns, else one attribute per line indented 4.
- **Writer attribute order.** `Name`, `Script`, the rest ordinal, then the `x:` attributes with `x:UniqueId` last. Content order is `x:Uids`, `x:Resources`, property elements and `x:Prop` by name, `x:Connect`, children. A Theme's `x:ThemeType` elements sort by type among its other elements, each before its type's `x:Prop`s.
- **Omission.** A property is never omitted for equalling its default; only a scalar `layout_mode` under a Container is, since the parent decides it.
- **Signal attributes on write.** A connection is a signal attribute only in the simple case (scene root receiver, Persist only, no binds) and in a leading run that keeps call order; any other connection is `x:Connect`.
- **Writer `x:Prop`.** A property whose attribute name would read back as something else, is taken, has comments or repeats a name is written as `x:Prop`; once a name is written as an element, all properties of that name are.
- **Prefix clash.** A scene namespace whose prefix is `x` is written as `x1`, `x2`, and so on.
- **Characters XML 1.0 cannot hold.** A string with one is written as `x:Prop` with `\uXXXX` escapes, binds included; group and node-path names fall back to escaped array text. A property's file path with one is written as `x:Prop` too. A plain-text field (a name, a path) with one throws `ArgumentException`, and a lone surrogate anywhere throws.
- **Writer comments.** A carriage return in a comment becomes LF. An empty table that has comments is still written.
- **Malformed structure.** A duplicate attribute is `GX0113` (the first is kept), a scene-prefixed attribute `GX0114`, a second table `GX0115`, and a class tag that is not a Resource where a resource goes (a property element, an `x:Resources` entry, an `.xres` root) `GX0117`, the element still read. `Name=""` and `Name="%"` are `GX0104`.

## Sub-resource ids follow where they are used

A built-in sub-resource's id is minted from where it is used: its site key (the element path and property it sits in, nested), or its `x:Resources` key. It does not depend on its position among the sub-resources, so an edit elsewhere in the file keeps every other id.

Why: the format stores no ids (the owner's "Not stored" ruling, "Where the rest of a `.tscn` goes"), so a save and the next load must compute the same id from the document alone. The saver gives each sub-resource the path `<file>::<id>` the next load mints, and a load registers its sub-resources in the cache under the same paths, so the open resource and a reload are one object.

Godot fact (4.7.2): the C# dispatch of a `ResourceFormatLoader._load` override copies the returned Variant and never disposes the original (`ScriptMethodsGenerator.cs` in GodotSharp's source generators, and `VariantUtils.generic.cs`). A C# `_Load` that does not dispose its Variant keeps the returned scene alive, and its sub-resources stay in the cache.

## Exported games load binary through a remap

An `EditorExportPlugin`, registered by an `EditorPlugin` the project enables, loads each `.xscn` and `.xres` through the loader at export, saves Godot binary and adds it with `add_file(path, bytes, remap: true)`, so the exported game loads binary through Godot's `.remap` and runs no addon code at load. The raw XML is not shipped.

The loaders are packed too, as a fallback and for a `.xscn` autoload's type check (`main/main.cpp`, which asks `get_resource_type` of the original path, and that lookup does not follow a remap). The binary sits under `res://.godot/exported/godot-xaml/`, named as Godot names its own conversions, so a project holding both `a.xscn` and `a.scn` gets no clash.

The `.xres` loader reports the type of the file's root tag (a prefix read, not a full parse), so a `Theme.xres` is a Theme in the editor's pickers and in "export selected resources"; an unreadable first tag reports `Resource`.

A file that fails to convert fails the export, naming the file and the error. Godot 4.7.2 gives an export plugin no way to change the export's result: `export_project_files` never reads plugin messages, and a headless `--export-pack` exits 0 whatever they say. So a failure is an `AddMessage(Error)` and a `Skip()`, the way Godot's own .NET export plugin reports one: the editor's export dialog shows "Failed.", and headless the `ERROR: godot-xaml:` line is the signal.

The filtered global class list keeps a script only when the script is exported, and a loader dropped from it silently fails every `.xscn` that was not converted. So the export plugin checks, in every export mode, that both loader scripts survive the mode's own rule and the include and exclude filters, and otherwise fails the export naming the filter to fix.

## Version 1 scope

- `.xscn` scenes and `.xres` resources, opened, edited and saved in Godot 4.7+.
- A lossless `.tscn`/`.tres` converter, run on the owner's projects (delve-the-dungeon first), with a check that converting back yields the same scene.
- Visual Studio: completions, enum names and errors while typing, and a live preview pane rendered by Godot; clicking a node in the preview selects its element in the text.
- VS Code: the same language server.
- Agent tooling: a CLI (convert, check, format) and godot-mcp support for the new files.

Later versions: editing the selected node in Visual Studio's Properties window, then a full visual designer in Visual Studio.

## Releases

Version 1 ships in four releases; the ones still to come are tracked as Linear's `vNext`, `vNext+1` and `vNext+2`:

1. **First release** (0.1.0), the one the owner's repos start trying: the core (model, parser, canonical writer), the `.tscn` conversion run on the owner's projects, the addon's loader, saver and export support, an install a project can follow, the CLI, and godot-mcp support for `.xscn`. A project can convert its scenes, edit them in Godot, ship a build, and let its agents preview and edit them.
2. **Second**: fixes and polish of what the first release ships, before any new feature: the conversion and the parser, the CLI's `convert` and `check`, the addon, the metadata dump and the docs, with the name checks against GodotSharp and the Godot comparison of resources.
3. **Third**: the language server and the VS Code extension.
4. **Fourth**: the Visual Studio extension and its preview pane, with the addon's preview server, which the addon already carries.

The later versions above sit in no release. Everything godot-xaml needs from godot-mcp is owner-approved at High priority there.

The editor extensions wait until the core works as solidly as possible: the next releases hold only core features, polish and bug fixes, and the VS Code and Visual Studio extensions (with the preview pane) sit in the Backlog, their work so far kept on `feat/vscode-extension`, until the owner resumes them.

## Friction from projects using godot-xaml is filed as GitHub issues

From the first release, every repo that uses godot-xaml files each friction (a conversion that comes out wrong, a load error, an editor save that changes a scene it should not, a tooling gap) as a GitHub issue on `leftos/godot-xaml`, one per friction, naming the version, what happened against what was expected, and the workaround, as godot-mcp's friction rule does. The repo is public, so a private project's scene goes in as a minimal repro, never pasted whole.

## A project conversion is all or nothing, and backs up what it removes

`godot-xaml convert --project <root>` converts both ways: forward (`.tscn`/`.tres` to `.xscn`/`.xres`) by default, and back with `--back`, each rewriting references, scripts and `project.godot` the same way.

It skips `addons/` (third-party addon scenes stay as they are, and references to them are left alone), `.godot/`, `godot/` directly under the root when the project sets `application/config/use_hidden_project_data_directory=false` (Godot then names its data folder `godot`), every folder whose name starts with `.`, and every folder holding a `.gdignore` file. There is no flag to include `addons/`.

It always backs up what it removes or edits, unless the user passes `--nobackup`. The backup is a folder beside the project (under the project's parent, so no scan of the project finds the copies), not the Recycle Bin, since the bin cannot meet "always": Windows silently deletes a file it cannot recycle and other systems have no bin.

It is all or nothing. The outputs are written to a hidden staging folder first. If any source fails, the staging folder is deleted and the project is left exactly as it was, with every error listed in that run. Only when every source converts are the originals backed up, the outputs moved in, the scripts and `project.godot` edited, and the originals removed. A failure after the first move is reported as a part-converted project, naming the backup to restore from; there is no automatic rollback.

## A project conversion leaves the files Godot loads before any addon as text

`convert --project` leaves as text the files named by `gui/theme/custom`, `gui/theme/custom_font`, `audio/buses/default_bus_layout`, `display/mouse_cursor/custom_image`, `rendering/environment/defaults/default_environment` and `internationalization/locale/translations`. For `audio/buses/default_bus_layout`, that is its default path `res://default_bus_layout.tres` unless an untagged key sets it, when that file exists.

It also leaves every `.tres`/`.tscn` those reach through ext_resources, and every file a left file's `.gd` or `.cs` script names by a `res://` or `uid://` string literal, transitively.

`.cs` is followed on purpose though a C# load runs after the addon's loaders exist: a wrongly left file only stays text, while a wrongly converted one breaks the game. Everything else converts.

A `uid://` value is resolved from the sources' headers, and a feature-tagged key counts. A `uid://` that names no file leaves nothing and prints nothing. The CLI does not read `override.cfg`. Each left file is named on an uncounted line, and the run neither converts, renames, backs up, removes nor rewrites references to it.

Why, from the Godot 4.7.2 source: Godot loads these files before `ResourceLoader::add_custom_loaders()` (`Main::setup2` in `main/main.cpp`, through its `initialize_theme`, `load_default_bus_layout` and `load_project_translations` calls, before `Main::start` calls `add_custom_loaders`), so the addon's loaders do not exist yet; and a left theme whose ext_resource was converted fails whole at startup (`ResourceLoaderText::_parse_ext_resource` in `scene/resources/resource_format_text.cpp`).

Whether a left file hits an export is unmeasured.

## A project conversion runs on one thread

`convert` stays serial: a conversion is a one-time step, so its speed does not justify the ordering and buffering parallel work would add to its output. A slow run is fixed by removing repeated work.

## A script-class `.xres` is found through a snapshot of the global classes

An `.xres` whose root `Script=` declares a global class (a GDScript `class_name` or a C# `[GlobalClass]`) answers `get_resource_script_class` with that class, and loads by the class name (`ResourceLoader.Load(path, "MyRes")`, `Exists`, `GetRecognizedExtensionsForType`), so the inspector's typed picker, typed Array and Dictionary drops and the FileSystem dock's script-class icon find it. The format does not change: `.xres` stores no `script_class`, and its resource type is still the native root class.

The loader answers from `GlobalClassSnapshot`, an immutable copy of the global class list built on the main thread and read from any thread, because the editor asks loaders for script classes from its scan thread and the live list is replaced on the main thread with no lock. It is rebuilt when the editor plugin enters the tree and on each `EditorFileSystem.script_classes_updated`, by `XresFormatLoader`'s constructor on the main thread, and by the game's explicit call to `XresFormatLoader.RefreshGlobalClasses()` after `ProjectSettings.LoadResourcePack` mounts a pack that declares global classes. The call is explicit because the engine gives no hook: a mount refreshes Godot's own list but re-creates no loader and emits no signal. The owner chose a public static call over documenting the limit or rebuilding automatically.

The constructor rebuild alone is not enough, from the Godot 4.7.2 source: at startup the loaders are built from the previous session's class cache (`main/main.cpp`, `Main::start`) and are not re-created after the first scan stores the fresh list (`editor/file_system/editor_file_system.cpp`: the first scan, the plugin load, then the threaded scan that asks a loader for a new `.xres`'s script class). A script deleted in the FileSystem dock emits `script_classes_updated` twice: the first, from `FileSystemDock::_resource_removed` (`editor/docks/filesystem_dock.cpp`), comes before the loaders are re-created, and the second, from `EditorFileSystem::_update_script_classes` (`editor/file_system/editor_file_system.cpp`), re-creates them. Between the two, only the plugin's hook keeps the snapshot right.

The plugin connects that hook by object and method name (`new Callable(this, MethodName.OnScriptClassesUpdated)`), not as a C# event. An assembly reload releases each C# delegate callable's handle before the domain reload and sets it again only after deserializing it (`modules/mono/csharp_script.cpp`, `CSharpLanguage::reload_assemblies`), so an emit in between logged `delegate_handle.value is null`, `Delegate::Invoke` and `script_classes_updated ... Method not found` errors, and the event's `-=` at exit no longer matched the restored connection. A by-name slot is skipped as invalid while the reload has the script removed (`core/variant/callable.cpp`, `Callable::is_valid`; `core/object/object.cpp`, `Object::emit_signalp`) and is called again once the reload gives the tool script a new instance. `_ExitTree` disconnects an equal callable when `IsConnected`.

## The editor reads scene groups by loading every `.xscn`

The addon documents the cost (`docs/guide/limitations.md`, "Projects") and adds no workaround, because Godot 4.7.2 leaves none.

From the source: `PackedScene::get_scene_groups` (`scene/resources/packed_scene.cpp`) reads a scene as text only when its extension is exactly `tscn`, answers from `ResourceCache` when a `PackedScene` is already loaded at the path, and otherwise calls `ResourceLoader::load`. `ResourceFormatLoader` has no virtual about groups (`core/io/resource_loader.h`), and the cache's `ProjectSettings` methods are not bound (`core/config/project_settings.cpp`), so the addon cannot answer groups cheaply or add entries to the in-memory map.

Rejected: writing `.godot/scene_groups_cache.cfg` from the plugin. `ProjectSettings` reads the file once at startup, before any plugin, and the next update rewrites it from memory, so the entries would be lost and Global Groups rename and remove would miss every scene. Rejected: returning a groups-only stub `PackedScene` from `_Load`. The engine's call is indistinguishable from any other load (`CACHE_MODE_REUSE`), and its result is cached at the path, so any load of that path in the frame would get the stub.

A loader hook proposed to Godot (a `ResourceFormatLoader` virtual that `get_scene_groups` asks before its load) would remove the cost.

## The addon's temp files live in a per-user private folder

The load and save routes write their converted text in the folder `AddonTempFolder` resolves: on Linux `$XDG_CACHE_HOME/godot-xaml` when that is absolute, else `$HOME/.cache/godot-xaml`; on macOS `~/Library/Caches/godot-xaml`; on Windows `%TEMP%\godot-xaml`, whose temp folder is already per user. On Unix the folder is created owner-only (mode 0700) and its mode is set as well, so a folder another account made is rejected. The folder is resolved on first use and a usable result is cached; an exported game, which has no project folder on disk, resolves it the same way.

When the folder cannot be used (no absolute `HOME`, a path inside the project, another account's folder, no write access), the addon uses a fresh per-process `godot-xaml-{random}` folder in the OS temp folder and warns once. The fallback is private to the process, so a load or save never fails over the temp folder. Clean-up stays the failed-load prune of files over a day old. The prune also removes Godot's backup-save leftovers of the save route's temp files under the same rule: with the editor's backup-save, `ResourceSaver.Save` writes a sibling of `{guid}.tscn` or `.tres` first and renames it at close, so a crash mid-save leaves it. The name is exactly 32 lowercase hex characters, `.tscn` or `.tres`, then `-` and six ASCII letters or digits (unix `mkstemp`) or digits and `.tmp` (Windows). Other names are left alone.

Rejected: the shared `/tmp`. Another account can create `/tmp/godot-xaml` first and block every load and save, or own it and read or swap the converted text between the addon's write and Godot's read. Rejected: `OS.GetCacheDir()`. On Windows it fills a function-local static without a lock on its first call (`platform/windows/os_windows.cpp`, `OS_Windows::get_cache_path`), and the base fallback is `"."` (`core/os/os.cpp`, `OS::get_cache_path`), which can land in the project.

The export plugin writes its temporary binaries in `res://.godot/exported/godot-xaml/`, where Godot saves its own export conversions, instead of the OS temp folder. The saver gets that file's absolute path: a `res://` path makes the editor's save callback write a folding file in `.godot/editor/` that is never removed, and a uid is minted for it.

## The addon disposes what it makes, not at shutdown

Every `Variant`, `StringName`, `NodePath` and Godot `Array` or `Dictionary` the addon makes is disposed in the call that made it, and a literal compared against as a `StringName` is a `static readonly` field. The addon installs no shutdown hook that disposes or collects them.

Godot fact (4.7.2): GodotSharp registers each of these in `DisposablesTracker.OtherInstances` under a weak reference and disposes at shutdown only what is still reachable (`modules/mono/glue/GodotSharp/GodotSharp/Core/DisposablesTracker.cs`, `OnGodotShuttingDown`). One a GC has found unreachable is left to its finalizer, and nothing drains the finalizers before `Main::cleanup` (`main/main.cpp`) tears the engine down, so a finalizer that runs late calls into a freed engine and can crash the process, with a native access violation or a `Fatal error.` line and a `*.Finalize()` stack.

Godot fact (4.7.2): C#'s `GodotObject.InstanceFromId`, and `IsInstanceIdValid` through it, build the object's wrapper from a raw pointer with no reference held (`modules/mono/glue/runtime_interop.cpp`, `godotsharp_instance_from_id`). On a ref-counted object the caller does not hold, the finalizer thread can free it inside the call and Godot dies.

So to ask whether such an id is alive, the addon calls Godot's own `is_instance_id_valid` through an `Expression` (`core/variant/variant_utility.cpp`), which makes no wrapper (`SubResourceOrigins`).

Godot fact (4.7.2 and 4.8.0): GodotSharp's map from a C# type to its script holds only a raw pointer (`_scriptTypeBiMap`, `modules/mono/glue/GodotSharp/GodotSharp/Core/Bridge/ScriptManagerBridge.cs`), and the entry goes only in `CSharpScript::~CSharpScript` (`modules/mono/csharp_script.cpp`). Only live instances or another holder of the script keep it alive.

So a `new` on the main thread, made while the .NET finalizer thread is destroying the last instance of the same class, finds a dying script, gets a null reference and aborts the process (`CSharpLanguage::tie_user_managed_to_unmanaged`). A script file of the class's own does not prevent it.

Loading a C# script by its path reads the same pointer (`GetOrCreateScriptBridgeForPath`, and `ResourceFormatLoaderCSharpScript::load` in `modules/mono/csharp_script_resource_format.cpp`), and would fail with "Could not create C# script" instead of aborting. That is by reading the source, not reproduced.

So a C# class that derives from a ref-counted Godot type and is made repeatedly with `new` is disposed on the main thread, or has its script held. The addon disposes its export plugin as the plugin leaves the tree (`XscnEditorPlugin`), and the checks' own logger holds its script (`WarningLog`, `godot/checks/Checks.cs`).

Rejected: a shutdown hook that forces a GC and waits for the finalizers. It would add a full GC to every game's exit. Godot's generated dispatch leaves one `StringName` per C# loader per engine `_HandlesType` call, which is Godot's own code and outside the addon's reach; the check `LoadLeavesNothingToTheFinalizer` therefore calls each loader's `_HandlesType` directly.

## The editor checks fail on engine errors, not warnings

`godot/editor-checks.ps1` fails the run on any line of an editor's stderr starting `ERROR: `, `SCRIPT ERROR: ` or `SHADER ERROR: ` (case-sensitive), even when every check passed and the editor exited 0, and prints each as `ENGINE-ERROR editor-<mode> <kind> <line>`, `<kind>` one of `ERROR`, `SCRIPT-ERROR`, `SHADER-ERROR`. Warnings (`WARNING: `) stay informational and never fail the run.

Rejected: failing on `ERROR: ` alone. A script or shader error is as much a defect in the addon's editor behaviour as an engine error, and Godot prints it under its own prefix.

## The preview server

The open Godot editor's addon can listen on a local socket, render the `.xscn` text a client sends into a `SubViewport`, and send back an image and each node's rectangle, so the Visual Studio preview pane shows a scene as Godot draws it and a click in the image selects the element in the text. The text need not be saved: the server never touches the user's `.xscn`, and a request is rendered from the text it carries, with relative references resolved against the document's `res://` path.

**Lifetime.** The server is off until a project turns it on with the project setting `godot_xaml/preview_server/enabled`, default off, so no editor listens for a feature its user did not enable. The plugin starts the listener in `_EnterTree`, follows the setting live (`FollowPreviewSetting` on `settings_changed`) and stops it in `_ExitTree`. It survives the C# assembly reload the plugin already survives: the server stops before the reload and a new one starts after it when the setting is on, with a new port, token and discovery file (`XscnEditorPlugin`, `OnBeforeSerialize` and `OnAfterDeserialize`).

A reload that fails leaves the plugin without `OnAfterDeserialize`, so the server stays off and the setting is not followed until the next reload that succeeds.

**Transport.** Loopback TCP. Each editor binds `127.0.0.1` on a free port, never all interfaces (`TCPServer.listen` in `doc/classes/TCPServer.xml` defaults to `*`), and writes `{port, token, pid, project}` to a discovery file under `%LOCALAPPDATA%\godot-xaml\editors\` (the platform's per-user local data folder elsewhere). The client picks the file for its project and sends the token; a connection without the token is refused. A stale file (pid gone, connect refused) means no editor is open. The file is removed when the server stops.

The listener uses the .NET runtime (`System.Net.Sockets`), since Godot has no named-pipe or Unix-socket class. The accept loop and each connection's reader and writer run on the thread pool and never call Godot; every call on a scene, a `SubViewport` or the `ResourceLoader` runs on the main thread. The one Godot work off it is the encode of a render's image (Server rulings, below).

**One server per editor.** Every request names its project, and a request for another project than the editor's is refused with a named error, so a second editor never answers for the first one's project.

**Protocol.** JSON-RPC 2.0 over a `Content-Length`-framed stream, as LSP frames it, written by hand with `System.Text.Json`. The image is a base64 PNG in the result. A superseded request is cancelled by a notification. Requests are latest-wins: the server keeps one pending request per document and drops older ones, so a keystroke stream never queues stale renders.

**Dependencies.** The addon takes no new NuGet dependency (no StreamJsonRpc): the codec and the server use only the .NET runtime (`System.Net.Sockets`, `System.Text.Json`), because the addon is copied beside one `PackageReference` and a new package would land in every user's game project.

**Image.** PNG, a base64 string in the result's `image`, omitted when there is none: headless, no draw within 30 frames of the start, broken text with no good image kept, or an image that does not fit the reply (Reply size, below). The request carries `width`, `height` and an optional `scale`, a number defaulting to 1; a `scale` below 1, not finite or not a number is `-32602`.

The owner's ruling (GXAML-168): scale is pixel density. The scene lays out at `width` x `height` and is drawn at `scale` times as many pixels, so the image is round(`width` x `scale`) x round(`height` x `scale`), each side clamped to 1..4096 so a client cannot ask for unbounded memory in the editor.

The layout size is the image size over `scale` (at least 1), so the clamp shrinks the layout only when it bites. The `SubViewport`'s size is the image size and its 2D size override is the layout size, with the override stretching. Rectangles are in image pixels.

Godot facts (4.7.2): a `SubViewport` that is not on screen is not visible, so its `render_target_update_mode` is set to once rather than the default when visible; the server does not await a signal for the texture: it sets the mode on the frame after the start and reads the image on a later frame, once a frame has been drawn since that ask (`Engine.get_frames_drawn`), up to 30 frames, and `Image.save_png_to_buffer` encodes without a file.

Headless Godot cannot produce an image: the dummy renderer's `render_target_get_texture` returns an empty RID (`servers/rendering/dummy/storage/texture_storage.h`), so only a windowed editor renders pixels.

**Reply size.** A render reply's body is at most 16 MiB, the most a frame after the ping can hold. An image that does not fit is left out: `image` is absent, `stale` is false and the optional field `imageOmitted` gives the reason. It is not stored, and the document's older stored image is dropped too.

A reply over the bound without its image is instead the error `-32005`, "the reply is over the size a reply can hold". A stale image that does not fit is left out the same way but stays stored.

**Its own world.** A preview's `SubViewport` has a `World3D` of its own (`own_world_3d`) and embeds sub-windows (`gui_embed_subwindows`), so a 3D document never appears in the editor's 3D view and a visible `Window` is drawn inside the picture instead of opening an OS window. A `Window` that is the root is drawn at its `Position`, so its Controls' rectangles are moved by it.

The owner's ruling: a document holding any `Node3D` gets the editor's default sun when it has no `DirectionalLight3D` and the default sky when it has no `WorldEnvironment`, with scripts on or off, at the engine's default values and never the user's changed ones; a document with no `Node3D` gets neither. The added nodes sit beside the document's root, outside its tree (`XscnPreviewWorld.AddDefaults`).

Godot facts (4.7.2): the values are those `Node3DEditor` starts with, from its constructor, `_load_default_preview_settings` and `_preview_settings_changed` (`editor/scene/3d/node_3d_editor_plugin.cpp`), and a light or environment counts wherever it sits under the edited scene, as `Node3DEditor::_node_added` counts it.

A viewport draws 3D only when it has a camera (`servers/rendering/renderer_viewport.cpp`). The owner's rulings: a preview with no camera and visible 3D geometry gets a `Camera3D` of its own beside the document's root (`XscnPreviewWorld.AddCamera`, `XscnPreviewBoxes`, `XscnPreviewCamera`), and a scene with a camera keeps its own view, current or not. The added camera looks from 22.5 degrees above and 22.5 degrees to the side, with a field of view of 50.

It fits the whole scene, as far as its objects count (below), except that with one very distant object it fits the main group, the distant one may fall out of the picture, and the reply says so.

What counts is each visible `GeometryInstance3D` of the preview's own viewport and each `GridMap` (one object), with nothing below a nested viewport or window, and no box that is not finite or has no size (`XscnPreviewBoxes.Of`). The main group is the boxes whose nearest point is within max(10 m, 10 times the median distance) of the component-wise median centre, so a wide ground under a few props belongs to it.

Which box an object counts by, and what is a backdrop, are the orchestrator's rulings; the angle, the field of view and the main group are the owner's. Each object counts by where it is drawn, which its own stored box does not always tell. An object counts by its own box, with these exceptions.

Of a CSG tree only the root counts, whose box is the combined result. An `ArrayMesh` with a `CustomAabb` counts by that. A mesh drawn by bones counts where its bones draw it: each used bone box of its surfaces, moved by the pose the renderer holds (so `SkeletonModifier3D` changes count) and by the mesh's own transform, the skin Godot makes itself included.

Under the dummy renderer, or before the renderer has the skeleton, the computed pose stands in. A surface no bone moves counts by its own box. Each mesh's surfaces are read once per walk, since the read brings the whole surface back from the GPU.

Particles count only when nothing else in the scene does, since they spread wide and thin around what they decorate: a torch is framed as the torch, not as its flame's 8 m box. They count only while emitting with a mesh to draw, by their `VisibilityAabb`.

CPU particles without one count by the emission shape grown by how far the fastest flies (its speed times its lifetime, or where damping with no curve stops it), at least the 8 m box GPU particles start with; gravity is left out, since over a long lifetime it alone would reach far below what the scene shows.

A backdrop, such as a terrain or a sky dome, is a box whose longest side is over 500 m and over 20 times the longest side of the rest, and which covers the rest's middle seen from above, however far below the objects it lies. It is neither fitted to nor counted in `outsideView`, since fitting it would make a prop on a 4 km terrain a dot; the far plane reaches past it. A smaller ground is fitted whole.

The camera's distance is the smallest at which all eight corners of the group's box are inside the view for the picture's own size, times 1.1, and its near and far planes follow that distance, the far plane also reaching past every backdrop.

The reply's `outsideView` is the number of counted objects left out of the main group, backdrops excepted, though one may still be visible; it is absent when 0 and when the scene has its own camera. A camera decision that fails logs a warning and the render goes on.

Godot facts (4.7.2): the first camera to enter a viewport becomes its current one (`Camera3D::_notification`, `scene/3d/camera_3d.cpp`), so a viewport with no current camera has none. CSG, `GridMap`, `Label3D` and `Sprite3D` settle their boxes in deferred calls, so the camera is added a frame after the scene enters the tree (`XscnPreviewServer.AskDraw`).

Godot simulates a `GPUParticles3D` only once something has asked for it, before the viewports draw, and its fallback for new particles runs only on the frame's first 3D draw, which the editor's own 3D view can take. So the preview asks for each one's simulation before its single draw (`XscnPreviewWorld.RequestParticles`); without that, 3D particles are missing while the editor shows its 3D screen.

**Scripts.** Scripts are stripped from the previewed scene, with the exported property values kept where the node class has them, unless the request asks for scripts and the project setting allows it; the default is off.

Stripping (`XscnPreviewScene.WithoutScripts`, on the converted text before the load) removes every `script` property that names a script (an explicit `Script="{x:Null}"` stays), every Script-class sub_resource and ext_resource (built-in scripts included) and anything a removed `script` pointed to, and sets every reference to a removed resource to null; apart from the playback, translation, editor reach and NodePaths below, every other property stays, which is how the exported values survive.

The owner's rulings: with scripts off every connection is dropped, and playback is stopped rather than the scene refused. Either would call a method or write a property of the preview's nodes, which can load a script (`Node::_duplicate`, `scene/main/node.cpp`). This covers the main scene, instances and each built-in scene's `_bundled`.

An `AnimationPlayer` or `AnimationTree` is written `active = false` and loses `current_animation`, `autoplay`, `playback_active` and `playback/play`, so the scene shows as its nodes are saved.
A node that is an instance, or names no class, loses those properties too, keeping an `active` or `playback_active` only when it is false (`XscnPreviewScene.PlaybackOf` and `Keeps`).

**Translation.** With scripts off, no RichTextLabel of a preview translates: a project translation can hold a BBCode `[img]` path, which loads a project resource, script included. RichTextLabel is the only Godot class that turns translated text into a load (`append_text`, `scene/gui/rich_text_label.cpp`). So a preview shows translation keys, not translated text. Three layers hold this:

- The strip writes `auto_translate_mode` Disabled as the first property of every node that may be a RichTextLabel, in the text and in every `_bundled`, and drops that node's own writes of it and of the old `auto_translate`. A node whose class another scene decides keeps only Disabled; any other node keeps its mode, which can change its picture (4.8's SpinBox reads it for its number format). It is needed because TileMapLayer builds scene tiles later, outside the tree.
- The main translation domain is off while the scene is built, since a node outside the tree translates there (`XscnPreviewScene.WithoutMainTranslations`).
- The preview viewport has a private, empty translation domain, with scripts on or off (`XscnPreviewServer.Begin`), so the shown scene does not inherit the editor's.

**Plural formats.** Godot 4.8's SpinBox passes its `plural_format` to `tr_n` (`SpinBox::_get_text`, `scene/gui/spin_box.cpp`), which evaluates a translation's plural rule as an `Expression`, and an Expression can load a script. So the strip drops `plural_format` from every node that may be a SpinBox, one whose class another scene decides included (`XscnPreviewScene.KeepsTranslation`). Such a preview shows the singular text for every value, which is accepted.

An accepted case: a TextMesh, being a resource, still has its text looked up in the project's translations when the editor's View > Preview Translation is on. Nothing is loaded from it.

**Scene tiles.** A TileSet keeps a scene whose first node has a CanvasItem class even when Godot builds nothing from it, and a tile map in a tree then reads the node it did not get, which ends the process (`TileMapLayer::_scenes_update_cell`). No text rule covers every such scene, so before a preview's root enters a tree the scene of each scene tile that a cell uses is instantiated once and freed (`XscnPreviewTiles`), with scripts off or on. A broken tile that no cell uses refuses nothing, as Godot does not build it; a script that places one at run time still ends a preview with scripts allowed.

One that builds nothing refuses the preview. After a refusal, and when a preview that may hold the project's files is freed (Freed previews, below), the addon lets go of the values its own loader returned (`XscnLoading.LetGo`) and collects garbage until Godot's object count stops falling, so a tile scene changed on disk is not read from Godot's cache.

It does not dispose the resources' C# wrappers, since a project's own code can hold the same ones. An ordinary open is left to Godot, which ends on the same scene without the addon.

**Freed previews.** When the server frees a preview, the addon lets go of the project files Godot still has cached because of it, so the next preview shows an edit made on disk to a shader, a shader include, a `.tres` or an instanced `.xscn` (`PreviewScene.HoldsFiles`, `XscnPreviewTiles.Release`). Two cases stay old: a shader or include whose scene is open in the editor, until Godot has the focus (GXAML-374), and an imported file, until Godot imports it again.

Orchestrator decisions, open to the owner:

- A release costs about 20 ms, more in an editor with many live C# objects, so only a preview that may hold such a file pays it: one whose build read a TileSet, or whose document refers to a file that is no scene, no script and has no `.import` file beside it, has a Shader sub-resource, or refers to a scene while scripts are kept or with the scene used as a value.
- A plain scene, one that only instances scenes with scripts off, and one whose only files are imported ones other than scenes pay nothing.
- The values the addon's loader returned are disposed before the collection (`XscnLoading.LetGo`). Left to the deferred call, a frame later, they kept the instanced `.xscn` of a refused preview.

**First node's owner.** Godot looks up an owner on a scene's first node through a root that does not exist yet and ends the process, so no text the core writes gives that node one (`TscnNodeHeader`). A `.tscn` that Godot reads from disk itself, with scripts allowed or on an ordinary open, is outside this.

**Editor reach.** With scripts off, no property of a previewed document acts on the editor around the picture: the strip drops it or writes a safe value, in the text and in every `_bundled` (`XscnPreviewReach`).

A property goes by its name alone where no core class but the one meant has that name, so an override whose class the text does not give loses it too:

- `resource_path`, from every resource: it registers the resource under a project path (`Resource::set_path`, `core/io/resource.cpp`), and the editor's next scene save writes it over the project's file (`_save_external_resources`, `editor/editor_node.cpp`).
- `force_native`, `use_native_dialog`, `prefer_native_menu`, `prefer_global_menu` and `system_menu_id` (which binds a popup to one of the editor's own menus on macOS): no popup, file dialog or menu goes native or global. The menu setters bind outside the tree as they are set (`scene/gui/popup_menu.cpp`, `scene/gui/menu_bar.cpp`), so the write itself is removed.
- `exclusive`: an exclusive window blocks its parent's input (`scene/main/window.cpp`).
- `world_scale`, `camera_is_active` (from resources too) and `params/*`: the XR server's scale, a camera and the shader globals (ShaderGlobalsOverride).
- `playing`: a player does not start.
- `_spawnable_scenes` and `_spawnable_scene_count` (MultiplayerSpawner): in the editor the list's setter asks `ResourceLoader::exists` about each path, which parses the path's `.remap`, and the getter of `scenes/N` asks for the path's uid, for which the importer parses its `.import`.

  A `Resource()` value in either loads (`modules/multiplayer/multiplayer_spawner.cpp`). With both dropped the list stays empty, so `scenes/N` stays as written.
- `current_dir`, `current_path` and `root_subfolder` (FileDialog): each goes to the folder as it is set, a network share included, and `current_path` expands `%VAR%` and `~` first (`scene/gui/file_dialog.cpp`), so no test of the text answers for it. The cost: a FileDialog shows its default folder.
- `scene_file_path`, which every node has: `Node::duplicate` loads it (`scene/main/node.cpp`).
- `preview_params/*`, from every resource: a VisualShader hands that text to `str_to_var` when Godot runs as the editor (`modules/visual_shader/visual_shader.cpp`, `_set`), and a `Resource(...)` in it loads a project script. They are the shader editor's own preview values, so no picture changes.

A name that other classes use harmlessly goes by class, from a node that names a class which is or may be the one meant: `autoplay` on the stream players (`AudioStreamPlayer`, `AudioStreamPlayer2D`, `AudioStreamPlayer3D`, `VideoStreamPlayer`), so a typed AnimatedSprite2D or AnimatedSprite3D keeps its own, and `visible` on a StatusIndicator. An override that names no class loses `autoplay` by the playback rule above.

Some classes are also written a safe value after their own properties, since a default, or the dropped write, would not do: a Window `exclusive = false` (AcceptDialog is exclusive by default), a StatusIndicator `visible = false`, so it shows no tray icon, a MenuBar `prefer_global_menu = false`, and an XRCamera3D `process_mode` Inherit (see Nothing processes).

A node that overrides an instanced StatusIndicator's `visible` does not say its class, so every StatusIndicator of the built tree is hidden before the tree is shown. Accepted limit: a scene tile, built later, can still show a tray icon by overriding an instanced StatusIndicator.

In a sandboxed editor (Flatpak, the macOS sandbox) a visible FileDialog is the system's own whatever the text says (`scene/gui/file_dialog.cpp`), so there `visible` also goes from a node that is or may be a FileDialog. Accepted limits: an override that shows an instanced FileDialog without naming its class still opens it there, and a dialog can be drawn behind a parent window that is always on top, since Godot lifts only an exclusive child over one.

**Nothing processes.** With scripts off, the strip drops `process_mode` from every node, in the text, in `node_paths` and in each `_bundled`, since a node's own mode outranks its disabled parent's (`Node::_can_process` reads it first, `scene/main/node.cpp`); a resource's `process_mode`, such as a `Sky`'s, stays. Godot 4.8 builds an XRCamera3D with mode Always (`scene/3d/xr/xr_nodes.cpp`), which its Inherit children follow, so the strip writes Inherit on it.

The preview's `SubViewport` is also Disabled, so no node of the previewed document processes and a node the strip misses still does nothing. With scripts allowed it stays Inherit, since an allowed script may draw in `_process`. The mode is set before the scene is added; setting it later was not measured.

A disabled viewport takes two things from the picture, which the preview gives back before its draw. Godot zeroes the speed scale of a GPU particle node that cannot process, so `XscnPreviewWorld.RequestParticles` writes it back and has a 2D one drawn again so it is simulated. A Skeleton2D runs its modification stack only while it processes, so `XscnPreviewWorld.PoseSkeletons` runs it once.

Measured in the editor on 4.7.2 and 4.8.0 with the viewport Disabled: scene tiles, BBCode text, containers, windows, buttons and AnimatedSprite2D draw the same bytes, 2D and CPU particles can be drawn about one step earlier, and the BBCode wave, rainbow and shake effects are drawn at time 0.

**NodePaths.** With scripts off, a NodePath that is absolute, or that climbs too far, is emptied and the preview still draws (`XscnPreviewPaths`, over the core's `GodotNodePathScope` and `GodotNodePathNames`). Otherwise a RemoteTransform2D or a bone attachment can move nodes of the scene the user has open, and a ViewportTexture can show the editor. With scripts allowed nothing changes.

Orchestrator decisions, open to the owner:

- A scene file's root may not climb at all, and every other node may climb one level, in text and in a `_bundled` alike: a node that is not its file's root is at least one level below the preview's root, wherever it ends up.
- Where the text does not give the starting node (a sub-resource, a `[resource]`, an animation track, Polygon2D's `bones`, `root_motion_track`), the path is judged as the root's own.
- The walk takes the path's names as written, since Godot visits `A` in `A/..` (`Node::get_node_or_null`, `scene/main/node.cpp`).
- A NodePath counts on any property. A String counts on a property Godot reads as a path, and a StringName only in GraphEdit's `connections`. A dictionary entry whose key holds such a path is dropped.
- A property that `node_paths` names, or that a `_bundled` flags as a node's path, stays: Godot looks its node up while the built root has no parent.
- A `_bundled` variant is shared between nodes, so an emptied value is a new variant, judged once for the root and once for the other nodes.

Rejected: judging each path from the exact depth the text gives its node. A hostile file can rename or move a node after that depth is judged, and the path then climbs higher than it was judged to:

- An override whose parent has vanished is put under the root as `{old parent}#{name}`, and it renames the root's child of its name (`SceneState::instantiate`, `scene/resources/packed_scene.cpp`).
- The `name` property renames a node a later parent path leads through.
- TileMap's `layer_{n}/name` renames its internal child (`TileMap::set_layer_name`, `modules/tilemap/tile_map.cpp`).
- PopupMenu's Godot 3 property `items` moves submenus up the tree (`PopupMenu::_set`, `scene/gui/popup_menu.cpp`).

The cost: an honest path that climbs two or more levels is emptied in the picture. A RemoteTransform's or a bone attachment's effect usually shows all the same, since the editor saved the transform it set; a mesh whose skeleton is two levels up is drawn unposed.

What the rule needs beside it:

- `items` is dropped from a node that may be a PopupMenu, one that names no class included, and from a node that has an instance, whose class Godot takes over the one named. A path Godot made before the move would climb too far afterwards. The cost: a Godot 3 menu shows no items.
- `anim_player` is dropped from every node, and only AnimationTree has it: a tree with one sets its `root_node` to a path made with unique names (`AnimationTree::_setup_animation_player`, `scene/animation/animation_tree.cpp`), which a document can lead above the preview. A preview's animation is inactive, so no picture changes.
- An override loses `unique_id`: Godot looks a node it does not find by name up by that id, from the nearest instance or the root (`_find_node_by_id`, `packed_scene.cpp`), so it can land on the file's root. The cost: an override whose target was renamed or moved in its own scene is missing from the preview.
- A node name that a path reads as something else (empty, `.`, `..`, a leading `%`, or holding `/` or `:`) is refused with GXC0121, in text and in a `_bundled`: Godot puts names unchecked into paths it makes itself (`BoneAttachment3D::_update_external_skeleton_cache`, `scene/3d/bone_attachment_3d.cpp`). The editor saves no such name.
- A file root's empty name is allowed, since `PackedScene.pack` with `ResourceSaver.save` writes one for a root that was never named, and nothing makes a path through it.

**Text that names a file.** A shader's code makes Godot load each file it `#include`s, and BBCode each file an `[img]`, `[font]` or `[dropcap]` names, as the property is set, so a script among them runs. A shader file (`.gdshader` or `.gdshaderinc`) does the same with its own includes, however the document names it.

The owner's ruling: with scripts off, the preview refuses a shader include or a BBCode path that names a file that could run code, with GXC0121 naming the path. Another: this release closes both with the judge of the text alone, and the guard over Godot's loads comes after it. Allowing scripts lifts the refusal. `XscnPreviewStrings` judges, called by `XscnPreviewInstances.Judged` for the document and each scene and text resource file it copies, before anything is stripped.

`XscnPreviewStrings.Verdicts` also judges each file an ext_resource or a `Resource()` value keeps, and `XscnPreviewShaderFiles` reads each shader file they or a text reach, so its includes are judged in turn.

The judge is proved against the paths Godot asks for, on 4.7.2 and 4.8: headless checks put a loader that only takes notes in front of the others, and each path noted during a scripts-off preview is one the judge lets load as it is on disk, the load route's own texts and the load guard's canary aside.

The note-taking loader stands in front of the guard's, so a path the judge missed is noted before the guard answers it. What the headless run and Godot's cache leave unseen is listed in the plan ([`plans/preview-scripts-off-guard.md`](plans/preview-scripts-off-guard.md), "The proof against Godot's loads").

The Godot facts it rests on:

- An include's path is simplified, joined to the including file's folder when it is relative, and loaded with no type hint (`process_include`, `servers/rendering/shader_preprocessor.cpp`). BBCode tags load as `RichTextLabel` parses its text (`scene/gui/rich_text_label.cpp`).
- A relative include starts in the addon's temp folder for a sub-resource's shader, in `res://` for a `[resource]`'s, and in the document's folder for a shader set again after the load, as measured on 4.7.2 and 4.8.0. The text loader gives a sub-resource the path `<file>::<id>` before it sets its code (`scene/resources/resource_format_text.cpp`), so an id could choose the folder.
- Godot loads an include before it looks at how deep the include is (`servers/rendering/shader_preprocessor.cpp`), so its depth limit bounds no load. An include that fails to preprocess drops the files it included (`ShaderInclude::set_code`, `scene/resources/shader_include.cpp`), so its includer loads them again, and each link of a failing chain doubles the work.
- A shader file's text is decoded by `String::append_utf8` (`core/string/ustring.cpp`), which drops one leading byte order mark and ends the text at a 0 byte.
- Godot simplifies a path before it loads it (`ResourceLoader::_validate_local_path`, `core/io/resource_loader.cpp`). A `uid://` text it reads no id in it loads as a path, simplified and read as a uid again, so it can reach another file or a `.remap` in the working directory.
- `ResourceLoader::exists`, which an include calls first, makes a uid nothing registers an empty path and reads a `.remap` sidecar of that.
- Godot picks a loader by `String::nocasecmp_to`, whose table folds some letters outside ASCII to ASCII ones, U+017F to S and U+0131 to I (`core/string/ucaps.h`).
- `ProjectSettings::localize_path` calls itself once per segment of a path and simplifies the whole path each time.
- On Windows Godot puts `\\?\` before an absolute path with no drive (`FileAccessWindows::fix_path`, `drivers/windows/file_access_windows.cpp`), so a first part such as `UNC` or `pipe` opens a share or a pipe.

Orchestrator decisions, open to the owner:

- Every property value at any depth, every property name and every node name is read by both finders, whatever the class, the property or `bbcode_enabled`. The ids, uids and paths of resource references are judged as references, not as text.
- A path is judged in the form Godot loads: simplified, then a registered uid's file. A document whose ext_resource or `Resource()` value names a `uid://` path Godot reads no id in is refused whole; a uid beside a path is left to the path.
- In text and in a shader file's includes, a `uid://` Godot reads no id in is refused, and a uid nothing registers or an empty BBCode path is judged as `res://`, which is safe unless a `.remap` or `.import` sidecar stands for it.
- On `text`, `bbcode_text` and `code`, on any class and in each node of a `_bundled`, a value Godot would join or print into text is refused: a container, a NodePath, a resource reference. A resource's text starts with its `resource_name`, so no single string shows what results. Strings, null and fixed-size values stay.
- A relative include is judged against those folders and no others, which is complete only because a sub-resource id holding `/`, `\` or `:` is refused, on every document judged. Godot writes no such id.
- Every file Godot may load for a path (each translation target, the path, and each one's `.remap` target) is judged by itself, since no stripped copy stands in for a file a text names. A path with `::` is judged as the file before it too.
- A relative include of a shader file is judged against the folder of the file opened and the folder of the path asked for, which differ once a remap is involved. An include of a `.gdshader` is followed like one of a `.gdshaderinc`.
- A shader file that includes itself, straight or through others, is refused, since Godot never compiles one. So is one that is not plain UTF-8 text or holds a 0 byte, one with an `.import` sidecar, and an import target with a shader extension, since Godot imports none.
- A path is safe when it names nothing: no file, `.import` or `.remap` for any of those. A network or pipe path, or a file that could run code, is refused wherever an include leads to it.
- A kept file is safe, a shader file only when all its includes reach is safe too, and a text resource only as Text resources a string names accepts it. A script, a scene and every kind the preview refuses elsewhere are refused.
- A network share or a pipe is refused by the path's text, before any call that could open it: `//`, `pipe:`, or an absolute path whose first part is a bare word. The addon's own temp folder, which can be `/tmp/…`, is exempt from the last. The path as written and the one Godot has already simplified are each checked as `fix_path` would open them: with `\` turned into `/`, absolute or not before it is simplified, since that can take out the `:/` that made it absolute. On Linux and macOS this counts an absolute path outside the temp folder as such a path, which is accepted.
- A path too long to check is refused: an absolute one, or one with a `.` or `..` segment, past a limit on its slashes, and a text past the finders' own limits. So is a path Godot's C# API would change: one starting with U+FEFF or U+FFFE, or holding U+0000 or a lone surrogate.

  An ext_resource, placeholder or `Resource()` path past 4,096 characters refuses the document before Godot is asked about it. A path a text or a shader file names is asked about whatever its length, up to 32,767 characters; a longer one names no file any system opens.
- One preview reads at most 256 shader files and text resources and 16,777,216 bytes of them, and asks about at most 65,536 distinct paths.
- The cost of a shader file is its bytes, plus 4,096, plus twice the costs of the files it includes. One past 67,108,864, or a preview whose loads pass it together, is refused. A file an ext_resource or a `Resource()` value names counts once, since Godot caches it; a text counts each place that holds it.
- These limits bound the judge and the reloading of an include graph.

**Hangs and crashes.** The owner's ruling on what a scripts-off preview promises: only that no project code runs. It also refuses the hangs and crashes that are simple to spot in the text: a ring in a visual shader's connections, a negative blend mode, runaway macros. Other hostile files can still hang or crash the editor, and no separate Godot process contains them.

Each refusal is GXC0121 in the document and each stripped copy, and ends with the hint to turn on `allow_scripts`, which lifts it. The Godot facts are read from source:

- Godot writes a visual shader's code by calling itself for each node wired to a node (`VisualShader::_write_node`, and `ShaderGraph`'s in 4.8), so a ring overflows the stack. A ring in the connections of one function of a `VisualShader`, or of a group, is refused, a node wired to itself included, and so is a `connections` value that is not a packed int array.
- `VisualShader::_update_shader` tests a mode only against the end of its option list, after the value is cut to 32 bits, so a negative one reads before the list. A `modes/*` or `stencil_modes/*` value that is not a whole number from 0 to 2147483647 is refused.
- Before 4.8, Godot's SVG reader can read through a null pointer on a style that holds `src` (`xmlParseW3CAttribute`, `thirdparty/thorvg/src/loaders/svg/tvgXmlParser.cpp`). There a drawing whose text holds `src` anywhere is refused, a `DPITexture`'s `_source` and an `.image` file alike.
- Godot expands a line's macros in up to 51 passes with no bound on the line's length (`ShaderPreprocessor::expand_macros`), so a macro that writes its argument twice can double the line at each step. The core's `GodotShaderMacros` ports that expansion and runs it with limits.

  It refuses a line that grows by more than 65,536 characters, or a preview whose expansion has copied and searched more than 16,000,000. It runs only when some define can multiply: one that writes a parameter twice, takes more than one, or holds `##`.

  `XscnPreviewMacros` collects the texts: a file is judged with everything it includes, since they share their defines, and a document's strings count as one text.

Orchestrator decisions, open to the owner:

- Conditions and `#undef` are not read, so a define in a branch Godot skips counts too. Defines of one name are judged as one: with the same parameters every body is joined, with others only the body that repeats its parameters most is kept.
- Accepted limits: a hostile file can still hide a doubling macro behind a second body of the same name, and a visual shader and a group kept in another file are judged apart.

**Text resources a string names.** A `.tres` or `.xres` that a text, a shader file or another named resource names is loaded from the disk as it is, with no stripped copy. It previews when that load can do no harm, and is refused with GXC0121 in every other case (`XscnPreviewStrings.NamedResources`, in `XscnPreviewNamedResources.cs`).

The Godot facts, read from source:

- Godot loads such a file unstripped, and parses a `.tres`'s raw bytes and raw paths itself (`scene/resources/resource_format_text.cpp`, `core/variant/variant_parser.cpp`). `String::append_utf8` drops a byte order mark at the start of a path.
- In the editor, for a uid nothing registers, the text loader asks `ResourceLoader::get_resource_uid` about the raw path, which reads that file, or its `.import`, and not the one beside the resource.

Orchestrator decisions, open to the owner:

- A `.tres` must be byte for byte what `TscnWriter` writes of what `TscnReader` reads from it, plain UTF-8 with no byte order mark, so no difference between Godot's parser and ours can matter. The one exception is the `load_steps` Godot 4.0 to 4.5 wrote in the header; nearly every `.tres` Godot 4 saved passes. The cost: a hand-written one is refused, a comment or CRLF line ends included.
- A `.tres` is refused unless each ext_resource path is a whole `res://` path that `simplify_path` leaves as it is. The cost: one saved with relative paths is refused. A `.xres` has no byte or path rule, since its paths are made whole before the addon writes the text Godot reads.
- The document is judged as a previewed one is, and the strip must change nothing of it, so a script, a PackedScene, a dropped property or an emptied NodePath refuses it. Each file it references is judged as a path a text names is. The cost: a harmless value the strip would drop or rewrite refuses the file.
- A resource that leads back to itself, straight or through the files it names, is refused, and so are more than 32 text resources inside each other, those judged earlier in the same preview counted.
- Text resources share the shader files' limits on files and bytes. One costs its bytes, plus 4,096, plus the cost of the texts in it, plus the cost of each file it references, once; only the document that names it spends that, at twice the cost, as for a shader file. The cost: a large graph of named resources is refused.
- A text resource with another extension, one loaded in another path's place by a remap or a translation, one with an `.import` or `.remap` beside it, and a named scene stay refused. So is a resource that references a missing file no Godot loader claims, such as a picture never imported.

**Files a property opens.** Godot opens some files itself, not through a loader, as a resource's property is set or as what it holds is drawn. `XscnPreviewStrings` judges those properties too (`OpenedRefusals`, in `XscnPreviewOpenedFiles.cs`), in the document and each stripped copy. The strip drops the node properties that open a file or a folder (Editor reach, above).

The facts about SVG and about fonts that may hold SVG glyphs were measured by a run on 4.7.2 and 4.8:

- Godot's SVG reader opens the file an `image` element names, a network share included, as a `DPITexture`'s `_source` is drawn. No drawing without the word `image` opened a file.
- A glyph of a font's SVG table goes to the same reader as the text is shaped. WOFF and WOFF2 compress the table's name away, a Mac resource file holds a font at an offset inside it, and a Type 42 font holds its tables as hex after `/sfnts`.

The rest is read from source:

- `CompressedTexture2D` and its kin open `load_path` (`scene/resources/compressed_texture.cpp`, 4.8 `streamed_texture.cpp`), and `VideoStreamTheora` opens `file` (`modules/theora/video_stream_theora.cpp`). `FileAccess::fix_path` (`core/io/file_access.cpp`) opens the file a `uid://` is registered to.
- `FontFile::_set` (`scene/resources/font.cpp`) still reads the file that `font_path`, the name of Godot 3's font, gives it.
- A setter given a value of another type gets it turned into text (`VariantCasterAndValidate::cast`, `core/variant/binder_common.h`).

Orchestrator decisions, open to the owner:

- A class "may be" the one with the property when the preview cannot say it is not, since Godot maps old class names to new ones.
- `load_path` and `file`: a network or pipe path is refused, and so is a text too long to check; a local path stays, and an empty one. What a `uid://` resolves to is judged again.
- `_source` that holds `image` in any letter case is refused, whatever else it holds.
- `data` of a font that holds `SVG `, `wOFF`, `wOF2` or `/sfnts` at any offset is refused, and so is `data` that is neither a packed byte array nor null.
- `font_path` is refused unless null or empty, since the bytes of the file it names are not judged.
- `load_path`, `file` and `_source` take only plain text, as `text` and `code` do.

The costs: an SVG drawing with an embedded picture or the word `image` anywhere in it is refused, and so is a font kept inside the document that has SVG glyphs or is WOFF or WOFF2. A font that names its file by `font_path` is refused too.

**Visual shaders.** Godot joins the strings of a visual shader into one code, replaces port names, writes quotes round enum names, and only then strips comments and loads what the code includes. So every string of a `VisualShader`, a `VisualShaderGroup`, a `ShaderGraph` and their nodes is also held to a form that keeps it in its place in the code (`XscnPreviewVisualShaders`, over `GodotVisualShaderStrings`), in the document and each stripped copy.

The rule is [`plans/preview-scripts-off-guard.md`](plans/preview-scripts-off-guard.md), "Invariants and sites".

Read from Godot's source (`modules/visual_shader/`), not run:

- `VisualShader::_set` and `ShaderGraph::_set` read more spellings of a `nodes/` name than Godot writes (an unknown function as `vertex`, the digits of an id, anything after the key), so two names could reach one node and hide a port. Only the written form is accepted.
- Godot 4.7.2 casts the node to the class that has `size`, the ports or `expression` without a check, so one set where no such node was placed crashes the editor or writes over another object.
- `VisualShaderNodeParameter::_set` still takes `uniform_name`, the Godot 3 name of `parameter_name`, so both are judged alike.

Orchestrator decisions, open to the owner:

- A `VisualShader`'s own `code` is left out of the rule, since Godot preprocesses it alone and every text is read anyway; older files hold quoted enum hints there. `preview_params/` values are left out too: the strip drops them, and Godot saves a texture there as quoted text.
- A group's include is a whole path with no `.` or `..` part, since the shader that uses the group decides where a relative one starts and may be in another file.
- A node's `size`, ports and `expression` are accepted only after its `node` is set to a sub-resource of a class that has them, so a node kept in a file of its own has none accepted. Before Godot 4.8 the ids 0 and 1 have none either, since its `add_node` takes no id below 2; 4.8 numbers a user's nodes from 1.
- A sub-resource that a `script` property names is no node of a visual shader, since the strip removes it and would leave the place empty.
- `resource_local_to_scene` is dropped from visual shaders, groups and their nodes: Godot 4.7.2 merges two such shaders, of an instanced scene and of the one that instances it, so one's keys would land on the other's nodes. The cost: instances in a previewed scene share the shader.

**The load guard.** `XscnPreviewGuard` puts a resource loader in front of Godot's own while a scope is open, and answers each path the opening thread loads that is not known to be safe with a stand-in, which refuses the build. `XscnPreviewScene.LoadStripped` opens the scope around the build of a scripts-off preview the judge accepted; a preview with scripts allowed is not guarded.

A refused build gives one `GXC0121` error at the document's path, which wins over a scene tile's refusal; its root is freed and the files it read are let go of. Every preview server waits while a scope is open (`XscnPreviewServer.Step`).

The plugin takes the loader out before an assembly reload and when it leaves the tree (`XscnEditorPlugin`); turning the preview server's setting off leaves it.

The path rules and the stand-in are in [`plans/preview-scripts-off-guard.md`](plans/preview-scripts-off-guard.md), "The guard". The Godot facts it rests on:

- `ResourceLoader::_load` asks the loaders in order, and one that returns nothing hands the path to the next (`core/io/resource_loader.cpp`), so a guard cannot veto a load and answers it with an object.
- A new loader goes to the front only when asked to, and one already registered is added again (`ResourceLoader::add_resource_format_loader`). The editor drops every scripted loader on a script class update (The addon registers from C#, above), so each scope proves by a canary at both ends of the build that the guard is asked.

Residual risk: another plugin's loader registered in front of the guard answers what it recognizes before the guard is asked. The canary is a `.tres`, so it shows a loader that takes a `.tres`, and not one in front that claims only other files.

The allowing setting is `godot_xaml/preview_server/allow_scripts`. The plugin registers it and `godot_xaml/preview_server/enabled` as bools that are off, and a project that sets neither saves neither. `enabled` shows in Project Settings without Advanced Settings; `allow_scripts`, which lets a preview run project code, shows only under Advanced Settings or a search.

With scripts off, the strip covers the text's own scripts, every scene and text resource file the text or its files reference at any depth, and the script types of typed containers, and leaves no connection, no animation that plays, no translating RichTextLabel and no NodePath that leaves its scene. A file a text names is judged, not stripped (Text that names a file, above).

A socket that hands text to an in-editor instantiate would otherwise run any `[Tool]` script class of the project, with the text choosing which and with which properties (a C# class without `[Tool]` is a placeholder in the editor; `modules/mono/csharp_script.h`, `is_tool`).

Every ext_resource, in the text and in each stripped copy, is classified by the file it resolves to, not by its type, which is the converter's guess (`XscnPreviewReferences`). The file is the one a registered uid names (the text sets uids through `x:Uids`), else the path, a `uid://` path resolved, in the simplified form Godot loads. Extensions compare in any letter case, as Godot picks a loader.

- A script: an extension only a script loader claims (a fixed table: `gd` and `gdc` for GDScript's loader, `cs` for the C# loader; `ResourceLoader.get_recognized_extensions_for_type` is never asked, since it runs `_get_recognized_extensions` of every registered loader, a project's included), or a file whose class, from the editor's filesystem, is a `Script`. It is removed and every reference to it made null, as a `Script`-typed ext_resource always is.
- A text scene (`tscn`, `xscn`): loaded from a stripped copy.
- A binary scene: a `scn`, or a `res` whose class (the editor's, else the binary header's type string, read as `ResourceLoaderBinary::recognize` does) is a `PackedScene`. It cannot be stripped: no root, and error GXC0121 "a binary scene cannot be previewed with scripts off".

  A `res` whose header cannot be read (compressed, truncated, no `RSRC` magic) fails too, with "the binary resource's class cannot be read, so it may hold a scene"; a `res` that does not exist is kept, for Godot to report as missing.
- An imported scene: an extension a scene importer claims (`glb`, `gltf`, `fbx`, `blend`, `dae`, `obj`), or a file whose editor class is a `PackedScene` beside a `.import` sidecar. It is refused for now, with GXC0121 "an imported scene cannot be previewed with scripts off; allow scripts to preview it"; the owner's ruling is to accept clean ones later.
- Another file whose class is a `PackedScene`, or one declared a `PackedScene` that would otherwise be kept: GXC0121 "<path> is not a text scene".
- A text resource (`tres`, `xres`): loaded from a stripped copy, like a text scene. One whose header type is a Script class counts as a script: no copy is made and the reference becomes null, and an ext_resource declared as a Script class is never copied.
- A binary resource that is not a scene (`res`): refused with GXC0121 "<path> is a binary resource, which the preview cannot strip of scripts; save it as .tres or turn on godot_xaml/preview_server/allow_scripts".

  The owner's ruling: "With scripts off, a project-authored binary resource the previewed text reaches … is refused with GXC0121 naming the file … Turning on `godot_xaml/preview_server/allow_scripts` previews it. Imported assets are unaffected." An imported binary resource under `res://.godot/imported/` is the exception the ruling names; one anywhere else is a project binary resource.
- A `.gdextension` file: refused as a native library.
- An extension none of Godot's own loaders claims, missing file or not: refused, since a loader a script registers by itself may claim it (a project that declares a loader class is refused whole, below). Godot's own loaders are the text and binary resource loaders, the importer through a `.import` sidecar and the addon's `.xscn` and `.xres` loaders. Such a file is called own-claimed. `.stex` is one only on Godot 4.8 or newer, by the running engine's version, since 4.7 has no loader for it.

  An extension holding a character outside ASCII is unclaimed, since Godot can fold it to one a loader claims.
- A `.image` file that starts with `GDIM`: judged by the image format its header names (below).
- Anything else is kept. A kept shader file's includes are judged too (Text that names a file, above).

A network or pipe path (Text that names a file, above) is refused by its text before the disk is asked about it, wherever a document or a project file names it: an ext_resource, a `Resource()` value, a `.remap` or translation target, a `.import` target. A script on a share is refused too, not removed (orchestrator decisions, open to the owner).

The conversion of `.xscn` text, which runs before the preview judges anything, does not read a scene, shader or mesh by such a path (`GodotSceneFiles`). This holds in any load, not only a preview's, at the cost of the order of an instance's properties.

The order of classification for a file is: a network or pipe path; the extension fast path (script, scene, `.gdextension`); remaps; the `.import` sidecar; the content head, or a `.image` file's header; then the editor's class and the declared type, which only add refusals.

Godot's `.image` loader reads `GDIM` and a format name, and gives the rest to the image loader of that name, in any letter case (`core/io/image_resource_format.cpp`). The SVG one opens the file an `image` element names (Files a property opens, above).

So a bitmap format (png, jpg, jpeg, webp, tga, bmp, hdr, exr) is kept; an SVG drawing is refused when it holds `image` in any letter case, when before 4.8 it holds `src` (Hangs and crashes, above), or when the file is longer than 16,777,216 bytes; and any other format, or a name the file is too short to hold, is refused. A file that does not start with `GDIM` loads nothing and stays kept (orchestrator decisions, open to the owner).

The content head is the first bytes: `RSRC` or `RSCC` magic means a binary resource whatever the extension, and a text file whose first tag is `[gd_scene` is a text scene even in a `.tres`. "Is it a Script, a PackedScene or a GDExtension" asks ClassDB first, then the bundled metadata; a type neither knows is refused.

A remapped reference is followed. Every file Godot could load in its place is classified: each locale target in `internationalization/locale/translation_remaps` plus the original as the fallback, or the `path` of a `<path>.remap` sidecar. The reference is refused, naming the unsafe target, only when one of them could carry a script.

With verbose output on, `ResourceLoader::_load` prints what `_path_remap` makes of the file it is given (`core/io/resource_loader.cpp`), so it follows that file's own translations and parses the `.remap` of each, where a `Resource()` value loads.

So a file loaded in a path's place, through a `.remap`, a translation or an importer, is refused when such a further `.remap` exists, whether or not verbose output is on (an orchestrator decision, the fact read from source).

An imported binary resource stays allowed only as a non-scene one that a `.import` sidecar names inside `res://.godot/imported/`. An importer's `.image` target is judged as any `.image` file is.

A `.import` with no plain `path` key can leave the importer with an empty path (`core/io/resource_importer.cpp`, read from source). The importer then loads what a file `.import` in the project's root names, and with verbose output on `_path_remap` parses the file `.remap` there.

So such a source is refused when the root has a `.import` or a `.remap`, and otherwise judged by its other targets, since a CSV translation's sidecar has no path (an orchestrator decision).

An import target with its own `.import` (a chain) is refused, as is one holding `..` or `\` and one with a shader extension; a target that is a scene becomes an imported scene (refused), a text resource is refused, and a binary resource anywhere but `res://.godot/imported/` is refused like a project binary resource. Another refusal of a target is reported as "<source> is imported to <target>: <the target's own refusal>".

An own-claimed file that also has a `.import` gets both views, the importer's and its own, and the more restrictive wins (refusal, then script, then text scene or resource, then kept; the importer's view on a tie). A `.import` beside an own-claimed file that names no type has its path targets classified. A file nothing of Godot's own claims, with a `.import`, gets the importer's view only, and is refused as unknown when the sidecar names no type.

A shader file with a `.import` is refused whatever the importer's view says.

Sidecars (`.import`, `.remap`) are read by a tokenizer that follows Godot's `get_token` and `parse_tag_assign_eof` (`core/variant/variant_parser.cpp`), never by ConfigFile. A number ends where Godot's ends, at a second `.` or `e`, since what follows starts the next key. Keys are built as Godot builds them (whitespace inside dropped, quoted keys, several assignments on a line, `[ remap]` the same as `[remap]`).

A `.remap` names a target only when its first assignment is `path`; an `.import` is read up to the first tag not named `remap`, or an empty key; `valid=false` is ignored, as Godot's loaders do.

A `Resource`, `ExtResource`, `SubResource` or `Object` identifier token anywhere outside a string or comment makes the sidecar unsafe, and so does a sidecar the tokenizer cannot read: an unterminated string or bracket, an unknown escape, `^"…"`, a 0 byte, a leading BOM, a `\u` or `\U` escape outside 0x01 to 0x7F, or U+FEFF or U+FFFD in a string, key or tag.

Every one of these refusals is GXC0121, its message naming the path and the reason and ending "; turn on godot_xaml/preview_server/allow_scripts to preview it". A failed importer or built-in load falling through to a project loader that no class registers (GXAML-203) and compressed imported fonts (GXAML-204) are booked, not handled.

A project that declares a global class whose native base is `ResourceFormatLoader` gets no preview with scripts off: Godot registers each such class as a resource loader (`ResourceLoader::add_custom_loaders` in `core/io/resource_loader.cpp`), and a built-in loader that fails on a file hands it on to them, which runs the class's script.

The preview is refused with GXC0121, one issue per class, located at its script path: "<class> is a ResourceFormatLoader class, which Godot registers as a loader that a failed load hands files to; turn on godot_xaml/preview_server/allow_scripts to preview it". Nothing else is read or classified.

The class list is read fresh for each preview from the class cache (`ProjectSettings.GetGlobalClassList`, which runs no script), and each class is walked to its native base through the script classes. Every such class counts, abstract or not, tool or not, and so does a class whose bases form a cycle, since the walk proves nothing about its base. The addon's own `XscnFormatLoader` and `XresFormatLoader` are exempt, only at their own script paths. An empty or missing cache refuses nothing.

Residual risk: the preview cannot refuse for a loader that a running script registers itself (`ResourceLoader.add_resource_format_loader`, which editor plugins commonly call), a loader class not yet in the class cache, or a GDExtension's native loader subclass, since none can be listed without running code.

Each text scene or resource is read from its file (an `.xscn` or `.xres` converted, a `.tscn` or `.tres` read), stripped the same way, written to the addon's temp folder and loaded from there, recursively and with cycles handled (`XscnPreviewInstances`); the copy's extension comes from the document read (`.tres` for a `gd_resource`, `.tscn` for a `gd_scene`), and its ext_resource's uid is dropped since a registered uid wins over the path. The copies are deleted once the load is done, so a referenced resource has the copy's `ResourcePath`. That covers an instance, an inherited root, an exported scene or resource property and a `metadata/` value alike, and a node's `instance=` value, which goes through the same path-value walk. Each resolved path is classified once per preview.

A `Resource("path")` value in an unconverted text (a referenced `.tscn` or `.tres`) is classified the same way: a script becomes null, a file proven inert is kept, and any other kind is refused with GXC0121 "<path> is referenced by a Resource() value, which the preview cannot redirect to a stripped copy", or with the kind's own refusal message. A `Resource("uid://…", path)` value is classified by both files. A tag field of a stripped copy that the model does not hold is dropped from every section.

An instance placeholder is previewed as a scene load. The editor disables placeholders (`EditorNode` calls `SceneState::set_disable_placeholders(true)`, `editor/editor_node.cpp`), so instantiating the preview loads each placeholder's scene (`scene/resources/packed_scene.cpp`, Godot 4.7.2).

With scripts off, a placeholder's path is resolved as Godot resolves it: `uid://` first, a path with no scheme as `res://` plus the path, an absolute path localized with `ProjectSettings.LocalizePath`, never against the including file. A `uid://` nothing registers stays as written with no issue, since Godot loads nothing for it. A path that opens a network share or a pipe is refused before the disk is asked about it, since a share can answer that it has no such file and then give Godot a scene.

The path is classified as a declared `PackedScene`, the hint Godot loads it with. A text scene is copied stripped and the placeholder points at the copy, in the previewed document and in every copied scene. A missing file that would be kept stays as written, and is judged as a kept ext_resource is, its `.remap` included; a missing `.tscn` is refused with the read failure, as a missing instance is; an existing file the classifier would keep is refused as another scene.

A placeholder whose path is a script is refused with GXC0121 "<path> is a script that an instance placeholder would load; turn on godot_xaml/preview_server/allow_scripts to preview it", and a text resource with "<path> is a text resource that an instance placeholder would load as a scene; turn on …".

A scene file that holds a script resource is refused too, and so is every kind the preview already refuses, with its existing message. Connections into a placeholder's children are dropped with every other connection.

**Classes.** The owner's ruling: a scripts-off preview refuses a scene that uses a native extension's class, naming the class, and one that holds a `CameraTexture`, whose constructor turns on the computer's cameras (`CameraServer::set_monitoring_feeds`, `scene/resources/camera_texture.cpp`).

Decided for the owner, and open to reversal: a node's class is an instantiable core-API class that is a Node and a resource's one that is a Resource, a built-in scene's nodes included; core API alone is not enough, since `ProjectSettings` and `AudioServer` are core and crash the editor as nodes. Every `Object(...)` value is refused. Godot saves one for metadata holding a plain object, so the message names the property and the class (a connection's bound value, the class).

Also decided for the owner: an old class name such as `Spatial` or `AnimationTreePlayer` is refused, though Godot maps it to its new class as it loads, and so is an editor-API node in a user's own tool scene (documented in the limitations page).

Each refusal is GXC0121, and a document refused for them is judged no further (`XscnPreviewClasses`). A Script-class sub_resource's class is not judged, since the strip removes it; its values are. Godot fact (4.7.2): `Object(GDScript, "script/source": …)` compiles and runs the script's `_static_init` (`GDScript::_set` calls `reload`), while `"source_code"` only stores the text (GXAML-191).

A built-in scene keeps its nodes in its `_bundled` value, and a node flagged there as an instance placeholder names its scene by a plain String among the `variants`, which the editor's instantiation loads as written, scripts included (`SceneState::set_bundled_scene` and the placeholder branch of `SceneState::instantiate`, `scene/resources/packed_scene.cpp`). The strip redirects references, and that String is not one.

The owner's ruling: with scripts off, a file is refused with GXC0121 when a `_bundled` of a PackedScene in it names an instance placeholder or cannot be read with certainty; other built-in scenes, such as one a TileSet's scenes collection holds, keep previewing (`XscnPreviewBundled`).

Every home is judged: a sub-resource and a resource file's root (an inline `Object(PackedScene, …)` is refused with every `Object(...)` value). Only the types Godot's saver writes are read, since Godot converts others by rules that could hide a placeholder. A scene's own `_bundled` would sit in its `[resource]` section, which the reader refuses before the preview sees it.

A `_bundled` cannot be read with certainty when its shape is not the saver's, or when an index, a count or a key Godot reads leads nowhere: a name, group, property, parent, owner, instance or `base_scene` reference outside its list, or a value that gives Godot no scene. An `instance` or a `base_scene` must name an ExtResource, so a built-in scene nested in another as a SubResource is refused. Both engines share this rule.

Godot answers some of these with an error and no scene (a property name or value, a group, a parent or owner past the node count), and reads the others without a check: a name, a type, an instance, `base_scene`, a parent or owner given as a path, or one that is not an earlier node (`SceneState::set_bundled_scene` and `SceneState::instantiate`, `scene/resources/packed_scene.cpp`). A value Godot answers only with an error is refused too, because TileMapLayer uses the instanced scene without a null check (`scene/2d/tile_map_layer.cpp`).

A `_bundled` is stripped before the strip nulls references to removed scripts, and the stripped document is judged once more, so one whose `instance` or `base_scene` named a removed script is refused, not loaded with its connections.

The stripped `_bundled` carries an empty `node_ids`, so Godot's recovery of a node whose parent vanished cannot reach a null parent. The cost: an override whose target was renamed or moved in its own scene is missing from the preview.

**Text Godot reads differently.** The preview judges names, types and paths from the parsed document, asks Godot's C# API about them and has Godot load what `TscnWriter` writes, so text that changes between these would pass unjudged. A file holding such text is refused with GXC0121 before anything of it is judged (`XscnPreviewText`):

- Any string starting with U+FEFF, which the text loader and the C# API drop (`String::append_utf8` and `append_utf16`, `core/string/ustring.cpp`), or with U+FFFE, after which the C# API swaps the bytes and the text loader does not.
- A quote, a backslash or a line break in a header field the writer does not escape, such as a `type` or an `id`, where a quote ends the field and the rest reads as more fields.
- U+0007 or U+000B in a string the writer c-escapes, which it writes as `\a` and `\v` and Godot's string reader reads as the letters.

For the same reason only text that is itself a `uid://` is asked about in the uid registry.
A typed array or dictionary whose element, key or value type is a removed script is typed `Object` instead, its values kept, since the text loader loads every script a type names and a GDScript runs its static initializer as it loads.

**Errors.** When the text does not parse or convert, the server returns the last good image for that document, with `stale` true, and the new diagnostics and issues. A fresh render, including one that loads with issues, has `stale` false. The last good image is kept per connection and document as its PNG, at most 16 documents and 64 MiB of PNG per connection, the oldest first out, and dropped when the connection closes or the server stops.

Diagnostics go in the response rather than to Godot's log, which a keystroke stream would flood. A document with no good image yet returns the diagnostics and no image.
**Rectangles and spans.** Rectangles are for Controls in the first version (`Control.get_global_rect`), each entry carrying a `kind` field (`control`), so 2D and 3D entries can follow without a protocol break. The server parses the received text with the core, tags each instantiated node with its element's `XscnElement.Span` (UTF-16 offsets), and returns `{path, class, kind, rect, spanStart, spanLength}` per node, back to front, so the client picks the topmost hit. `path` is relative to the scene root.

Back to front is the tree's pre-order (`XscnPreviewRects.Collect`); `z_index`, `top_level`, `show_behind_parent`, `y_sort_enabled` and CanvasLayers are not modelled. A node maps to its element by the longest mapped path prefix: an `x:Instance` element is a target, an `x:Override` never is, and the nodes an override adds map to their own elements. A hidden CanvasItem and its descendants get no entry, since Godot does not draw them, and the walk does not enter a Viewport below the root, whose rectangles are in another viewport's space. Internal children are left out. Collecting needs the root inside a tree, because a Container lays out only in a tree (`Container::queue_sort`); a root outside one throws `InvalidOperationException`.

A node inside an instanced scene has no element of its own, so it selects the instance's element. Each response carries the text version it rendered, and a client ignores a click on a rendering older than its text. A rotated or skewed Control has a `get_global_rect` that Godot calls not meaningful (`doc/classes/Control.xml`).

**Tests.** The codec, token check, project refusal, text-to-scene instantiation and rectangle structure (containment, ordering, entry count, paths and classes, never values: headless text metrics are not real) run headless in `godot/checks.ps1`, in plain C# in the addon folder. Pixels, a request's PNG size and a hit-test run in `godot/editor-checks.ps1`, on a desktop.

What a scripts-off preview keeps out of the editor around it is proven there by E19 (`check_preview_leaves_project`, `preview_checks.gd`). It previews hostile documents, then finds the project's files outside `.godot/`, the open scene's nodes, the OS window list and the XR world scale unchanged and no script run. Only there is the dropped `preview_params` text proven in the engine, since Godot parses it only when it runs as the editor.

The preview refuses such text when it names the script plainly (Text that names a file, above), so E19 also previews one that escapes a letter of the path: the rule reads a file that is not there, Godot's parse reads the script, and only the drop keeps it from running.

E19 marks the open scene unsaved and saves it right after the documents that name a project file, and never asks for a garbage collection in between. A resource a preview registered under a project path is written at that save (`EditorNode::_save_external_resources`, `editor/editor_node.cpp`), and a C# garbage collection first can drop it from the resource cache, so a check with no save, or with a collection before it, could pass with the protection gone.

The server itself (`XscnPreviewServer`, with `XscnPreviewFraming`, `XscnPreviewProtocol` and `XscnPreviewDiscovery`) is checked headless by a same-process client (C139 to C143 and C346 to C349): the discovery file, the first ping and the connection caps, malformed frames, renders and the path rule, latest-wins, cancel, the queue cap and the stop, the encode off the main thread, and the bounds on a reply and on the stored images.

The plugin's wiring (the setting, the start, the stop and the restart after a reload) has no headless check; the editor checks E13 to E16 cover it, and E21 the registration of both preview settings.

**Server rulings.** The plugin starts the server when `godot_xaml/preview_server/enabled` is on, follows the setting live on `settings_changed`, and stops it in `_ExitTree` and before an assembly reload (`OnBeforeSerialize`, which also disconnects the setting hook). After a reload (`OnAfterDeserialize`) it reconnects the hook and starts a new server when the setting is on; the server is one-shot, so the new one has a new port, token and discovery file, and the old port and file are gone.

The discovery file is `<LocalApplicationData>/godot-xaml/editors/<pid>-<32 hex>.json`, owner-only, written to a temporary name and moved into place without overwriting, and removed first when the server stops; a server removes only its own file.

Every connection opens with `ping {token, project}`, answered within 10 seconds and within a 4 KiB body; the token is checked before the project. A frame is cut by its own limits (a small header block, 4 KiB before the ping and 16 MiB after), and the unauthenticated and authenticated connections are capped separately.

`render {document, text, width, height, scripts?}` returns the rectangles, the diagnostics, the issues and `loaded`. Latest-wins is per connection and document, a queue holds a bounded number of documents per connection, and `$/cancelRequest` answers a queued render with the cancelled error. The error codes and messages are the server's own (`XscnPreviewProtocol`).

The main thread drives renders from a pump the host node calls each frame; renders run one at a time and are held while the editor scans or imports. Each viewport side is clamped to 4096.

The main thread reads the image back and frees the viewport, then hands the `Image` to a worker on the thread pool, one per render, so the encode does not stall the editor. The worker encodes, disposes the image, stores the PNG, builds the reply and posts it, and calls nothing of Godot but `SavePngToBuffer` and `Dispose`.

A render is in flight until its reply is posted, and the store comes before the reply, so a client that has its reply can rely on the store. A stop answers the render in flight with the stopping error, after which nothing is stored or posted, and joins the worker within its join bound.

The server does not prove itself to the client: the ping's token is the client's proof to the server only. The Visual Studio client (GXAML-17) checks the owning process of the discovery file's port against its pid before it sends any text.

The checks scene runs with no frame budget: it ends the run itself after its `DONE` line, so a hung frame check fails through its own hang guard and is named. Booked, not done: a check of the pre-authentication deadline (GXAML-206).

## The paths a string could load are listed in the core

The owner's ruling: the ports of Godot's readers that list the paths a string could load (shader `#include`, BBCode `[img]`, `[font]` and `[dropcap]`) live in the core, with one variant per Godot version where the versions read differently (`GodotXaml.Core.LoadPaths`).

`GodotShaderIncludes.TryCandidates` takes no version: it returns what the 4.7.2 and the 4.8 tokenizer each read (`servers/rendering/shader_preprocessor.cpp`), so the list covers whichever engine loads the string, and a path only the other version would read is one more to judge, never one missed. `GodotBbcodePaths` has one variant for both (`scene/gui/rich_text_label.cpp`).

Neither speaks for a `VisualShader`: Godot joins its nodes' strings, replaces port names and only then strips comments, so a comment in one string hides nothing for certain. The core holds a rule of its own for them (`GodotVisualShaderStrings`), listed in [`plans/preview-scripts-off-guard.md`](plans/preview-scripts-off-guard.md), "Invariants and sites".

A container set on a property Godot reads as BBCode or shader code is refused rather than read, because Godot joins it into one text and a path can be split over its items.

The preview's judge calls the two finders and the `VisualShader` rule ("The preview server": Text that names a file, Visual shaders).

## `check` compares theme type names

The owner's rulings: any theme of the project counts, and `check` does not follow which theme reaches a scene; unused types are listed only when the whole project is given; `--warnings-as-errors` makes warnings fail the run.

A scene's own theme chain cannot be known from its files, since C# code places scenes under other nodes and sets themes. Godot says nothing about a variation it ignores, so a misspelt name is otherwise found only by looking at the screen.

A type is known when a theme of the project (those under `addons/` included) or Godot's default theme has it. A type is used when a node, a base type, any string of a scene or resource (a theme item's own value left out), a theme name (on a theme item too), or a string literal of a `.cs` or `.gd` file names it. A string marks a type as used and never makes a name known, so a doubtful use errs towards no warning about unused types without hiding a misspelt variation.

A file that cannot be read is never taken as empty: `check` warns `GXT0012` and leaves out the comparison, or the unused list, rather than report names the file may hold or use.

## Name

The repo is `godot-xaml`, public at `github.com/leftos/godot-xaml`, MIT. Scenes are `.xscn`, resources `.xres`.
