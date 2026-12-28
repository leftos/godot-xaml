# Diagnostics

Every error and warning godot-xaml reports, by code. A code never changes meaning once released. GX0123 and GXC0123 are retired and are not used again.

| Prefix | Who reports it |
|---|---|
| `GX` | The parser, on reading an `.xscn` or `.xres`: `godot-xaml check`, the Godot loader, and every other tool. |
| `GXC` | The conversion between `.xscn`/`.xres` and `.tscn`/`.tres`: `godot-xaml convert`, the editor's loader and saver. |
| `GXP` | `godot-xaml convert`, about the project around the files it converts. |
| `GXT` | `godot-xaml`, about a file it cannot read or write; `godot-xaml check`, about the project's theme types (GXT0010 to GXT0012). |

Severities:

- **An error in a `GX` or `GXC` code** means the file cannot be used as it is. Godot's load fails with the message, and `convert` does not write the file.
- **A warning** means the file loads, or is written, with something not as the source had it.
- **`GXP` codes are always warnings.** They do not change `convert`'s exit code.

The CLI prints one line per problem, in the form editors and CI read:

```text
ui/main.xscn(2,4): error GX0104: <Label> has no Name; every node needs one.
```

## Parser: `GX`

### GX0001 Not well-formed XML

Error. The text is not well-formed XML: an unclosed tag, a missing quote, a stray `<`. The message is the XML parser's own. Fix the XML at the position given.

### GX0002 Comment inside a start tag

Error. `A comment cannot sit inside a start tag; move it before the element.` XML allows a comment only between elements. Move it before the element it describes, where it belongs to that element.

### GX0003 Unexpected text

Error. `Only elements and comments belong here.` Text sits between elements; values belong in attributes.

### GX0004 No root element

Error. `The document has no root element.` The file is empty, or holds only comments.

### GX0101 Unknown x: element

Error. `<x:Name> is not an element of the format.` The format's elements are `x:Uids` (and `x:Uid` in it), `x:Resources`, `x:Instance`, `x:Override`, `x:Connect`, `x:Prop` and `x:ThemeType`. Check the spelling.

A name the format does not have at all also gets a hint, since a newer godot-xaml may have written the file: `If a newer godot-xaml wrote this file, read it with that version; a repo that pins one runs it as dotnet godot-xaml.` An element that is only in the wrong place, such as `x:Uid` outside `x:Uids`, gets no hint.

### GX0102 Unknown x: attribute

Error. `<tag> takes no attribute x:Name.` The attribute is not one the format defines, or this element cannot carry it, such as `x:Key` outside `x:Resources`, or an attribute on `x:Uids` or `x:Resources`. On [`x:ThemeType`](README.md#theme-types-xthemetype), an attribute that is neither `Name`, `Base` nor an item (`Colors.font_color`) is reported too. The `x:` attributes are listed in [the format reference](README.md#x-attributes-on-a-node).

A name no element takes also gets the hint of `GX0101` about a newer godot-xaml. A known name in the wrong place does not.

### GX0103 Undeclared prefix

Error. `The prefix 'p' is not declared; declare xmlns:p on the root.` A tag or attribute uses a prefix the root does not bind. Add `xmlns:p="res://folder/"` to the root for a scene folder, or fix the prefix.

### GX0104 Node without a name

Error. `<tag> has no Name; every node needs one.` A node has no `Name`, an empty one, or `Name="%"`. Give it a name.

### GX0105 Invalid value

Error. A value is not text of its property's type. The message says what was expected:

- `Expected True or False.`
- `Expected a number.`
- `Expected an integer.`
- `Expected an integer that fits in 32 bits.`
- `Expected 2 numbers separated by commas.`
- `Expected 2 integers separated by commas.`
- `Expected a res:// path, {Key} or {x:Null}.`
- `Expected Godot value text: …`
- `Expected names joined with commas, or a Godot array of strings.`
- `ExtResource(…) is not used in .xscn; refer to a file as Resource("res://…").`
- `Expected a theme type's name, which holds no '/'.`

A signal-named attribute that is a property, such as `Pressed` on an instance, an override or an unknown class, adds `To connect a signal here, use <x:Connect Signal="Pressed" Method="OnPressed" />.` The attribute is still a property; write the signal as `x:Connect`.

Write the value in the form [values.md](values.md) gives for its type.

### GX0106 Unknown enum member

Error. `Expected one of …, or an integer.` An enum or flags property names a member its type does not have. The message lists the members; flags may join several with `, `.

### GX0107 Unknown class

Warning. `No Godot class is named Name; the element is kept with an unknown type.` The tag is not a class the metadata knows. It may be a GDExtension class, which loads; otherwise check the spelling, using the class's C# name (`CpuParticles2D`). The Godot addon does not report it for a class the running engine has, such as a GDExtension class; `godot-xaml check` does.

### GX0108 Missing attribute

Error. An element lacks an attribute it needs:

- `<x:Instance> needs Scene="res://…".`
- `<x:Override> needs Path="…", the node's path inside the instance.`
- `<tag> in x:Resources needs x:Key.`
- `<StyleBoxFlat> in x:Resources has an empty x:Key; every entry needs one.` The message spans the whole `x:Key` attribute. The entry is not read, as with `GX0116`, so two empty keys give two `GX0108` and no `GX0116`.
- `<x:Connect> needs Signal="…" or GodotSignal="…".`
- `<x:ThemeType> needs Name="…", the theme type.`
- `<x:ThemeType> has an empty Name; every theme type needs one.`
- `<x:Uid>` needs `Path` and `Value`; `<x:Prop>` needs `Name` and `Value`; `<x:Connect>` needs `Method`.

### GX0109 Misplaced namespace declaration

Error. `Namespace declarations belong on the root element.` Move the `xmlns:` declaration to the root.

### GX0110 Invalid namespace

Error. The declaration is not one the format accepts:

- a default `xmlns` (`A default namespace is not used: Godot classes are tags without a prefix.`);
- a prefix bound to something other than a `res://` folder ending in `/` or the format's own URI;
- a second prefix bound to the format's URI (`The format namespace is already bound to the prefix 'x'; xmlns:y is not used.`). The first binding stays the format prefix, and an element or attribute using the second prefix reports `GX0103`.

### GX0111 Misplaced element

Error. An element sits where the format does not allow it. The cases:

- `x:Uids` or `x:Resources` below the root;
- a node or `x:Connect` inside a resource or an `.xres`;
- an element inside `x:Uid`, `x:Prop` or `x:Connect`;
- something other than `x:Uid` in `x:Uids`;
- something other than a resource in `x:Resources`;
- a format element other than `x:Instance` as the root;
- `x:ThemeType` outside a `Theme`, or under a class the metadata does not know;
- something other than its own property element in `x:ThemeType`.

The message names the case.

### GX0112 Invalid property element

Error. A property element (`<Owner.Property>`) does not begin with its parent's own tag, or does not hold exactly one resource element. Rename it after the parent's tag, as `<Button.Theme>` inside `<Button>`, and give it one resource.

A property element with an empty name or an empty dotted segment (`<Control.>`, `<Control.Theme.>`, `<Control..a>`) reports `<Control.> names no property; write <Control.Property>.` at the tag name, and adds no property.

In a `Theme`, a property element of `x:ThemeType` that names no item holding a resource (only `Fonts`, `Icons`, `Sounds` and `Styles` items do) is reported too, as is an `x:ThemeType` written directly in a property element.

### GX0113 Repeated attribute

Error. `The attribute Name is already set on this element; the first value is kept.` XML forbids an attribute twice on one element. Remove one.

### GX0114 Scene prefix on an attribute

Error. `The prefix 'p' binds a scene folder, which names elements, not attributes; Name is not read.` Scene prefixes name instanced scenes, so remove the prefix from the attribute.

### GX0115 Second table

Error. `Only one <x:Uids> table is allowed; this one is not read.` The same holds for `x:Resources`. Merge the two tables.

### GX0116 Repeated key

Error. `The key 'Key' is already used in x:Resources; this resource is not read.` Give each entry its own key.

### GX0117 Not a resource

Error. `<tag> is a Class, not a Resource; only a resource can be held here.` The element sits inside a property element, in `x:Resources` or at the root of an `.xres`, where only resources belong, but its class is not a Resource.

### GX0118 Signal and GodotSignal

Error. `<x:Connect> has both Signal and GodotSignal; write one.` Keep `Signal` (the C# name) unless it would read back as another signal, then keep `GodotSignal` (Godot's name).

### GX0119 Placeholder at the root

Error. `The root cannot be an instance placeholder; Godot loads no scene whose first node is one.` Godot refuses a scene whose first node is an instance placeholder, because the scene cannot be used for inheritance. Make the root a node of the scene's own, and put the placeholder under it.

### GX0120 Nested too deep

Error. `Elements are nested deeper than 512; the reader stops here.` A deeper file would exhaust the call stack of every program that reads it, and no Godot scene needs that depth. Flatten the tree, or split it into instanced scenes.

### GX0121 Malformed x:Godot

Error. `x:Godot is "4"; it names the Godot version as <major>.<minor>, such as 4.7.` The root's `x:Godot` names the Godot version whose metadata wrote the file, as its major and minor numbers joined by a dot. The marker is not kept. Correct it, such as `x:Godot="4.7"`, or remove it: a file without one reads as before, and the next save writes it.

### GX0122 4.8 beta scene format

Error. The file holds the scene format that only the Godot 4.8 betas read. Godot 4.8 stable reverted it, so no released Godot loads such a scene, whatever version the file's `x:Godot` names. It is reported once per file, at the first place, and what stands there is not read. The format has two forms:

- `x:Scene is the 4.8 betas' scene format, which Godot 4.8 stable cannot load. Delete the element.` An `x:Scene` element held the scene's own properties. Delete it. Its `ResourceName` and metadata are lost; Godot 4.8 saves none for a scene.
- `Nodes inside a PackedScene are the 4.8 betas' scene format, which Godot 4.8 stable cannot load. Move them into their own .xscn file and refer to it with Resource("res://...").` A `PackedScene` element held a scene's node tree.

To move the nodes out of a `PackedScene`:

1. Cut the node tree into a new `.xscn` file. Its root node becomes the document's root, with `xmlns:x` and `x:Godot` on it, and any scene namespace the tree uses.
2. Set the property that held the scene to `Resource("res://that.xscn")`.
3. Remove the `PackedScene` element, or its `x:Resources` entry.

A `PackedScene` with only properties, such as `_bundled`, is not this format and stays valid.

### GX0124 Unknown property

Warning. `Godot 4.8's AnimationNodeBlendSpace2D has no property Triangles, and the element has no script, so Godot ignores it.` An element of a known class, with no script, has a capitalised attribute or property element that names no property of the class under the file's Godot version. A property the engine cannot find is set only by a script; with no script, Godot ignores it, and the property is kept as written.

A signal's name and a dotted name are not reported, nor is anything on a placeholder (`x:InstancePlaceholder`), where Godot sets the property on the instanced scene.

For example `<AnimationNodeBlendSpace2D Triangles="PackedInt32Array(0, 1, 2)" />` read with Godot 4.8's metadata, where the class has only `triangles`. Write the right name (here `triangles` under 4.8, or `Triangles` under 4.7), or set `Script="res://…"` when a script declares the property.

### GX0125 Repeated theme item

Error. A Theme has two `x:ThemeType` elements with one `Name`, or an item that an `x:ThemeType` sets is set again: by a property element, or by an `x:Prop` before or after it. It is reported at the second place, and the first is kept. Merge the two elements, or remove one of the two values.

### GX0126 Empty theme type

Warning. An `x:ThemeType` has a `Name` and nothing else. Godot stores nothing for such a type, so a conversion loses it. Give it an item or a `Base`, or remove it.

### GX0127 Theme kind not in this version

Warning. An `x:ThemeType` sets a `Sounds` item, and the Godot version the file is read with has no theme sounds. The item is kept as written. Use Godot 4.8 or newer, or remove the item.

### GX0128 Dotted key

Warning. An `x:Key` in `x:Resources` holds a dot. The key still resolves. Rename it without the dot, in the entry and in each `{Key}` that refers to it.

### GX0129 Unresolved theme name

Error. A `{Type.item}` name of a theme's item gives no value: the Theme has no such item (`This Theme has no item Palette/colors/blood, which {Palette.blood} names.`), the item is not a color or a whole number as the user needs, or names lead back to themselves. A name is read where a color or a whole number goes, in a Theme and in the resources written inside it.

An item of the colors, constants or font sizes looks in its own kind; any other color looks in the colors and any other whole number in the constants. A name of an item that is itself in error is not reported again.

## Conversion to `.xscn`: `GXC00xx`

Reported when a `.tscn` or `.tres` is converted forward, by `godot-xaml convert` and by the editor's saver.

### GXC0001 Unrepresentable attribute

Error. A section attribute the `.xscn` has no place for. The file is not written; this happens only with text Godot did not write.

### GXC0002 Unknown ext_resource id

Error. `ExtResource("id") names no [ext_resource].` The reference is broken in the source. Fix the `.tscn`, or re-save it in Godot.

### GXC0003 Unknown sub_resource id

Error. `SubResource("id") names no [sub_resource].` As for GXC0002.

### GXC0004 Unused ext_resource

Warning. An `[ext_resource]` nothing refers to, which Godot never writes; it is dropped.

### GXC0005 Unused sub_resource

Warning. A `[sub_resource]` nothing refers to, which Godot never writes; it is kept as an `x:Resources` entry.

### GXC0006 Sub-resource cycle

Error. A `[sub_resource]` refers back to itself through others; it is kept as an `x:Resources` entry.

### GXC0007 Duplicate id

Error. `An earlier section already has the id 'id'; this one is not converted.`

### GXC0008 Unknown class

Warning. `The metadata has no class 'Name'; it is kept by name.` Usually a GDExtension class; the element is written with that tag.

### GXC0009 Node parent not found

Error. A `[node]` whose `parent=` names no earlier node, a node after the first with no `parent=`, or a node with neither `type` nor `instance` outside any instance. It and its subtree are not converted.

### GXC0010 Instance is not a scene

Error. An `instance=` that is not `ExtResource("id")` of an existing section. The node and its subtree are not converted, and a `Node` stands in for a root.

### GXC0011 Repeated sibling name

Error. A second child of one parent with the same name; the later one is not converted.

### GXC0012 Connection emitter not found

Error. A `[connection]` whose `from` names no node; it is not converted.

### GXC0013 Editable path not found

Error. `path="p" names no node; the [editable] is not converted.`

### GXC0014 Root not convertible

Error. A scene with no `[node]`, or whose first node has neither a type nor a scene; a `Node` stands in for the root.

### GXC0015 Instance and placeholder

Warning. A node with both `instance=` and `instance_placeholder=`. Godot loads it as a placeholder, so `instance=` is dropped.

## Conversion to `.tscn`: `GXC01xx`

Reported when an `.xscn` or `.xres` is converted back, by `godot-xaml convert --back` and by the editor's loader on every load.

### GXC0101 Unknown ext_resource type

Warning. A referenced file whose class nothing gives: not the editor, not the file's extension, and not the property using it. Its `[ext_resource]` says `type="Resource"`, which Godot reads correctly in most cases.

### GXC0102 Unknown key

Error. `No x:Resources entry has the key 'Key'.` A `{Key}` or `SubResource("Key")` names no entry. A bare reference is dropped, and one in value text is kept. Add the entry or fix the key.

### GXC0103 Invalid value

Error. A value the parser could not read, already reported as a `GX` code; the property is dropped.

### GXC0104 ExtResource in value text

Error. An `ExtResource(…)` inside value text names no section in an `.xscn`. Write `Resource("res://…")` instead.

### GXC0105 Unused x:Resources entry

Warning. An entry nothing refers to, which Godot would not save; it is dropped.

### GXC0106 Script class unknown

Warning. A resource with a script whose global class name the host could not give, so the `.tres` header gets no `script_class=`. The CLI reads the project's global class cache (`.godot/global_script_class_cache.cfg`, or `godot/global_script_class_cache.cfg` when the project sets `config/use_hidden_project_data_directory=false`; written by the editor's scan or `godot --headless --import`) and gives this warning when the project has none, it cannot be read, or the source is in no project; the editor's loader gives the class on the main thread.

### GXC0107 Not a resource

Error. A resource whose tag names a scene, or a resource document whose root is a node; it is written as `Resource`.

### GXC0108 Resource cycle

Error. A resource refers back to itself through others. The reference that closes the loop is not followed.

### GXC0109 Missing key

Error. `This x:Resources entry has no x:Key; it is dropped.`

### GXC0110 Repeated key

Error. An entry whose key an earlier entry has; the later entry is dropped.

### GXC0111 Uid without a path

Error. A `Resource("uid://…")` with no path, which an `[ext_resource]` cannot be written for. Write `Resource("uid://…", "res://…")`.

### GXC0112 Scene root is not a node

Error. A scene document whose root is a resource; no `[node]` is written. Use `.xres` for a resource.

### GXC0113 Override outside an instance

Error. An `x:Override` that is not a direct child of an instance or the inherited root. Its path is taken under its parent; move it up and give it the full path from the instance.

### GXC0114 Override without a usable path

Error. An `x:Override` with no `Path`, or with an empty, `.` or `..` segment, names no node. It and what it holds are not written.

### GXC0115 Unique name conflict

Warning. A node named unique (`Name="%X"`) whose `UniqueNameInOwner` is set false; it is written unique.

### GXC0116 Placeholder type dropped

Warning. A placeholder (`x:InstancePlaceholder`) whose tag names a class other than `InstancePlaceholder`, or a scene; the tag is dropped.

### GXC0117 Comment dropped

Warning. A save could not carry a comment of the file it replaced, because what the comment preceded is gone. The message names it. A node renamed in a file with no `x:UniqueId` is matched by path only, so its comments are dropped.

A Theme's comments drop with these reasons too:

- `the Theme has no item of that type to group`: the type of a commented `x:ThemeType` has no item left for an element to hold, as after a rename of the type;
- `its inline resource is now the x:Resources entry Key`: the resource is written from a table entry now, which keeps its own comments.

### GXC0118 Instanced class unreadable

Warning. The class of an instanced scene could not be read: the file is missing, unparsable, a cycle, missing the node path, or referred to by `uid://` only. The section keeps its written property order rather than Godot's.

### GXC0119 Property name XML cannot hold

Error. `The property name "metadata/a\u0001b" holds a character XML cannot hold; the property is dropped.` A `.tscn` or `.tres` names a property whose name holds a control character, U+FFFE, U+FFFF or a lone surrogate, which neither an attribute nor an `x:Prop` name can hold. Rename the property in Godot; a name holding a control character cannot be written as XML.

### GXC0120 Uids disagree

Warning. `x:Uids gives 'res://a.tres' more than one uid (uid://bbb, uid://aaa); its ext_resource keeps 'uid://bbb'.` Two `x:Uid` entries name one path with different uids, written so or made so when `convert` rewrites one file's path onto another's. The `.tscn` keeps the first uid; check which file the path should name, and remove the other entry.

### GXC0121 Instance not stripped

Error. `res://ui/legacy.scn: a binary scene cannot be previewed with scripts off`.

With scripts off, the preview strips every scene and text resource the text references (an instance, an inherited root, or a scene in a property or metadata value), at any depth, before loading it, and this one could not be stripped: it is a binary scene (a `.scn`, or a `.res` holding a scene or whose class cannot be read), it is a binary resource, it holds a scene but is not a `.tscn` or `.xscn` (`<path> is not a text scene`), or it cannot be read, does not parse or does not convert.

With scripts off or on, the preview refuses a scene in which a tile map uses a scene tile whose scene builds nothing, such as one whose first node has a parent: Godot itself ends when it draws such a tile. The message names the tile map, the source and the tile.

With scripts off the preview also refuses an `instance=` value it cannot strip, naming the location: `<location> instances a built-in scene directly (instance=SubResource), which the preview cannot strip` and `<location> instances a scene given inline (instance=<kind>), which the preview cannot strip`.

A built-in scene names an instance placeholder's scene inside its `_bundled` value, which the preview cannot strip.

A PackedScene sub-resource or resource root that does so gives `<location> holds a PackedScene whose _bundled names an instance placeholder, which the preview cannot strip`, and one whose `_bundled` cannot be read with certainty gives `<location> holds a PackedScene whose _bundled cannot be read, so the preview cannot tell what it loads`.

That includes an index, count or reference Godot would read outside its lists or could not instance, and an `instance` or `base_scene` naming anything but an ExtResource, such as a built-in scene nested as a SubResource. Other built-in scenes preview.

With scripts off the preview also refuses a class that Godot's own runtime does not define for its place, in the text and in every scene and text resource it references, a built-in scene's nodes included: `<location> holds a node of class <class>, which is not a node class of Godot's own runtime; turn on godot_xaml/preview_server/allow_scripts to preview it`, and `<location> holds a resource of class <class>, which is not a resource class of Godot's own runtime; …`. That is an editor class, a native extension's class, an old class name such as `Spatial` or `AnimationTreePlayer`, a class that cannot be instantiated, and one that is not a node or resource as its place needs. Use the class's current name or a runtime class of the right kind, or allow scripts for the preview.

A `CameraTexture` is refused as well, `<location> holds a resource of class CameraTexture, which turns on the computer's cameras as it is made; …`. Allow scripts for the preview if the scene is yours.

Every `Object(...)` value is refused too, since reading it makes an object: `<location> sets <property> to an Object(<class>) value, which makes an object as the text is read; …`, and in a connection's bound argument `<location> binds an Object(<class>) value to a connection, which makes an object as the text is read; …`. Godot saves one for metadata that holds a plain object. Remove the value or make it a resource, or allow scripts for the preview.

With scripts off the preview also refuses a node name that a path reads as something else (empty, `.`, `..`, a leading `%`, or holding `/` or `:`), in the text and in every scene and text resource it references, a built-in scene's nodes included. The root of a scene may have an empty name.

The message is `<location> holds a node named "<name>", which Godot reads as a path and not as a name, so the preview cannot tell where its paths lead; turn on godot_xaml/preview_server/allow_scripts to preview it`. The editor saves no such name, so rename the node, or allow scripts for the preview.

A document refused for a class, an `Object(...)` value or a node name shows only those messages until they are fixed.

With scripts off the preview also refuses text that names a file that could run code, by a shader `#include` or by BBCode's `[img]`, `[font]` or `[dropcap]`, in any property value or name and any node name, of the text and of every scene and text resource it references.

The message is `<location>: <place> has text in <property> that makes Godot load a file by <#include or BBCode>: <why>`, with `has a property name` or `has a name` in place of `has text in <property>` for those two. The place is a node, a sub-resource or the resource.

`<why>` names the path and says it `is a script`, `is a scene the preview cannot strip in place`, `is a text resource, which may hold a script` (a text resource the preview does not read, below), or gives the message of the file's own kind, as above and below. A file loaded through a remap or a translation is named `<file>, loaded in place of <path>`.

It can also be `<path> is a network or pipe path` (`//…`, `pipe:`, or an absolute path whose first part is a bare word) or `a path Godot reads differently from this tool`. A path that names no file is not refused.

A `.tres` or `.xres` that a text, a shader file or another such resource names is read and judged as it is on disk. One with another extension, one loaded in another path's place and one with an `.import` or `.remap` beside it are not read, and keep `is a text resource, which may hold a script`. One that is a script resource `is a script`. The messages for the rest are:

- `<file> is a text resource that is not written as Godot writes one, so the preview cannot check it; save it in Godot, or turn on godot_xaml/preview_server/allow_scripts to preview it`.
- `<file> is a text resource with a path that is not a whole res:// path, which Godot reads differently from this tool; save it in Godot, or turn on godot_xaml/preview_server/allow_scripts to preview it`, for a `.tres`.
- `<file> is a text resource that holds a script or something else the preview would strip; turn on godot_xaml/preview_server/allow_scripts to preview it`.
- `<file> is a text resource that leads back to itself, straight or through the files it names; turn on godot_xaml/preview_server/allow_scripts to preview it`.
- `<file> is a text resource too long to check; turn on godot_xaml/preview_server/allow_scripts to preview it`, past the preview's limits on files, bytes, nesting, paths asked about or work.
- `<file> is a text resource that cannot be read: <why>`, for one that does not parse or convert; it has no `allow_scripts` ending.
- `<file> names a file the preview cannot accept: <why>`, for a file it references.

A refusal the previewed document would get for the same content, such as a class, a property that opens a file or a text in it, is given as it is, located at the resource.

A shader file (`.gdshader` or `.gdshaderinc`) the preview would load is read, whether a text, an ext_resource, a `Resource()` value, a remap or another include names it, and its includes are followed. One named by an ext_resource or a `Resource()` value is reported at its own path. The messages are:

- `<file> has an #include that makes Godot load a file: <why>`, with `<why>` as above or below.
- `<file> is a shader file that includes itself, straight or through the files it includes; turn on godot_xaml/preview_server/allow_scripts to preview it`.
- `<file> is a shader file that is not plain UTF-8 text, which the preview cannot check; turn on godot_xaml/preview_server/allow_scripts to preview it`, also for one holding a 0 byte or one that cannot be opened.
- `<file> is a shader file too long to check; turn on godot_xaml/preview_server/allow_scripts to preview it`, past the preview's limits on the files it reads (shader files and text resources), their bytes, the paths asked about or the work Godot would do to load the includes.
- `<path> is a shader file with an .import sidecar, which Godot never writes; …` and `<source> is imported to <target>, a shader file, which no importer writes; …`.

A text or path too long to check gives `<location>: <place> has text in <property> too long to check` (or `a property name`, `a name`).

A value on `text`, `bbcode_text` or `code` that Godot would join or print into text (an array, a dictionary, a NodePath, a resource reference) gives `<location>: <place> has a value in <property> that Godot would join into text the preview cannot check`; in a `_bundled`, the place ends in `'s node <index>`. A resource's `load_path`, `file` or `_source`, under the classes below, gives the same message for such a value.

With scripts off the preview also refuses a resource property by which Godot opens a file itself, in the text and in every scene and text resource it references. Each message is `<location>: <place> …`, on a resource that is or may be of the class:

- `has a path in <property> that Godot opens: <why>`: a texture's `load_path` or a video stream's `file` that names a network or pipe path, directly or through a `uid://`, or one Godot reads differently from this tool.
- `has a path in <property> that is too long to check`, for the same properties.
- `has a drawing in _source that holds the word image, by which Godot could open a file it names`: a `DPITexture`.
- `has a font in data that may hold SVG glyphs, by which Godot could open a file they name`, or `has a font in data that is not a packed byte array`: a `FontFile`.
- `has a font file in font_path, whose SVG glyphs could make Godot open a file they name`: a `FontFile`, unless the value is null or empty.

The strip drops, with no message, the node properties by which Godot opens a file or a folder, such as a FileDialog's `current_dir`.

With scripts off the preview also refuses a string of a `VisualShader`, a `VisualShaderGroup`, a `ShaderGraph` or one of their nodes that Godot would join into shader code in a way the preview cannot check, in the text and in every scene and text resource it references: `<location>: <place> has a value in <property> that a visual shader would join into code the preview cannot check: <what>; turn on godot_xaml/preview_server/allow_scripts to preview it`. `<what>` is one of:

- `it holds a double quote`
- `it is not a plain name`
- `it is not a list of ports as Godot writes one`
- `an enum name in it holds a double quote, a backslash, #, * or a line break`
- `it is not text`
- `it holds text or a resource inside a list or dictionary`
- `a global expression with a port has its text written twice`
- `a double quote stands outside a plain #include line`
- `a group's #include must be a whole path`

A property Godot does not write there, a node's `size`, ports or `expression` without its `node` set first to a sub-resource that has them included, gives `<location>: <place> has a property <name>, which Godot does not write in a visual shader; turn on godot_xaml/preview_server/allow_scripts to preview it`. The files a global expression includes are judged like any other include.

With scripts off the preview also refuses what Godot would hang or crash on and the text shows, in the text and in every scene and text resource it references. Each message ends `; turn on godot_xaml/preview_server/allow_scripts to preview it`:

- `<location>: <place> has a ring in <property>, which Godot follows without end`: the connections of one function of a visual shader, or of a group, lead back to a node, a node wired to itself included.
- `<location>: <place> has a value in <property> that is not a packed int array`: a `connections` value of a visual shader or a group.
- `<location>: <place> has a value in <property> that Godot reads outside its list`: a `modes/` or `stencil_modes/` value of a visual shader that is not a whole number from 0 to 2147483647.
- `<location>: <place> has a drawing that holds the text src, on which Godot <version> can crash`, before Godot 4.8 only: a `DPITexture`'s `_source`. An `.image` file holding such an SVG drawing is refused too, as `<path> has a drawing that holds …`.
- `<location>: <place> has a macro that grows past what the preview checks`, or `<file> has a macro that grows past what the preview checks` for a shader file: expanding it, as Godot does, passes the preview's limits. A file is judged with everything it includes, and a document's strings count as one text.

These do not cover every hostile file. One can still hang or crash the editor, for example by hiding a doubling macro behind a second body of the same name.

An ext_resource, instance placeholder or `Resource()` path too long to check gives `<location> names a path too long to check; turn on godot_xaml/preview_server/allow_scripts to preview it`. A `uid://` path there that Godot reads no id in gives `<location> names a path Godot reads differently from this tool, which the preview cannot check`.

A sub-resource id holding `/`, `\` or `:` gives `<location> holds a sub-resource with the id "<id>", which Godot reads as part of a path`. The messages here that do not say how to lift the refusal themselves end `; turn on godot_xaml/preview_server/allow_scripts to preview it`. Remove the name or value, or allow scripts for the preview.

A file holding text Godot reads differently from this tool gives `<location> holds text Godot reads differently from this tool, which the preview cannot check`: a string starting with U+FEFF or U+FFFE, a quote, backslash or line break in a header field such as a `type` or an `id`, or U+0007 or U+000B in a name, a path, a `StringName` or a `NodePath`.

With scripts off the preview also watches what Godot loads while it builds the scene, after the text passed the checks above, and refuses with one error at the document's path. A preview with scripts allowed is not watched. The messages are:

- `<path> was asked for while the preview was built and may run code, which the check of the document did not find; turn on godot_xaml/preview_server/allow_scripts to preview it`, with `(<n> more were asked for)` after the path when there are several. The check of the text missed a path, which is worth reporting. Allow scripts for the preview if the scene and the files it names are yours.
- `the watch over what Godot loads could not start: <reason>`: the addon could not write its temporary file. Fix what the reason names and render again.
- `the watch over what Godot loads did not answer, so project code could have run; render the preview again`: the watch was not in front of Godot's loaders at the start or the end of the build. Render the preview again.

The preview shows no scene.

Fix the referenced scene (save a binary `.scn` as `.tscn` or `.xscn`), or allow scripts for the preview: the request asks for them and the project setting `godot_xaml/preview_server/allow_scripts` is on.

An imported model (`.glb`, `.gltf`, `.fbx`, `.blend`, `.dae`, `.obj`, or another file the editor imports as a scene) gives `<path>: an imported scene cannot be previewed with scripts off; allow scripts to preview it`; allowing scripts is the only way to preview it.

A referenced `.tres` or `.xres` is stripped the same way, and one that cannot be read, does not parse or does not convert says so as a resource: `<path>: the resource cannot be read: …`, `… does not parse: …`, `… does not convert: …`. A binary resource that is not a scene (a `.res`) gives `<path> is a binary resource, which the preview cannot strip of scripts; save it as .tres or turn on godot_xaml/preview_server/allow_scripts`.

A file whose kind the preview cannot prove inert is refused too, with a message naming the path and the reason and ending `; turn on godot_xaml/preview_server/allow_scripts to preview it`.

Such a file is a file with an extension none of Godot's own loaders claims (missing or not, since a project loader script may claim it) or one holding a character outside ASCII, a `.gdextension` native library, a remap with an unsafe target (the message names the target), a `.import` sidecar that names a script or cannot be read safely.

So is an imported asset whose target the preview would not load, such as a binary resource outside `res://.godot/imported/` (`<source> is imported to <target>: …`).

A network or pipe path (as above) is refused by its text before the disk is asked about it: an ext_resource or a `Resource()` value, in the text or a referenced file (a script included), as `<path> is a network or pipe path`. A `.remap` or translation target gives that inside the remap's message, and a `.import` target gives `<source> is imported to <target>, a network or pipe path`.

A `.image` file that could make Godot open a file it names is refused, as `<path> holds …`, or `<source> is imported to <target>: <target> holds …` for an importer's target. The endings are `an SVG drawing with the word image, by which Godot could open a file it names`, `an SVG drawing too large to check` and `an image in a format this tool does not know`.

So is a file for which Godot may read a further `.remap` (`<path> can load <loaded>, for which Godot may also read <file>.remap`, or `<source> is imported to <target>, for which Godot may also read <file>.remap`). So is one whose `.import` sidecar may name no file while the project's root holds `.import` or `.remap` (`<source>'s .import sidecar may name no file, and Godot then reads the project's own <file>`).

A project that declares a global class whose native base is `ResourceFormatLoader` is refused whole, one error per class, located at its script: `<class> is a ResourceFormatLoader class, which Godot registers as a loader that a failed load hands files to; turn on godot_xaml/preview_server/allow_scripts to preview it`. The addon's own two loaders are exempt.

An instance placeholder (`x:InstancePlaceholder`) is loaded as a scene by the editor's preview, so its path is checked like an instance's.

One that names a network or pipe path gives `<path> is a network or pipe path; turn on godot_xaml/preview_server/allow_scripts to preview it`, and one whose file is missing is judged as a kept ext_resource's file is, its `.remap` included.

A script gives `<path> is a script that an instance placeholder would load; turn on godot_xaml/preview_server/allow_scripts to preview it`, a text resource `<path> is a text resource that an instance placeholder would load as a scene; turn on godot_xaml/preview_server/allow_scripts to preview it`, and a scene file that holds a script resource is refused too. A missing `.tscn` gives the read failure, as a missing instance does.

A `Resource("…")` value in a referenced `.tscn` or `.tres` that names a file the preview cannot redirect to a stripped copy gives `<path> is referenced by a Resource() value, which the preview cannot redirect to a stripped copy`, or the message of the file's own kind.

### GXC0122 Source file unreadable

Warning. `The file "res://s.gdshader" could not be read (not found), so this section keeps its written property order.` An external `.gdshader` or mesh file that a by-source family is ordered by could not be read: `not found` when the host cannot give it, or `line L, column C: <reason>` when a mesh file does not parse. Reported once per file and reason, at the first section that meets it, which keeps its written property order rather than Godot's. Silent with no lookup or no source key, for a shader only the preprocessor could read, and for a file that is not an ArrayMesh or holds no blend shape names.

## Project conversion: `GXP`

Reported by `godot-xaml convert`; the [CLI reference](../../src/GodotXaml.Cli/README.md#convert) has every message.

### GXP0001 No project root

Warning. A source with no `project.godot` above it, so its `res://` references are not rewritten.

### GXP0002 Untouched reference

Warning. A file the run does not write refers to a file the run converts: a scene, a resource, a script string or `project.godot`. The message says whether the reference carries a uid, which keeps it resolving once the source is removed.

### GXP0003 Shared uid

Warning. A kept source still carries the uid its output now also carries. Remove the source.

### GXP0004 Unrewritten path

Warning. Text holding a converted path that the rewriter could not change, such as a path inside a value it could not parse.

### GXP0005 Failed write

Warning. A written file names the output of a file this run could not write.

### GXP0006 Built path

Warning. A script or `project.godot` string holds a converted path inside longer text, or ends in an extension the run converts, so a path built from it at runtime is not rewritten. Change the script by hand.

### GXP0007 Originals kept

Warning. `nothing changed: n source(s) were not converted; the project is as it was` A `--project` run had a source that failed, so nothing in the project changed. Fix the errors above it and run again.

### GXP0008 Not UTF-8

Warning. A script or `project.godot` of a `--project` run is not UTF-8 text, so it is neither scanned nor edited.

## File problems: `GXT`

### GXT0001 Unreadable source

Error. A `.tscn` or `.tres` the reader cannot read, with Godot's own error text and its line and column. The file is not converted.

### GXT0002 Refused document

Error. The conversion or the writer refuses the document. The file is not written.

### GXT0003 Wrong kind of file

Error. A `.tres` holding a scene, or a `.tscn` holding a resource. The file is not converted.

### GXT0004 Version not carried

Warning. `written with Godot 4.9's metadata, which this tool does not carry; reading it with 4.8's` A file's `x:Godot` marker names a Godot version whose metadata this tool does not carry, so the file is read with the version its project names, else the newest version it carries. One line is printed per marker value in a run, at the first file that carries it.

### GXT0005 Not written

Error. `written with Godot 4.9's metadata, which this tool does not carry (it has 4.8's); not written, so the file keeps 4.9's typing and marker` `format` and `snap-colors` refuse to write a file whose marker names a version the tool does not carry, since writing would restamp it with the metadata of the version the tool has. The file is left as it is.

### GXT0006 Marker disagrees with --from

Error. `x:Godot is 4.6 but --from is 4.7` An `upgrade` reads a marked file with the version its `x:Godot` marker names, so a `--from` that names another version is a mistake about the file, unless the marker names the `--to` version: that file is accepted whatever `--from` says and left as it is. Nothing in the project is upgraded.

### GXT0007 No marker

Error. `no x:Godot marker; pass --from with the version it was written with` An `upgrade` met a file with no `x:Godot` marker and was given no `--from`, so it does not know which version's metadata the file was written with. Nothing in the project is upgraded.

### GXT0008 Property removed

Warning. `Label.legacy_text is not in Godot 4.7's metadata; kept as a script property with its value text` The version an `upgrade` writes with no longer has a property the file sets, so the property is written as a script property: an attribute under its Godot name holding its Godot value text (`legacy_text='"old"'`). One line per class and property in a file.

A property the `--to` version's class, or an ancestor, lists dynamically instead of in its metadata (`AnimationNodeBlendSpace2D.triangles` under 4.8) is written the same way without the warning, since that Godot still sets and saves it.

### GXT0009 Project version not carried

Warning. `Godot 4.9 has no bundled metadata; reading its unmarked files with 4.8` A file with no `x:Godot` marker is read with the Godot version its project's `project.godot` names in `config/features`. When the tool does not carry that version, or the `project.godot` cannot be read, the project's unmarked files are read with the newest version the tool carries. One line is printed per project in a run, naming its `project.godot`. A project that names no version reads with the newest version with no warning.

### GXT0010 Unknown theme type

Warning. `no theme of the project has a type 'Heder', so Godot ignores this theme type variation` `check` reads every theme of the Godot project (theme files, and those inside scenes, those under `addons/` included) and Godot's own default variations.

It prints this for a node whose `theme_type_variation` names a type none of them has, for a variation whose type has no base type (a node naming its own class is left alone), and for a type whose base is neither a Godot class nor a theme type. Fix the name, or give the type a `base_type`.

### GXT0011 Unused theme type

Warning. `no scene, theme or script names the theme type 'Spare'` A theme outside `addons/` declares a type that no node names, no other type is based on, and no string literal of a `.cs` or `.gd` file is.

A name held by any property of a node or resource, or by a connection's bound argument, counts, a theme item's own value left out. A [theme name](README.md#theme-names) such as `{Palette.blood}` counts too, on the type's own items as well. A type named after a Godot class, an extension's class or one of Godot's default variations is never listed. It is listed only when a path given to `check` is the project's folder or one above it. Remove the type, or name it where it is meant to apply.

### GXT0012 Theme types not compared

Warning. `this theme cannot be read, so the project's theme types are not compared` A binary theme (a `.theme` file, or a `.res` that a scene, a resource or `gui/theme/custom` names as a theme), a `.tres` or `.xres` that cannot be read or parsed or is empty or headerless, or a `gui/theme/custom` that names a binary file or a `uid://` no `.tres` or `.xres` of the project carries, means no theme type name of the project is reported.

A `project.godot` that cannot be read means the same, and prints `this file cannot be read, so the project's theme types are not compared` unless a `GXT0009` of the run already named it. A folder of the project that cannot be read prints `a folder of this project cannot be read, so its theme types are not compared`, and the run's exit code stays what its own files give.

When the project is checked as a whole, a scene outside `addons/` that cannot be read (a binary `.scn` included) prints `this scene cannot be read, so unused theme types are not listed`, and a `.cs` or `.gd` file there that cannot be read or is not UTF-8 text prints `this script cannot be read, so unused theme types are not listed`; only the first of them is named. Save the theme as `.tres` or `.xres`, or fix the file.
