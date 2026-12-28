# Themes as easy to read as scenes

Design for GXAML-357 (themes as easy to read as scenes) and its first two parts, GXAML-358 (group a theme's items by type) and GXAML-359 (named colors and sizes, and hex where it is exact).

## Decided

- **Layout**: the grouped layout below, one `x:ThemeType` element per type.
- **Hex**: written only where it reads back to the very same floats, for every color in scenes and resources, plus a command run once that moves near-hex colors onto their hex value. The command lists what it would move, takes `--check`, and names the colors it leaves.
- **A palette color changed in Godot**: the items that pointed at it follow it. An item that still holds the old palette color keeps its name at the save and takes the new color in the file, and in the open theme where the save is over its own file or takes over the paths ([`DECISIONS.md`](../DECISIONS.md), "Canonical formatting on save").
- **Opacity**: the last two hex digits, as Godot writes it (`#0e151ceb`). The command also moves an opacity between two of the 256 steps to the nearest one (0.92 to 0.9216). Until it is run, such a color stays four floats.
- **Names**: a reference to one of the theme's own items, such as `{Palette.blood}`.

The sections below hold the evidence and the options that were weighed.

The excerpts and figures come from world-of-intrigue's theme on its branch `feat/new-interface`: 314 theme types, 1,589 items, 180 inline resources.

## The flat layout

In the flat layout, each item of a theme type is its own `x:Prop`, and each StyleBox sits in `x:Resources` even when one item uses it. Converted that way, the theme grows from 3,912 lines of `.tres` to 4,583 lines of `.xres`.

```text
<x:Prop Name="AcceptBacklashLead/base_type" Value='&amp;"Label"' />
<x:Prop
    Name="AcceptBacklashLead/colors/font_color"
    Value="Color(0.905882, 0.92549, 0.937255, 1)" />
<x:Prop Name="AcceptBacklashLead/font_sizes/font_size" Value="20" />
<x:Prop
    Name="AcceptBacklashLead/fonts/font"
    Value='Resource("res://Fonts/BarlowSemiCondensed/BarlowSemiCondensed-SemiBold.woff2")' />
```

## The grouped layout

One `x:ThemeType` element per type. Its items are dotted attributes, as a control's own overrides already are (`ThemeOverrideColors.font_color`), and a StyleBox used once is written in place.

```text
<x:ThemeType
    Name="AcceptBacklashLead"
    Base="Label"
    Colors.font_color="0.905882, 0.92549, 0.937255, 1"
    FontSizes.font_size="20"
    Fonts.font="res://Fonts/BarlowSemiCondensed/BarlowSemiCondensed-SemiBold.woff2" />
<x:ThemeType
    Name="AcceptLedgerColumn"
    Base="Button"
    Styles.disabled="{StyleBoxEmpty10}"
    Styles.focus="{StyleBoxFlat10}"
    Styles.hover_pressed="{StyleBoxFlat43}"
    Styles.normal="{StyleBoxEmpty10}"
    Styles.pressed="{StyleBoxFlat43}">
  <x:ThemeType.Styles.hover>
    <StyleBoxFlat
        BorderColor="0.419608, 0.478431, 0.517647, 1"
        BorderWidthTop="2"
        ContentMarginBottom="8"
        ContentMarginLeft="10"
        ContentMarginRight="10"
        ContentMarginTop="10"
        DrawCenter="False" />
  </x:ThemeType.Styles.hover>
</x:ThemeType>
```

The whole theme becomes 4,303 lines and 161 KB, from 4,583 lines and 211 KB. The gain is that a type reads as one block; the file is not much shorter, since each StyleBox property keeps a line of its own.

What follows from it:

- Every Theme is written this way, by a conversion and by a save. The flat form still reads.
- godot-xaml 0.7.0 and older cannot read a theme written this way, so a project updates all its godot-xaml tools together.
- The first save over a flat theme moves the comments of the `x:Resources` entries that go into their type along with them.
- An item the layout cannot say, such as one whose value is not of its kind's type, stays an `x:Prop`.

## Hex colors

The request was hex only where it reads back to the very same floats. In this theme that is 1 of 99 distinct colors. The others were stored with six decimals: `0.352941` is not the float that `#5a` gives, which is `0.3529412`. 93 of the 99 are that close to a hex color.

- **Exact only**: the rule as asked. This theme keeps its floats, and a color picked in the editor from now on shows as hex.
- **Exact, and a one-time clean-up**: the same rule, plus a command that moves each color within six-decimal rounding onto its hex value. The change is under one millionth per channel, so nothing looks different, and it happens only when asked for.

## Named colors

Godot stores no names for values. The theme already names its colors itself, though, as items of a type called `Palette`: `Palette/colors/blood`, `Palette/colors/cold`.

- **Refer to the theme's own items**: `Colors.font_color="{Palette.blood}"`. The names are ordinary theme items, so Godot keeps them and C# can read them. A save writes the reference again where the previous file had it and the item holds the named item's old or new value; otherwise it writes the plain value.
- **A separate list**: `x:Color` entries in `x:Resources`. The names exist only in the `.xres`, so a conversion back to `.tres`, a Save As or a save over a broken file loses them.

Today 175 of 423 color items outside `Palette`, and 78 of 244 StyleBox colors, equal a `Palette` entry. The rest need a name added to `Palette` first.

The same reference would serve constants and font sizes (`{Interface.badge}`).
