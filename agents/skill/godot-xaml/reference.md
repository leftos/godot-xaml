# godot-xaml format, condensed

The full reference is [docs/format/README.md](../../../docs/format/README.md), with every value type in [values.md](../../../docs/format/values.md) and every code in [diagnostics.md](../../../docs/format/diagnostics.md).

The language server (diagnostics, formatting, hover, completions, go to definition on theme names, matching-tag highlight, tag auto-close and folding over LSP on stdin/stdout) is the native executable in `godot-xaml-ls-<version>-<rid>.zip` on each release, for win-x64, win-arm64, linux-x64, linux-arm64, osx-x64 and osx-arm64; see [editor support](../../../docs/guide/getting-started.md#editor-support).

## Elements

| Element | Where | What it is |
|---|---|---|
| `<ClassName Name="…">` | Anywhere a node goes | A node of a Godot class, by C# name |
| `<prefix:SceneName Name="…">` | Anywhere a node goes | An instance of `res://folder/SceneName.xscn`, where `xmlns:prefix="res://folder/"` is on the root |
| `<x:Instance Name="…" Scene="res://…">` | Anywhere a node goes, or the root (an inherited scene) | An instance named by path |
| `<x:Override Path="A/B" …>` | Direct child of an instance | Changes to the node `A/B` inside the instance; new child nodes nest in it |
| `<x:Connect Signal="…" To="…" Method="…" Flags="…" Binds='[…]' Unbinds="n" />` | Child of the emitter | A connection that is not the plain root-receiver case |
| `<x:Resources>` | First children of the root, after `x:Uids` | Shared sub-resources, each with `x:Key` |
| `<x:Uids><x:Uid Path="res://…" Value="uid://…" /></x:Uids>` | First child of the root | Uids of referenced files, maintained by the tools |
| `<x:Prop Name="godot/name" Value="value text" />` | Child of a node or resource | A property that cannot be an attribute |
| `<Owner.Property><Class … /></Owner.Property>` | Child of `Owner` | A sub-resource used once, inline |
| `<x:ThemeType Name="…" Base="…">` | Child of a `Theme` | The items of one theme type |

## Theme types

A `Theme` holds its items in one `x:ThemeType` per type: `Name`, `Base`, then items as `Colors`, `Constants`, `FontSizes`, `Fonts`, `Icons`, `Styles` or `Sounds` (Godot 4.8), a dot and the item's name. A resource one item uses is written in place as a property element:

```xml xres
<Theme xmlns:x="https://github.com/leftos/godot-xaml/format/1">
  <x:ThemeType Name="Card" Base="Button" Colors.font_color="#ffffff" Constants.h_separation="4">
    <x:ThemeType.Styles.normal>
      <StyleBoxFlat BgColor="#000000" />
    </x:ThemeType.Styles.normal>
  </x:ThemeType>
</Theme>
```

Where a color or a whole number goes in a `Theme`, `{Type.item}`, as `{Palette.blood}`, takes the value of the theme's own item. A color, constant or font size item looks in its own kind; any other color in the colors and any other whole number in the constants. godot-xaml 0.7.0 and older cannot read it. The rules are under [theme names](../../../docs/format/README.md#theme-names).

An item the element cannot say (a value of another type, a name with a dot, a comment before it) is an `x:Prop` with its Godot name (`Card/constants/h_separation`). Set each item once. godot-xaml 0.7.0 and older cannot read `x:ThemeType`. The rules are in [the format reference](../../../docs/format/README.md#theme-types-xthemetype).

## `x:` attributes on a node

`x:Groups="a, b"`, `x:Editable="True"` (an instance's children are editable), `x:Index`, `x:InstancePlaceholder="res://…"`, `x:NodePaths`, `x:Owner`, `x:OwnerUidPath`, `x:ParentIdPath`, `x:UniqueId`. Keep the ones a file has; add only `x:Groups` and `x:Editable` by hand.

## Values

| Property type | Write | Example |
|---|---|---|
| bool | `True`, `False` | `Visible="False"` |
| int, float | Number, no trailing `.0`; `inf`, `inf_neg`, `nan` | `ZIndex="2"`, `Rotation="1.5707964"` |
| enum, flags | C# member names, flags joined with `, ` | `MouseFilter="Ignore"`, `SizeFlagsHorizontal="ExpandFill"` |
| String, StringName | The text, unquoted | `Text="[b]{0}[/b]"` |
| NodePath | The bare path | `RemotePath="../Hero"` |
| Vector2/3/4, Vector2i/3i/4i | Components joined with `, ` | `Position="32, 16"` |
| Color | `#rrggbb` or `#rrggbbaa` (opacity last) where exact, else four floats; a save writes hex by that rule, in value text too | `Modulate="#ff8000"`, `Modulate="1, 0.5, 0, 1"` |
| Resource | `res://…`, `{Key}`, `{x:Null}` | `Texture="res://art/hero.png"` |
| Everything else | Godot value text | `Transform="Transform2D(1, 0, 0, 1, 10, 20)"`, `Points="PackedVector2Array(0, 0, 32, 0)"` |
| Script properties, `metadata/…`, `shader_parameter/…` | Godot value text, strings quoted | `title='"Main menu"'`, `Metadata.tab='0'` |

A Godot property with a `/` in its name is a dotted attribute: `ThemeOverrideColors.font_color="#ffffff"`, `Metadata.tab_index="0"`.

Hex is read as `#rgb`, `#rgba`, `#rrggbb` or `#rrggbbaa` in either case. A save never rounds a color to fit it, `PackedColorArray` stays floats, and a `.tscn` never holds it. godot-xaml 0.7.0 and older cannot read hex in an attribute or an `x:Prop`: with a project pinned there, write four floats.

`godot-xaml snap-colors <paths>` moves a color within rounding of a hex color (six decimals, as Godot's text holds it) onto hex, rounds its opacity to the nearest step, and names each color it leaves; `--check` changes nothing and exits 1 when a color would move.

A line break inside a value is `&#10;`.

## A scene with an instance, an override, a shared resource and signals

```xml xscn
<Control
    xmlns:x="https://github.com/leftos/godot-xaml/format/1"
    xmlns:ui="res://ui/"
    Name="Hud"
    Script="res://ui/hud.gd">
  <x:Resources>
    <StyleBoxFlat x:Key="Panel" BgColor="0.1, 0.1, 0.1, 0.8" />
  </x:Resources>
  <PanelContainer Name="Top" ThemeOverrideStyles.panel="{Panel}">
    <Label Name="%Score" Text="0" />
  </PanelContainer>
  <PanelContainer Name="Bottom" ThemeOverrideStyles.panel="{Panel}" />
  <ui:PauseMenu Name="Pause" Visible="False">
    <x:Override Path="Buttons/Resume" Text="Back to game" />
  </ui:PauseMenu>
  <Button Name="Menu" Pressed="OnMenuPressed" Text="Menu">
    <x:Connect Signal="Pressed" To="Pause" Method="show" Flags="Deferred" />
  </Button>
</Control>
```

## Codes you will meet

| Code | Meaning | Fix |
|---|---|---|
| GX0001 | Not well-formed XML | Fix the XML at the position given |
| GX0103 | Undeclared prefix | Declare `xmlns:p="res://folder/"` on the root |
| GX0104 | A node has no `Name` | Add one |
| GX0105 | A value is not text of its type | Write it in the form above; never `ExtResource(…)` |
| GX0106 | Not a member of the enum | Use one of the names the message lists |
| GX0107 | Unknown class (warning) | Check the tag is the class's C# name; a GDExtension class is fine |
| GX0108 | Missing attribute | `x:Override` needs `Path`, `x:Resources` entries need `x:Key` |
| GX0111 | Element in the wrong place | Tables on the root only; no nodes inside a resource |
| GX0112 | Bad property element | Name it `<ParentTag.Property>` and give it one resource |
| GX0122 | The 4.8 betas' scene format: `x:Scene`, or nodes inside a `PackedScene`; reported once per file | Delete `x:Scene`; move the nodes into their own `.xscn` and refer to it with `Resource("res://…")` |
| GX0124 | A capitalised name that is no property of the class, on an element with no script (warning) | Fix the name, or set `Script` if a script declares it |
| GX0125 | A theme type with two elements, or an item set twice | Merge them, or remove one value |
| GX0126 | An `x:ThemeType` with only a `Name` (warning) | Give it an item or a `Base`, or remove it |
| GX0127 | A `Sounds` item before Godot 4.8 (warning) | Remove it, or use 4.8 |
| GX0128 | An `x:Key` holding a dot (warning) | Rename it, and each `{Key}` |
| GX0129 | A `{Type.item}` theme name with no item, an item of another type, or names that form a ring | Set the item in the Theme, or write the value out |
| GXC0102 | `{Key}` names no `x:Resources` entry; shown on a Godot load, not by `check` | Add the entry or fix the key |
| GXP0006 | A path a script builds was not rewritten | Edit the script by hand |
| GXT0006 | `upgrade`: a file's `x:Godot` marker names neither `--from`'s version nor `--to`'s | Fix or drop `--from` |
| GXT0007 | `upgrade`: a file has no marker and no `--from` was given | Pass `--from` with the version it was written with |
| GXT0008 | `upgrade` (warning): a property the `--to` version lacks, kept as a script property with its value text; none for one that version still lists dynamically | Review or replace it by hand |
| GXT0010 | `check` (warning): a theme type variation or base type that no theme of the project and Godot do not have, so Godot ignores it | Fix the name, or give the type a `base_type` |
| GXT0011 | `check` (warning), on the whole project: a theme type nothing names | Remove it, or name it where it is meant to apply |
| GXT0012 | `check` (warning): a file cannot be read, so theme types are not compared or unused ones not listed | Save a binary theme as `.tres` or `.xres`, or fix the file |
