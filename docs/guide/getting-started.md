# Getting started

godot-xaml lets a Godot 4.7+ .NET project keep its scenes as `.xscn` and its resources as `.xres`: nested, readable XML that the Godot editor opens, edits and saves like any other scene. This guide installs it and makes a first scene.

The other guides:

- [Working in the editor](editor.md)
- [Exporting a game](export.md)
- [Converting a project](converting.md)
- [Troubleshooting](troubleshooting.md)
- [Limitations](limitations.md)

The format itself is in the [format reference](../format/README.md).

## What you need

- **A Godot 4.7 or 4.8 .NET project** (the editor build with C# support; tested on 4.7.2 and 4.8 stable). The addon is written in C#, so a GDScript-only build of Godot cannot load it. GDScript scripts in the project are fine.
- **A project that targets .NET 10 or later**, with a .NET 10 SDK to build it. The addon uses .NET 10 APIs. Godot 4.7 writes two `<TargetFramework>` lines in the project's `.csproj`, `net8.0` and `net9.0` for Android: set both to `net10.0` before installing; on an older target the build stops with an error that says so. On Godot 4.7, an Android export then needs a Gradle build (see [Limitations](limitations.md#platform)).
- **The .NET SDK** that build of Godot asks for.

## Install the addon

1. **Give the project a solution file** (`.sln` or `.slnx`) that contains its `.csproj`, if it has none; otherwise an export fails on the C# step:

   ```sh
   dotnet new sln -n <AssemblyName>
   dotnet sln add <AssemblyName>.csproj
   ```
2. **Copy the addon in.** Download `godot-xaml-addon-<version>.zip` from [the latest release](https://github.com/leftos/godot-xaml/releases/latest) and unzip it at the project root, which puts it at `addons/godot_xaml/`, dotfiles included.
3. **Reference the core package** in the project's `.csproj`, at the same version as the addon:

   ```xml
   <PackageReference Include="GodotXaml.Core" Version="<version>" />
   ```

   `<version>` is the release's version, the one in the addon zip's name. A project with central package management (a `Directory.Packages.props` that sets `ManagePackageVersionsCentrally`) puts the version there instead, and its `.csproj` reference carries none:

   ```xml
   <!-- Directory.Packages.props -->
   <PackageVersion Include="GodotXaml.Core" Version="<version>" />

   <!-- the project's .csproj -->
   <PackageReference Include="GodotXaml.Core" />
   ```

   The `.csproj` must compile `addons/godot_xaml/`: a `<Compile Remove="addons\**" />` makes every scene fail with `No loader found`. It also needs `<EnableDynamicLoading>true</EnableDynamicLoading>`, which Godot's own template sets.
4. **Build once** with `dotnet build`, before you first open the project. An editor that finds no built assembly turns the plugin off.
5. **Turn the plugin on**: Project > Project Settings > Plugins > godot-xaml. Or add this to `project.godot` before opening:

   ```ini
   [editor_plugins]
   enabled=PackedStringArray("res://addons/godot_xaml/plugin.cfg")
   ```

   The plugin makes exports convert each `.xscn` and `.xres` to binary. The loader and saver work without it, but an export without it ships the raw XML instead, which the game still loads, more slowly, through the addon's loaders; it is not a supported setup.
6. **Open the project, close it, and open it again.** Godot scans the project's files before the addon's classes register, so `.xscn` files show in the FileSystem dock only from the second open. That open also writes their `.uid` sidecars. Commit those.

   The addon's loaders register from Godot's global class cache (`.godot/global_script_class_cache.cfg`), which only an editor scan or `godot --headless --import` rewrites. A checkout that Godot imported before the addon arrived fails every `.xscn` with "Failed loading scene" until it is imported again, headless and scripted runs included. Run `godot --headless --path <project> --import` once after installing.

Every `.xscn` and `.xres` the tools write carries an `x:Godot` marker on its root, and godot-xaml 0.4.0 rejects a marked file (`GX0102`). Update the addon, the NuGet package, the command-line tool and the language server together.

To update, raise the package version, delete `addons/godot_xaml/` and unzip the new release's addon zip in its place, and update the command-line tool with `dotnet tool update GodotXaml.Cli --version <version>` (add `-g` for a global install). Then run `dotnet build`, and after it import the project again (open it in the editor, or run `godot --headless --path <project> --import`). Without the build, the editor keeps running the old addon and says nothing.

To open a `.xscn` from a script or a headless run, pass it with `--scene`: `godot --path <project> --scene res://ui/main_menu.xscn`. A bare `res://ui/main_menu.xscn` on the command line is not taken as a scene, because Godot does that only for `.scn`, `.tscn`, `.escn`, `.res` and `.tres`, and the main scene runs instead.

## Install the command-line tool

The `godot-xaml` tool checks, formats and converts files outside the editor, for scripts, hooks, CI and agents.

Install it as a local tool pinned to the same version as the addon:

```sh
dotnet new tool-manifest
dotnet tool install GodotXaml.Cli --version <version>
```

`dotnet new tool-manifest` is needed only when the project has no `.config/dotnet-tools.json`. A local install runs the commands as `dotnet godot-xaml <verb>`. A global install (`dotnet tool install -g GodotXaml.Cli`) runs them as `godot-xaml <verb>`.

Dotnet writes `.config/dotnet-tools.json` with CRLF line endings and no final newline. A repository that enforces LF will see its hooks change that file; commit it as the hooks leave it.

Its commands are in [the CLI reference](../../src/GodotXaml.Cli/README.md).

## Editor support

The language server gives an editor diagnostics, formatting, hover, completions, go to definition on theme names, matching-tag highlight, tag auto-close and folding for `.xscn` and `.xres` files.

Download the zip for your platform from [the latest release](https://github.com/leftos/godot-xaml/releases/latest): `godot-xaml-ls-<version>-<rid>.zip`, where `<rid>` is `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64` or `osx-arm64`.

It holds one native executable and needs no .NET install; it speaks the Language Server Protocol on stdin/stdout, so an editor's LSP client can launch it. Tag auto-close works only when the client sends on-type formatting requests, which in VS Code means turning on `editor.formatOnType`.

The macOS executables are signed and notarised. They cannot be stapled, so a Mac's first launch checks the ticket online ([Limitations](limitations.md)). No Visual Studio or VS Code extension that launches the server exists yet.

## A first scene

In the editor, choose Scene > New Scene, add nodes, and save with the `.xscn` extension (`ui/main_menu.xscn`). Godot writes XML like this:

```xml xscn
<Control xmlns:x="https://github.com/leftos/godot-xaml/format/1" Name="MainMenu">
  <VBoxContainer Name="Buttons" Alignment="Center">
    <Button Name="%Play" Text="Play" />
    <Button Name="Quit" Text="Quit" />
  </VBoxContainer>
</Control>
```

It is as editable by hand as by the editor:

- **Each node is an element**, tagged with its class.
- **Each property is an attribute**, named and valued as in Godot's C# API: `Alignment="Center"`, not `alignment = 1`.
- **Defaults are left out**, so the file holds only what you changed.

Edit the file in any text editor, and Godot picks up the change as it does for a `.tscn`. Edit it in Godot and the file is rewritten in one fixed layout, so a diff shows only what changed.

To check the files for parse problems and theme type names from the command line:

```sh
godot-xaml check ui/
```

It reads the whole project to find a `theme_type_variation` that no theme has; give it the project's folder to have unused theme types listed too ([the CLI reference](../../src/GodotXaml.Cli/README.md#check)).

A resource is the same, with `.xres` for the extension: save a Theme, a StyleBox or a Material as `ui/panel.xres`.

## Already have scenes?

`godot-xaml convert --project <root>` converts every `.tscn` and `.tres` in a project, and rewrites the references between them. See [Converting a project](converting.md).
