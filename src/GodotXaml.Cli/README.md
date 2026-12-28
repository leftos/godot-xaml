# godot-xaml

The `godot-xaml` command-line tool checks, converts, formats and upgrades Godot scenes and resources written as XAML, and moves their near-hex colors onto hex.

## Install

Install it as a local tool pinned to the same version as the addon:

```sh
dotnet new tool-manifest
dotnet tool install GodotXaml.Cli --version <version>
```

`dotnet new tool-manifest` is needed only when the project has no `.config/dotnet-tools.json`. A local install runs the commands below as `dotnet godot-xaml <verb>`; a global install (`dotnet tool install -g GodotXaml.Cli`) runs them as `godot-xaml <verb>`.

Dotnet writes `.config/dotnet-tools.json` with CRLF line endings and no final newline. A repository that enforces LF will see its hooks change that file; commit it as the hooks leave it.

## Check

```sh
godot-xaml check <path>... [--warnings-as-errors] [--metadata <file>]
```

Each path is a `.xscn` or `.xres` file, or a folder searched recursively for both. `--metadata <file>` selects the Godot metadata file, which reads every file; the default is the bundled metadata a file's `x:Godot` marker names, else the version its project's `project.godot` names in `config/features`, else the newest bundled version. A project naming a version the tool does not carry warns `GXT0009` once and reads with the newest.

A file whose text is not UTF-8 is refused, so it is never misread: a file holding a NUL byte, BOM-less UTF-16 text included, prints `<path>: not UTF-8 text.` and exits 2. A folder given as `--metadata` prints `<path>: is a folder, not a metadata file.` and exits 2, for `check`, `format`, `snap-colors` and `convert`.

`check` also reads the whole Godot project each path is in or holds, and compares its theme type names.

It warns about a `theme_type_variation` or a base type that no theme of the project and Godot itself do not have ([`GXT0010`](../../docs/format/diagnostics.md#gxt0010-unknown-theme-type)), a theme type nothing names ([`GXT0011`](../../docs/format/diagnostics.md#gxt0011-unused-theme-type)), and a file that keeps the comparison from being made ([`GXT0012`](../../docs/format/diagnostics.md#gxt0012-theme-types-not-compared)).

Any theme of the project counts: `check` does not follow which theme reaches a scene. Types under `addons/` count as known and are never listed as unused. A file in no project gets no theme warnings. [Limitations](../../docs/guide/limitations.md#projects) lists what the comparison cannot see.

The theme warnings are about the given files only, the `.tscn` and `.tres` files of a given folder included. Unused types are listed only when a given path is the project's folder or one above it.

A path whose file name starts with `-` would read as an option (`check -x.xscn` prints `Unrecognized command or argument '-x.xscn'.` and exits 2); write it with a leading `./`, as in `godot-xaml check ./-name.xscn`, or after `--`: every token after the first `--` is a path, for `check`, `format`, `snap-colors` and `convert`, so `godot-xaml check -- -x.xscn` checks that file.

An `@` is part of the path, never a response file: `godot-xaml check @resp.xscn` checks the file named `@resp.xscn`.

Each problem is one line, in the form editors and CI read:

```text
ui/main.xscn(2,4): error GX0104: <Label> has no Name; every node needs one.
```

The last line is the summary:

```text
1 file(s) checked, 1 error(s), 0 warning(s)
```

The exit code is 0 when no file has an error, 1 when one does, and 2 for a usage error, a path that cannot be read, or a file that is not UTF-8 text. `--warnings-as-errors` also exits 1 when there is any warning.

## Convert

```sh
godot-xaml convert <path>... [--force] [--metadata <file>]
godot-xaml convert --project <root> [--back] [--nobackup] [--force] [--metadata <file>]
```

Each path is a `.tscn`, `.tres`, `.xscn` or `.xres` file, or a folder searched recursively for all four. Each file is converted the other way (`.tscn` to `.xscn`, `.tres` to `.xres`, and back) and written beside its source, which stays:

```text
ui/main.tscn -> ui/main.xscn
```

New resource ids on the way back are minted from the file's `res://` path, so the same project converts to the same ids wherever it is checked out; a file with no `project.godot` above it is seeded from its full path.

On the way back, a resource whose script is a global class gets `script_class="<Class>"` in its `.tres` header, read from the project's `.godot/global_script_class_cache.cfg` (the editor's scan or `godot --headless --import` writes it), or from `godot/global_script_class_cache.cfg` when `project.godot`'s `[application]` section sets `config/use_hidden_project_data_directory=false`. A project with no readable cache, or a file in no project, gets no `script_class` and the warning `GXC0106`; a script the cache does not list gets neither.

A file's uid moves with it: a `.tscn` header's `uid` is written to the new file's `.uid` sidecar (`main.xscn.uid`), and an `.xscn` with a sidecar gets that uid in the `.tscn` header.

An output that already exists, or its `.uid` sidecar, is refused, and nothing is written for that file:

```text
ui/main.tscn: ui/main.xscn exists (use --force)
```

`--force` overwrites for that run. To overwrite always, put a `godot-xaml.json` in the repo (the first one found walking up from the working directory is used):

```json
{ "convert": { "overwrite": true } }
```

Both files of a pair given in the same run (`main.tscn` and `main.xscn`) are refused, even under `--force`, so a run never converts a file onto its own source: `ui/main.tscn: ui/main.xscn is also being converted`.

Every reference a converted file makes to another file converted in the same run is rewritten in the output, so a scene that instances `res://ui/button.tscn` says `res://ui/button.xscn` instead: instance and inherited scene paths, file properties, `Resource("res://…")` in value text, `<x:Uids>` paths and `x:InstancePlaceholder`.

Files are grouped by their nearest `project.godot`, and a reference is rewritten only within its own project. A reference to a file that was not converted stays as it is.

A reference to a converted file from a scene or resource the run does not write — including a source it refused or could not convert — is left as it is and warned about, with its file, line and column (`warning GXP0002`). The message says whether the reference carries a uid of its own — an `ext_resource`'s `uid` attribute, an `.xscn` or `.xres` `<x:Uids>` entry for its path, or a `uid://` in the same `Resource(…)` call — which keeps the reference resolving once the source is removed.

A folder holding its own `project.godot` is another project, and a folder whose name starts with `.` or that holds a `.gdignore` is not part of the project's resources; none of them is scanned. Nor is `godot/` directly under the root when the project sets `application/config/use_hidden_project_data_directory=false`, since it is then Godot's data folder. Nor are the `bin` and `obj` folders directly beside a `.csproj`, for any file kind.

The project's `.gd` and `.cs` scripts and its `project.godot` are scanned too, and never written. A string literal that is exactly a converted path is warned about (`warning GXP0002`): `refers to res://ui/button.tscn, which this run converts to res://ui/button.xscn; no uid on this reference; it breaks once the source is removed`.

A converted path inside a longer string is warned about and not rewritten (`warning GXP0006`: `holds …, which this run converts to …, inside a longer string; it is not rewritten`), and so is a literal ending in an extension the run converts, since a path built from it is not rewritten (`warning GXP0006`: `ends in .tscn, and this run converts such files to .xscn; a path built from it is not rewritten`).

A file prints at most three `GXP0006` lines; the fourth line stands for the rest (`warning GXP0006: and {n} more like it in this file; none is rewritten`), and the summary counts each of them.

Inside `addons/`, which the run never edits, the messages say so: `ends in .tscn; this run converts such files to .xscn but edits nothing under addons/, so a path built from it is not rewritten` and `holds …, which this run converts to …, inside a longer string; addons/ is not edited, so it is not rewritten`. Comments are skipped. These warnings are counted in the summary line and do not change the exit code. A `--project` run does not scan the addon's own folder, `addons/godot_xaml/`, whose files name the extensions it converts on purpose.

`export_presets.cfg`, `.gdextension` files, `.import` files, other `.cfg` files and `.csproj` files are not scanned.

A script that cannot be read, is refused access, or is not UTF-8 text is reported on its own line (`<path>: cannot be read.`, `<path>: access denied.`, `<path>: not UTF-8 text.`).

An output that cannot be written is counted as an error and the run goes on with the rest. A file the run does write that refers to that output's new path — quoted, or through an instance written as a namespace tag — is then warned about once (`warning GXP0005`), with a location when the path itself appears in the file, since the reference names a file the run never wrote; the old file is still there.

The source is kept, so it still carries the uid its output now has, and the run warns about it (`warning GXP0003`) until the source is removed. A source with no `project.godot` above it is converted with its references as they are, and warned about (`warning GXP0001`). Text the rewriter cannot change, such as a path in a value it could not parse, is warned about (`warning GXP0004`). Warnings do not change the exit code.

A problem with a file is one line, and that file is not written: a `.tscn` the reader cannot read (`error GXT0001`, with its line and column), a document the conversion cannot write (`error GXT0002`), a `.tres` holding a scene or a `.tscn` holding a resource (`error GXT0003`), or a conversion issue (`error GXC…` or `warning GXC…`, with where it is). The other files go on. The last line is the summary:

```text
3 converted, 1 refused, 1 error(s), 0 warning(s)
```

The exit code is 0 when every file converted, 1 when one had an error or was refused, and 2 for a usage error, a file that cannot be read or written, or a `godot-xaml.json` that is not valid.

### Converting a whole project

`--project <root>` converts every `.tscn` and `.tres` under the root to `.xscn` and `.xres`, or with `--back` every `.xscn` and `.xres` to `.tscn` and `.tres`, rewriting references the same way both ways. It takes no paths, and `--back` and `--nobackup` are valid only with it. Unlike a plain run, it also edits the scripts and `project.godot`, and removes the originals.

The walk skips `<root>/addons` (the root's own only; there is no flag to include it), `.godot/` and every other folder whose name starts with `.`, `godot/` directly under the root when the project sets `application/config/use_hidden_project_data_directory=false`, every folder holding a `.gdignore`, a folder with its own `project.godot`, `bin` and `obj` beside a `.csproj`, and folder links and junctions.

The script walk that edits files skips the same folders. The warning scan that follows still reads scripts and scenes under addons/ and in linked folders, so it can warn about a file the run never edits.

A forward run leaves as text the files Godot loads before any addon exists, since it has no loader for `.xscn` or `.xres` yet. Those are the files named by the settings `gui/theme/custom`, `gui/theme/custom_font`, `audio/buses/default_bus_layout`, `display/mouse_cursor/custom_image`, `rendering/environment/defaults/default_environment` and `internationalization/locale/translations`.

For `audio/buses/default_bus_layout`, that is its default `res://default_bus_layout.tres` unless an untagged key sets it, when that file exists. The run also leaves every `.tres` or `.tscn` those files reach through their `ext_resource` entries, by uid first.

A `.gd` or `.cs` script that a left file attaches is read too: any string literal holding a `res://` or `uid://` path to an existing source is a reference, followed through scripts transitively (a cycle is named once). `.cs` is followed as a conservative choice: a C# load runs after the addon's loaders exist, but a wrongly left file only stays text, while a wrongly converted one breaks the game.

A `uid://` value is resolved from the sources' headers, and a feature-tagged key (`gui/theme/custom.mobile`) counts. A `uid://` that names no file leaves nothing and prints nothing. A named file outside the run's sources, such as one under `addons/`, is followed but not named. `override.cfg` is not read. Each left file is one line, not counted in the summary:

```text
{path}: left as text: Godot loads it before any addon (gui/theme/custom)
{path}: left as text: Godot loads it before any addon (through res://ui/theme.tres)
{path}: left as text: Godot loads it before any addon (through res://s.gd)
{script}: its references were not followed: {reason}
```

The last form names a file or script (by its full path) that cannot be read or parsed: what it references may still convert.

A left file is not read, converted, renamed, backed up or removed, and no reference to it is rewritten. A project whose only files are left ends at `{root}: no .tscn or .tres files to convert`. `--back` leaves nothing.

The run is all or nothing, in this order:

1. Plan and stage: every refusal and conversion is checked first, and each output (with its `.uid`) is written to `<root>/.godot-xaml-staging/<stamp>-<8 hex>/`, which is removed when the run ends.
2. If any source failed, nothing else happens: the project is as it was, every error is listed, and the run prints `{root}: warning GXP0007: nothing changed: {n} source(s) were not converted; the project is as it was` and exits 1 (2 on an I/O failure in the plan).
3. Otherwise the originals are backed up to `<root's parent>/.godot-xaml-backup/<project name>/<UTC yyyyMMdd-HHmmss>[-N]/`, beside the project so no scan of the project finds the copies, each at its path under the root, together with their `.uid` files, each script or `project.godot` to be edited and each output `--force` overwrites, unless `--nobackup`. The line is `{n} file(s) backed up to {folder}`. `<root's parent>/.godot-xaml-backup/<project name>/` holds a `.gitignore` of `*` (unless one is there), so git leaves the backup out when the parent is inside a repository; backups are never deleted by the tool, so they pile up, one folder per run, until deleted by hand. A project with no folder above it (a drive root, `/`, a share root) is backed up inside itself, to `<root>/.godot-xaml-backup/<stamp>[-N]/`, and the line reads `{n} file(s) backed up to {folder}, inside the project, which has no folder above it`. A backup folder that cannot be written fails the run before anything changes (`{backup folder}: cannot be backed up.`, exit 2). The walk skips dot folders, so a backup an older version left inside a project is not converted. `--back` and `upgrade` back up the same way.
4. Each staged output moves into place (`{source} -> {output}`), each script and `project.godot` that names a converted file is edited (`{path}: {n} path(s) rewritten`), and the originals and their `.uid` files are removed (`{n} original(s) removed`). The reference scan then runs.

The plan refuses, with nothing changed:

- a read-only source, `.uid` or overwritten output, judged by a link's own attribute, since the move and delete act on the link (outside Windows a link has none, so it is never read-only);
- a read-only script, judged by a link's target, since the edit writes through it;
- a link that cannot be followed (`{source}: {path} cannot be resolved`);
- a folder at an output path, even with `--force`;
- two sources with one output (`{source}: another source also converts to {output}`, in a plain run too);
- and a script that cannot be read.

A script that is not UTF-8 is warned about (`warning GXP0008`: `not UTF-8 text; not scanned or edited`) and the run goes on. A raw interpolated C# literal whose new value holds a brace, and a GDScript `r"…"` whose new value ends in `\`, are left as they are and warned about as `GXP0002`. `GXP0003` is never printed in a project run.

A failure after the first move stops the run at that step, skips the reference scan and exits 2, with one of these on stderr: `{root}: the project is part converted; restore it from {backup folder}`, or, under `--nobackup`, `{root}: the project is part converted, and --nobackup kept no copy`. Nothing is rolled back.

A project with no files to convert prints `{root}: no .tscn or .tres files to convert` (`.xscn or .xres` with `--back`), then the summary line, and exits 0 with no backup made.

Usage errors, all exit 2: `convert needs a path or --project.`, `--project takes no paths.`, `--back needs --project.`, `--nobackup needs --project.`, and `{root}: no project.godot in this folder.`

## Format

```sh
godot-xaml format <path>... [--check] [--metadata <file>]
```

Each path is a `.xscn` or `.xres` file, or a folder searched recursively for both. Each file is rewritten in place in the canonical layout, and each one that changed is named:

```text
formatted ui/main.xscn
1 of 14 file(s) changed
```

`--check` changes nothing: it names each file that would change (`ui/main.xscn: not canonical`) and exits 1 when any would, for CI and hooks.

A file with an error is printed in `check`'s form and left as it is. The exit code is 0 when nothing failed (and, under `--check`, nothing would change), 1 otherwise, and 2 for a usage or I/O error.

## Snap colors

```sh
godot-xaml snap-colors <path>... [--check] [--metadata <file>]
```

A color is written as [hex](../../docs/format/values.md#colors) only where hex holds it exactly. Godot's text, and a file saved before hex, hold a color at six decimals (`0.352941`), which hex does not hold exactly, so it stays four floats. `snap-colors` moves such a color onto its hex color; it is meant to be run once, and no save does it.

Each path is a `.xscn` or `.xres` file, or a folder searched recursively for both. A color moves when its red, green and blue are each within 0.000001 of a step of 255 (`n/255`) and its opacity is from 0 to 1. The opacity goes to the nearest of the steps from 0 to 255, however far that is: `0.92` becomes `0.9216`, written as the last two digits `eb`.

Any other color that hex does not hold exactly is left whole and named. So is a color in a dictionary key, when moving the keys would make two of them one. `PackedColorArray`, strings and `.tscn`/`.tres` files are never touched.

A color written as a [theme name](../../docs/format/README.md#theme-names) moves with the item it names and gets no line of its own: the item's line stands for it, and the name stays.

Each such color is one line, with the position of the element that holds it and the property's Godot name (`Binds` for a connection's bound argument), and a summary ends the run:

```text
ui/main.xscn(4,4): modulate: 0.352941, 0.352941, 0.352941, 1 -> #5a5a5a
ui/main.xscn(6,6): self_modulate: 1, 1, 1, 0.92 -> #ffffffeb
ui/main.xscn(8,6): modulate: 0.5, 0.5, 0.5, 1 left, no hex color is that close
2 color(s) moved in 1 file(s), 1 left
```

A file is rewritten only when a color in it moved, and then in the layout `format` writes. `--check` changes nothing: it prints the same lines, with `would move` in the summary, and exits 1 when a color would move, for hooks and CI.

A file with an error is printed in `check`'s form and left as it is. The exit code is 0 when nothing failed (and, under `--check`, no color would move), 1 otherwise, and 2 for a usage or I/O error. A color that is left never makes the run fail.

## Upgrade

```sh
godot-xaml upgrade --to <version> [--from <version>] [--check] <project>
```

The project is a folder holding `project.godot`. Every `.xscn` and `.xres` under it, found by the walk `convert --project` makes, is read with the metadata of the Godot version it was written with and written canonically with `--to`'s, stamping `x:Godot="<to>"`.

A file already marked with `--to`'s version is read, so an error in it still counts, but is left byte for byte, layout included, with or without `--from`; [`format`](#format) lays a file out. The walk leaves `addons/` out, as `convert --project` does: an addon's files keep their marker, and every host still reads them by it.

- `--to <version>` (required): the version the files are moved to.
- `--from <version>`: the version a file with no `x:Godot` marker was written with. A marked file is read with its marker's version; a marker that names neither `--from`'s version nor `--to`'s is an error (`GXT0006`), and an unmarked file with no `--from` is an error (`GXT0007`). A marker naming a version the tool does not carry is an error (`GXT0004`).
- `--check`: changes nothing; names each file that would change and exits 1 when any would.

Both versions must be ones the tool carries; any other is a usage error naming the carried versions: `--to 4.9: this tool carries no metadata for Godot 4.9; it carries 4.7, 4.8`.

A property the `--to` metadata no longer has is kept as a script property, an attribute under its Godot name holding its Godot value text (`legacy_text='"old"'`), and warned about once per class and property in a file (`GXT0008`). A file that does not read cleanly with its version is printed in `check`'s form.

One the `--to` version's class, or an ancestor, lists dynamically (`AnimationNodeBlendSpace2D.triangles` under 4.8) is written the same way with no warning, since that Godot still sets and saves it.

The run is all or nothing. With an error in any file nothing changes: the errors are printed with the summary, and the exit code is 1. Otherwise each file whose text changes is staged, the originals are backed up beside the project, to `<root's parent>/.godot-xaml-backup/<project name>/<stamp>/` (as `convert --project` does), and the upgraded files moved in; a file whose text does not change is not written:

```text
2 file(s) backed up to /.godot-xaml-backup/game/20261104-120000
/game/ui/main.xscn: upgraded
/game/ui/menu.xscn: upgraded
2 of 14 file(s) upgraded, 1 warning(s)
```

Under `--check` each changed file is named as `{path}: would upgrade` and the summary reads `{n} of {m} file(s) would upgrade, {w} warning(s)`.

A failure after the first move stops the run and exits 2, with `{root}: the project is part upgraded; restore it from {backup folder}` on stderr. The exit code is 0 when every file upgraded (or, under `--check`, none would change), 1 for an error in a file or a file that would change under `--check`, and 2 for a usage or I/O error.
