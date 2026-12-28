# Theme types in the format: the rules

The core rules behind the grouped layout of [theme-format.md](theme-format.md), for GXAML-358 (group a theme's items by type). They come from a review of every site that reads, writes or walks a Theme. The `{Palette.blood}` references of GXAML-359 (named colors and sizes, and hex where it is exact) build on them.

## Where the data lives

`x:ThemeType` is a reader and writer view. An item's value stays in `XscnResource.Properties` under its Godot name (`T/colors/c`, `T/base_type`), as a flat `x:Prop` reads today, so every walker of `Properties` keeps working unchanged. Beside it, `XscnResource` holds a list of `XscnThemeType : XscnElement` records: the type's name, its leading and trailing comments and its span, and no value.

Rejected:

- **Types that hold their items**: a second home for values. The path rewriter, the reference walk, the save route, `upgrade`, the way back and the key and comment keeping would each compile without learning it and fail silently.
- **No record at all**: a comment before a type would have to sit on its first item, which forces that item to `x:Prop` and moves when the item is deleted.

## Invariants

1. **One home.** An item's value is only in `Properties`. The record holds no value.
2. **One name codec** with a closed table of kinds: `Colors`, `Constants`, `FontSizes`, `Fonts`, `Icons`, `Styles`, `Sounds`, and `Base`. A Godot name is **sayable** when it has exactly the shape `type/kind/item` or `type/base_type`, the type is not empty, the kind is known, the item is not empty and holds no dot, `Kind.item` is an XML name, and the parts compose back to the same name.
3. **Read-back.** An item is grouped only when its text reads back equal under its kind's fixed type (Color, int, Object, and StringName for `Base`). Any other stays an `x:Prop` with its full name.
4. **No repeats.** One element per type name, and an item an element holds is set nowhere else in the Theme. A breach is a read error, never last-wins.
5. **Order.** The way back lists a Theme's items in code-point order of their Godot names, whatever the order in the `.xres`, since Godot lists them so (`Theme::_get_property_list`, `scene/resources/theme.cpp`).
6. **One text.** A Theme's text is the same under every bundled metadata version, the marker aside.
7. **In place.** A sub-resource is written in its type only when it is used once, by a bare reference, on a sayable item of an object kind whose name is not repeated, and is on no cycle. Its id is made from the same place as today.
8. **Comments.** A type's comments live on its record, matched by type name; an item's on its property, matched by Godot name. A dropped one is reported (`GXC0117`).
9. **No new dotted keys.** No conversion mints an `x:Key` holding a dot, since the dot inside `{…}` belongs to item references; one a file already has is kept.

The conversion decides that a resource goes in place by predicting what the writer will do. Both ask one shared function, and a property-based test holds them together.

## Cases

| Input | Gives |
|---|---|
| A type name starting with a digit, or with a space, `-`, `.` or non-ASCII letters | Grouped: `Name` is an attribute value |
| An item name starting with a digit | Grouped (`Colors.0x`) |
| An empty type (`/colors/x`), four parts, an unknown kind, `T/base_type/x`, an empty item, an item with a dot or a character no XML name has | `x:Prop` |
| `Name=""`, no `Name`, or a `Name` holding `/` | Error |
| `Foo.x`, an undotted attribute other than `Name` and `Base`, any `x:` attribute | `GX0102`, with the newer-tool hint for a name the format does not have |
| The same attribute twice in one element | `GX0113` |
| One item as an attribute and a property element, as two property elements, in two elements, or in an element and an `x:Prop`; two elements with one `Name` | Error (`GX0125`) |
| One item in two `x:Prop`s | As today: both kept, last wins, written flat |
| A type with only `Base` | Grouped |
| A type with nothing in it | Reads, with a warning (`GX0126`): Godot stores nothing for it |
| `Base=""`, or `Base` on a built-in class | Kept as written; Godot judges it |
| A stored value of the wrong type (`T/colors/x = 5`, `T/base_type = "Label"` as a String, `T/colors/x = null`) | `x:Prop` with the exact text |
| A hand-written value that is not its kind's (`Colors.x="red"`, `Styles.x="5"`) | `GX0105` |
| A property element on `Colors`, `Constants`, `FontSizes` or `Base` | `GX0112` |
| `T/styles/x = null` | `Styles.x="{x:Null}"` |
| `T/sounds/x` under 4.7 metadata | The same text, with a warning (`GX0127`): Godot 4.7 has no theme sounds |
| A StyleBox used once on a sayable item | In place |
| A StyleBox used by two items, or once by an item and once inside another resource | `x:Resources`, `{Key}` at each use |
| A Theme in `x:Resources` or inline on a node | Grouped the same way; what it shares sits in the root table |
| `x:ThemeType` outside a Theme, or under an unknown class | `GX0111`; `GX0112` directly in a property element, as for `x:Prop` |
| An `x:Prop` with a fourth part (`T/colors/x/y`) beside an element's `T/colors/x` | Two names, no repeat |
| A child of `x:ThemeType` that is not its own property element | `GX0111` or `GX0112` |
| A comment before the element, before a property element, after the last child | The record's leading, the item's leading, the record's trailing |
| A comment before a flat `x:Prop` | Kept; the item stays an `x:Prop`, after its type's group |
| An `x:Key` holding a dot, read from a file | A warning (`GX0128`); it still resolves |

## What a save moves or drops

- The first save over a file of godot-xaml 0.7.0 moves once-used resources into their types. Their keys go; an entry's comments move with it to the in-place resource.
- A resource that becomes shared gets a key, and one that stops being shared loses it. Comments inside a property element that goes are dropped, reported.
- A type renamed in Godot's theme editor loses its comments, reported: nothing marks it as the same type.
- An uncommented `x:Prop` for a sayable item moves into its type.

## Parts

1. The reader: the model record, the codec, the vocabulary, `x:ThemeType` read into flat properties, the order on the way back.
2. The writer and the conversion: grouping, in-place resources, comment and key keeping, the goldens, and the proof in Godot.
3. The language server: completion, hover and links for `x:ThemeType`.
