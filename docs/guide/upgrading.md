# Upgrading to a new Godot version

Each `.xscn` and `.xres` records, in the `x:Godot` marker on its root, the Godot version whose metadata it was written with. Opening a project in a newer Godot changes nothing in its `.xscn` and `.xres` files.

The editor saves a file with the running Godot's metadata and restamps its marker, as Godot resaves a `.tscn` in its own version, so a project upgrades file by file as files are saved (an older editor restamps a newer file the same way). `godot-xaml upgrade` moves a project to another version's metadata, and it moves every file at once. Every option and message is in [the CLI reference](../../src/GodotXaml.Cli/README.md#upgrade).

## When to run it

Run it when a godot-xaml release bundles the metadata of a newer Godot version and its notes say that version changes how a file reads. Update the addon and the CLI to that release first ([Getting started](getting-started.md)); the CLI carries only the versions its release bundles.

## The command

```sh
godot-xaml upgrade --to 4.8 --check path/to/game
godot-xaml upgrade --to 4.8 path/to/game
```

Pass `--from` with the version the unmarked files were written with when any file has no `x:Godot` marker; files that godot-xaml 0.4.0 or older wrote have none. A file already marked with the `--to` version is left alone, so `--from 4.7 --to 4.8` upgrades the rest, and running it again finds nothing to do. To list the unmarked files, run this in the project's folder:

```sh
git grep -L 'x:Godot' -- '*.xscn' '*.xres' ':!addons'
```

It reads only the files Git tracks, so commit first.

Run `--check` first. It writes nothing, names each file that would change and exits 1 when any would. Commit, or have a clean working tree, before the second run.

The run reads every `.xscn` and `.xres` under the project with the metadata its `x:Godot` marker names, and writes it canonically with the `--to` version's, stamping the new marker. It is all or nothing: with an error in any file nothing changes. Before it moves a file in, it copies the originals to `.godot-xaml-backup/<project name>/<time>/` in the folder above the project, which Git ignores. A file already marked with the `--to` version, or whose text would not change, is not rewritten.

It skips what `convert --project` skips, including the project's top-level `addons/`. An addon's files keep their marker, and every host still reads them by it.

## Themes grouped by type

A save, a conversion and `godot-xaml format` write a `Theme`'s items in [`x:ThemeType`](../format/README.md#theme-types-xthemetype) elements. godot-xaml 0.7.0 and older cannot read such a file, so update the `GodotXaml.Core` package, the addon, the command-line tool and the language server together, before anyone saves a theme. A file with its items in `x:Prop` elements still reads.

## Colors written as hex

A save, a conversion and `godot-xaml format` write a color as [`#rrggbb` or `#rrggbbaa`](../format/values.md#colors) where hex holds it exactly. godot-xaml 0.7.0 and older cannot read hex in an attribute or an `x:Prop`, so update all your godot-xaml tools together, before anyone saves a file. A color written as four floats still reads.

A color saved before hex, or copied from Godot's text, holds six decimals (`0.352941`), which hex does not hold exactly, so a save keeps it as four floats. To move such colors onto hex, run [`godot-xaml snap-colors`](../../src/GodotXaml.Cli/README.md#snap-colors) once on the project folder, after every tool reads hex. `--check` lists what it would move and changes nothing.

## What the diagnostics mean

- **`GXT0006`**: a file's marker names neither the `--from` you passed nor the `--to` version. Fix `--from`, or leave it out.
- **`GXT0007`**: a file has no marker and you passed no `--from`. Pass `--from` with the version the unmarked files were written with.
- **`GXT0008`**: a property the `--to` version no longer has. The run keeps it as an attribute under its Godot name holding its value text (`legacy_text='"old"'`), the form a script property has, and warns once per class and property in a file. Read the warnings: each names a property to review or replace by hand. A property the newer Godot still sets and saves but no longer registers as a fixed one (`AnimationNodeBlendSpace2D.triangles` in 4.8) is written the same way and not warned about.
- **`GXT0004`**: a marker names a version the tool does not carry. That file is an error, so nothing is upgraded.

See [the diagnostics](../format/diagnostics.md#gxt0006-marker-disagrees-with---from) for each message.

## Moving to Godot 4.8

For a Godot 4.7 project that has godot-xaml installed. In the commands, `<project>` is the project's folder and `godot` is the editor binary of the version the step is on.

1. **Commit.**
2. **Update godot-xaml while still on 4.7**, every part to the same release:
   - the `GodotXaml.Core` version, in the `.csproj` or in `Directory.Packages.props`;
   - `addons/godot_xaml/`: delete the old folder and unzip the new one;
   - the command-line tool: `dotnet tool update GodotXaml.Cli --version <version>` (add `-g` for a global install);
   - the language server, if you use it: the executable from the same release.
3. **Build, then import**, and commit:

   ```sh
   dotnet build
   godot --headless --path <project> --import
   ```

   Without the build, the editor keeps running the old addon and says nothing.
4. **Open the project in Godot 4.8.** Godot rewrites some of your files:
   - the `.csproj`: its Sdk line becomes `Godot.NET.Sdk/4.8.0`, attributes written over several lines are joined, and a `.csproj.old` appears beside it. Delete the `.old` file, or restore your layout from it and change only the Sdk line;
   - `project.godot`: `config/features` says `"4.8"`, and entries such as input events may be laid out differently;
   - `.import` files: new keys at their defaults, for the assets Godot imports again (all of them in a fresh checkout).
5. **Raise the Sdk to `Godot.NET.Sdk/4.8.0`** by hand in any other Godot C# project the game references; otherwise the build warns `MSB4240`.
6. **Build and import again**, with the two commands of step 3 and the 4.8 binary.
7. **Upgrade the files (optional), before saving any scene in 4.8**, so that the diff holds only what the tool wrote:

   ```sh
   dotnet godot-xaml upgrade --from 4.7 --to 4.8 --check <project>
   dotnet godot-xaml upgrade --from 4.7 --to 4.8 <project>
   ```

   A global install runs it as `godot-xaml`. It stamps each file with `x:Godot="4.8"` and writes it in the canonical layout, so for a file already in that layout the marker is the only change. Without this step the files load the same and get the marker as they are saved.
8. **Install the 4.8 export templates.** A preset that names a custom template keeps the old engine's: rebuild it for 4.8 or clear the path ([Exporting a game](export.md#after-a-godot-update)).

The first save of a file on 4.8 also adds what Godot itself now stores, as it does to a `.tscn` or `.tres`: you may see `LayoutMode`, `AnchorsPreset`, `RenderPriority="0"` and a `ShaderParameter.*="null"` for each unset shader parameter. godot-xaml adds the marker and any missing `x:Uid`. Saving a scene can also rewrite external resources it uses, such as a theme.
