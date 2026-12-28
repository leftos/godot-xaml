# Development

How to build, test and check godot-xaml on a development machine, from the repo root. Installing godot-xaml in a game project is in [`../README.md`](../README.md); terms used in a project sense are in the glossary in [`README.md`](README.md).

## Toolchain

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 10.0.401 (`global.json`, `rollForward: latestFeature`) | `global.json` sets the test runner to Microsoft.Testing.Platform, so `run.ps1 test` runs `dotnet test --solution GodotXaml.slnx` |
| Godot | 4.7.2 and 4.8 stable .NET, the console builds on Windows (`F:\Godot\Godot_console.exe` is 4.7.2; 4.8's is under `F:\Godot\4.8-stable\`) | 4.8 is the default engine and 4.7.2 the extra test run; the GUI build loses Godot's output and exit code; the addon project builds on `Godot.NET.Sdk/4.8.0`, and `build-addon.yml` also builds it on 4.7.2. Which script reads which variable is under [The Godot binary](#the-godot-binary) |
| Godot source | 4.7.2 and 4.8 stable | `F:\Godot\src-4.7.2` and `F:\Godot\src-4.8-stable`: engine behaviour is cited from them |
| CSharpier | 1.3.0, a local tool (`.config/dotnet-tools.json`) | `dotnet tool restore`; `run.ps1 format-check` and `format` restore it first |
| gdformat, gdlint | gdtoolkit, on `PATH` | the pre-commit hooks for the GDScript under `tools/` |
| uv | any | runs `tools/linelength.py` for the C# line-length hook |
| prek | any | `prek install` once per clone installs the pre-commit and pre-push hooks |
| gate | the installed `gate.exe` | `tools/gate.ps1` hands every word to it; on a machine without one it prints `gate: no gate.exe found; running the command without slots or watchdog` and runs the command directly, with no log, slot or ceiling |

### The Godot binary

| Script | Godot it runs |
|---|---|
| `godot/checks.ps1`, `godot/compare.ps1`, `godot/compare-project.ps1`, `godot/test-compare-project.ps1`, `godot/export.ps1`, `godot/editor-checks.ps1` | `$env:GODOT_PATH`, else `$env:GODOT_BIN`, Godot 4.7 or 4.8; with neither set it stops with `GODOT_PATH or GODOT_BIN must name a Godot 4.7 or 4.8 .NET console binary` |
| `tools/scene-fixtures/generate.ps1`, `tools/metadata-dump/dump.ps1`, `tools/value-fixtures/generate.ps1` | `-Godot`, else `$env:GODOT_PATH`, else `$env:GODOT_BIN`; the value fixtures refuse an engine other than 4.7 |

## run.ps1

`run.ps1` builds, tests and format-checks the solution. Every verb but `help` runs its command through `tools/gate.ps1` in a pwsh of its own, with the log under `.tmp/`, and the script exits with the gated command's status.

Call it bare, `./run.ps1 <verb>` or `pwsh -NoProfile -File run.ps1 <verb>`, never wrapped in another gate call: wrapped, an outer slot holds the machine for the whole run while the inner gates do the work.

| Verb | Runs | Log | Slot, ceiling |
|---|---|---|---|
| `help` | prints the usage; the verb a run without one uses | none | none |
| `build` | `dotnet build GodotXaml.slnx -c Release -warnaserror` | `.tmp/build.log` | heavy, 600 s |
| `godot-build` | `dotnet build godot/GodotXaml.Addon.csproj -c Debug -warnaserror`, the addon project the solution leaves out because its build needs the Godot SDK | `.tmp/godot-build.log` | heavy, 600 s |
| `godot-export-build` | `dotnet build godot/GodotXaml.Addon.csproj -warnaserror` in `-c ExportDebug`, then in `-c ExportRelease`, stopping at the first failure; both compile without the `#if TOOLS` code that only the Debug build holds | `.tmp/godot-export-debug-build.log`, `.tmp/godot-export-build.log` | heavy, 600 s |
| `test` | `build`, then `dotnet test --solution GodotXaml.slnx -c Release --no-build`, so the runner never builds a configuration of its own | `.tmp/build.log`, then `.tmp/test.log` | heavy, 600 s each |
| `format-check` | `dotnet tool restore`, then `dotnet csharpier check .`, changing nothing | `.tmp/format.log` | light, 300 s |
| `format` | `dotnet tool restore`, then `dotnet csharpier format .` | `.tmp/format.log` | light, 300 s |

To run one test class after a build, go through the gate: `tools/gate.ps1 run` with `dotnet test --project tests/GodotXaml.Core.Tests/GodotXaml.Core.Tests.csproj -c Release --no-build --filter-class "<namespace>.<Class>"`.

## Hooks

`.pre-commit-config.yaml` installs both hook types (`prek install`); `prek run --all-files` runs the pre-commit hooks over the whole repo.

- **pre-commit**, scoped to the staged files:
  - `mixed-line-ending --fix=lf` (not `.bat`/`.cmd`), `trailing-whitespace` (not `.md`), `end-of-file-fixer`, and `check-added-large-files` raised to 4096 KB for the metadata file. `tests/fixtures/` is left out of the whitespace and line-ending hooks, since it holds Godot's exact bytes.
  - The fast docs-lint on `.md` files (`tools/docs-lint.ps1`), which says so on a machine without the tool and passes.
  - `dotnet csharpier check` on the staged C# files, and the 150-character line check (`tools/linelength.py`), which catches the comments CSharpier does not wrap.
  - `gdformat --check` and `gdlint` on the GDScript under `tools/metadata-dump/`, `tools/value-fixtures/`, `tools/scene-fixtures/`, `tools/export-probe/`, `tools/editor-checks/` and `godot/checks/exported/`.
  - The Agent Mail lease guard (`tools/agent-mail-guard.ps1`).
- **pre-push**: `run.ps1 build`, then `run.ps1 godot-export-build`, then `run.ps1 godot-build` (Debug last, because Godot.NET.Sdk references GodotSharpEditor only in Debug, so the restore left in `godot/obj/` is Debug's); the two addon builds run only when the push touches `godot/`, `src/GodotXaml.Core/`, `metadata/`, `Directory.Build.props`, `Directory.Packages.props`, the root `.editorconfig`, `CodeMetricsConfig.txt` or `global.json` (the paths `build-addon.yml` triggers on), and `run.ps1 build` when it touches a `.cs`, `.csproj`, `.props`, `.slnx` or `.editorconfig` file or `global.json`.
- **By hand**: no hook runs a test suite, so `run.ps1 test` runs by hand, and so does `run.ps1 format-check` for the whole repo.

## Godot-side harnesses

`checks.ps1`, `compare.ps1`, `export.ps1` and `editor-checks.ps1` each build the `godot/` project as a full rebuild (`--no-incremental`, so a source restored with an older write time is rebuilt), imports it headless, which registers the addon's global classes, then imports it again, then runs its scene, export or editor check, and exits 0 only when every step exited 0, no streamed Godot call printed a line starting `Fatal error.`, nothing failed and every expected line passed.

The scripts that run the addon in Godot (`checks.ps1`, `compare.ps1`, `export.ps1`, `editor-checks.ps1` and `compare-project.ps1`'s dump) take turns on a machine: they share the addon's temp folder, Godot's `user://` folder and the preview server's discovery folder with any other run there, whatever its worktree. After its build a run waits for the other one to end, printing `WAIT another godot-xaml harness run has this machine`. The turn is a lock file in the user's local application data (`Enter-HarnessTurn` in `Harness.psm1`; `GX_HARNESS_LOCK_DIR` moves it), so a killed run frees it with its process.

Those four and `compare-project.ps1` (which builds the project it dumps, not `godot/`) share `godot/Harness.psm1`: `Invoke-Step` (the named steps), `Invoke-GodotStep` and `Invoke-GodotStreaming`. `Invoke-GodotStreaming` writes each Godot line as it is emitted, prints `STEP <name>` and `STEP <name> exit <code>` around it, and prints `FATAL <name> <line>` for a `Fatal error.` line. `Invoke-GodotStep` runs a Godot step through it and is true only on exit 0 with no such line.

The four that build `godot/` do it through `Invoke-EngineBuild`, on the `Godot.NET.Sdk` of the engine they run: with an addon built on the 4.8 SDK, a 4.7.2 run hangs. `Get-EngineSdkVersion` asks the engine for `--version`, and when a stable release gives another SDK than the csproj names, the script prints `SDK <old> -> <new> for this build`, builds, and puts the csproj's original bytes back. An engine that reports no stable release, a beta included, builds the csproj as it is.

The original bytes wait in `<csproj>.engine-build` (gitignored) while the build runs. After a killed run, the next build of that csproj puts them back and prints `RESTORED <file> from a stopped build`. `test-compare-project.ps1` takes its generated project's SDK from `Get-EngineSdkVersion` too, and stops when the engine gives none.

Each import and reimport step is checked this way, and a `Fatal error.` line there stops the script with exit 1 before any later step, even when Godot exited 0. `checks.ps1` and `compare.ps1` fail the run on one in the scene run, and `export.ps1` fails the export, probe or exported game whose call printed it.

`editor-checks.ps1` fails an editor run on one too, printing `ENGINE-ERROR editor-<mode> FATAL <line>` beside its `ERROR`, `SCRIPT-ERROR` and `SHADER-ERROR` kinds; `Get-EngineErrorKind` names these line kinds for `Invoke-GodotStreaming`, `editor-checks.ps1` and `Invoke-GodotScript` alike.

Each runs through the gate with `--no-markers`, as its help gives it; for the checks, because the expected load failure prints Godot's `ERROR:` line.

The fixture generators (`tools/scene-fixtures/generate.ps1`, `tools/value-fixtures/generate.ps1`) and `tools/metadata-dump/dump.ps1` share the module too: `Invoke-GodotScript` returns Godot's non-zero status, else 1 on a `Fatal error.` line, a `SCRIPT ERROR:` line or a missing done line, else 0; a plain `ERROR:` line leaves it at 0. `tools/test-generators.ps1` tests this against a stub Godot (its gated command is in `docs/ARCHITECTURE.md`, Test locations).

A Godot run whose arguments carry `--import`, `--export-release`, `--export-debug`, `--export-pack`, `--export-patch`, `-e` or `--editor` can make Godot's C# tooling rewrite the project's top-level `*.csproj` and leave `*.csproj.old*` backups. `Invoke-GodotStreaming` leaves the csproj byte-identical and the backups as found: it writes changed bytes back and prints `RESTORED <file>`, deletes only the backups the run created, and prints `WARNING leftover <file>: ...` for a backup that was already there. This covers `checks.ps1`, `compare.ps1`, `export.ps1`, `editor-checks.ps1` and `compare-project.ps1` on a user's project. A killed run (gate timeout, stall kill) skips the restore, so restore the csproj by hand then.

A proof run names its engine with the gate's `--godot=4.8.0` (the default) or `--godot=4.7.2` (the extra run), written as one word (with a space the gate says `--godot needs a value`), which runs it on a builder with that engine. Without the flag a builder uses its pinned Godot 4.8.0 (`.gate/toolchain.toml`), but the run can stay on this PC, where it tests whatever engine `GODOT_PATH` names.

The flag covers `checks.ps1`, `compare.ps1`, `export.ps1`, `editor-checks.ps1`, `test-compare-project.ps1` and `tools/scene-fixtures/generate.ps1`. It refuses `--local`, and picks the engine only; the script picks the `Godot.NET.Sdk` to match.
```
pwsh -NoProfile -File tools/gate.ps1 run --godot=4.7.2 --no-markers --stall 600 --log .tmp/compare47.log --slot light --timeout 1500 -- pwsh -NoProfile -File godot/compare.ps1
```

To use an engine on this PC instead, set `GODOT_PATH` to its console binary and pass `--local` with its `--reason`. `godot/test-checks.ps1`'s stub Godot answers `--version` with 4.7.2.

`compare.ps1` reads the engine's `--version`: under 4.8 or newer it prints `COMPARE set 4.7+4.8` and also runs the `tests/fixtures/converted48/` goldens against their `tests/fixtures/tscn48/` sources, otherwise `COMPARE set 4.7`; a version that does not parse stops it.

### Headless addon checks

`godot/checks.ps1` runs `res://checks/Checks.tscn` headless (`godot/checks/Checks.cs`), which prints `CHECK <id> PASS` or `CHECK <id> FAIL <detail>` per check and `DONE <passed>/<total>`. The scene runs without a `--quit-after` frame budget, as does `compare.ps1`'s: the scene's own `GetTree().Quit(...)` after `DONE` ends it, so a hung frame check fails through its hang guard and is named, and a hang with no guard runs to the gate's timeout.

```
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --stall 600 --log .tmp/godot-checks.log --slot light --timeout 1500 -- pwsh -NoProfile -File godot/checks.ps1
```

`--stall 600` because a run starved by outside load can go two minutes without enough CPU for the gate to count it as progress. A check of one version's behaviour under the other's harness engine sets `XscnMetadata.RunningVersion` to a fake and restores `XscnMetadata.EngineMinor` after.

The streaming means the gate's log shows the `CHECK` lines live. `pwsh -NoProfile -File godot/test-checks.ps1 [-HangGuardSeconds <n>]` tests that, and the same for `compare.ps1` and `export.ps1`, against a stub Godot, running each case from a throwaway copy of the project so the real `godot/cases/` and `.tmp/export/` stay untouched (a real compare or export run in the same checkout during the test fails a case; its gated command is in `docs/ARCHITECTURE.md`, Test locations).

When the gate reports STALLED:

- It writes `<log>.stall.txt` beside the log, with every thread's state: `Ready` means starved, `Waiting UserRequest` means an idle wait. It is the only record that tells the two apart, so copy it into the issue before the worktree is removed.
- To place a stalled Godot, read its CPU from the gate journal's `children` (`%LOCALAPPDATA%\gate\v1\events.jsonl`) and compare it with the idle milestones of the current checks scene: about 0.47 s of CPU at `CHECK C1`, about 1.84 s at C68, about 1.92 s at `DONE`.
- To starve a short-lived Godot with the suspend rig, freeze `pwsh` too (`-Freeze pwsh,Godot,Godot_console`), so `Godot_console` and `Godot` are frozen from birth.
- `compare.ps1` and `export.ps1` print each of Godot's lines as it arrives, like `checks.ps1`, so their gate logs show them live.

A loop of loads inside one `_Ready` frees none of what it loads on the main thread, because the addon releases its reference in a deferred call (`XscnLoading.LetGoNextFrame`); a harness that needs a loaded resource freed waits a frame between loads. A garbage collection does not help, since the deferred call holds the value. `XscnLoading.LetGo`, which `XscnPreviewTiles.Release` calls, lets go at once of what the calling thread's loads returned.

A Godot disposable left to the finalizer can crash the process at exit: the run ends with 0xC0000005 or 0xC000001D, or even exit 0 with a `Fatal error.` line and a `*.Finalize()` stack on stderr; the harnesses fail a run on that line whatever the exit code. Counting the entries `Godot.DisposablesTracker.OtherInstances` gains across an operation, once a GC finds them unreachable, measures what it leaves to the finalizer, as C72 does.

Godot 4.7 and 4.8 on Windows can also die in their own start-up, with exit code 0xC06D007F and nothing printed, before any project code runs. The `OS_Windows` constructor hooks `dinput8`'s `GetProcAddress` import before it stores the original address (`platform/windows/os_windows.cpp`), and a `dinput8` thread that calls it in that gap raises a delay-load error.

The harnesses, `editor-checks.ps1` for its editor included, then print a `STARTUP-CRASH <name> 0xC06D007F` line and start Godot once more; a second such start prints the line saying it died twice and fails the run. Any other crash, and any run that printed something, fails at once. A run started from an agent session leaves no event-log entry or crash dump for it: such processes inherit an error mode that turns Windows Error Reporting off.

The checks also run on Linux under WSL, which proves the Unix temp folder rule. Use Godot 4.8 .NET for Linux x86_64 from the official release and a Linux SDK matching the feature band in `global.json`, or a scratch copy's `global.json` lowered to the installed SDK. Copy the tree into the Linux file system first: git in WSL cannot read a worktree's Windows `.git` path.

### Scene and resource comparison

`godot/compare.ps1` copies each scene and `.tres` fixture and its converted `.xscn` or `.xres` golden into `godot/cases/` (recreated each run, gitignored) and the scripts the fixtures name (`holder.gd`, `quoted.gd`, `tagged.gd` from `tools/scene-fixtures/`, gitignored) into `godot/`, runs `res://compare/Compare.tscn` headless and prints `COMPARE <name> PASS|FAIL` per fixture and `DONE <passed>/<total>`. Each side's dump is left beside the case as `<name>.tscn.dump` and `<name>.xscn.dump`, or `<name>.tres.dump` and `<name>.xres.dump`.

```
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --stall 600 --log .tmp/godot-compare.log --slot light --timeout 1500 -- pwsh -NoProfile -File godot/compare.ps1
```

### Project comparison

`godot/compare-project.ps1 -Project <root> -Out <folder>` dumps every scene and resource of a whole Godot project as Godot loads it (a stage); `-Left <stage> -Right <stage>` diffs two stages by relative path and needs no Godot, printing `COMPARE <relative path> PASS|FAIL` and `DONE <passed>/<total>`. A dump exits 0 only when no step failed and Godot printed no engine error line (`ENGINE <step> <line>`), and it writes `stage.status` into `-Out`; a refusal exits 2, and so does a diff of a stage whose dump failed. Run it on a project before conversion, after it and after converting back. Its dump mode, the files it installs into the project and its refusals are described in `docs/ARCHITECTURE.md`, Test locations. Its self-test is a real Godot run on a generated project:

```
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --stall 900 --log .tmp/test-compare-project.log --slot heavy --timeout 2400 -- pwsh -NoProfile -File godot/test-compare-project.ps1
```

To compare across Godot versions:

- Copy the project without `.godot`, `bin` and `obj` before a dump: an import cache from the older engine hides what the newer one changes on import.
- To pick the engine with `GODOT_PATH`, set it in the calling shell and pass the gate `--local` with its `--reason`; the gate refuses `--env GODOT_PATH=…`.
- To see what a save writes, a headless editor can open and save every scene from an `EditorPlugin` through `EditorInterface` (`open_scene_from_path`, `save_scene`, `close_scene`), with no hidden desktop.

### Export proof

`godot/export.ps1` exports each pack preset of `godot/export_presets.cfg` to `.tmp/export/`, then runs `tools/export-probe/`, a GDScript-only project with no addon, against the packs, and prints `EXPORT <id> PASS|FAIL`, `PROBE <id> PASS|FAIL` and `DONE <passed>/<total>`. Godot's headless `--export-pack` exits 0 when an export plugin reports an error, so an `ERROR: godot-xaml:` line is what marks an export as failed.

Godot's .NET export reports its own errors (a failed build, a published assembly it cannot find, a missing solution file) as `Export .NET Project:` lines and still exits 0 with a pack, so such a line fails that export's verdict too.

```
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --stall 600 --log .tmp/godot-export.log --slot heavy --timeout 1800 -- pwsh -NoProfile -File godot/export.ps1
```

`export.ps1 -Templated` exports a real game in place of the packs, with Godot's export templates (preset `Windows Templated`, whose `templated` feature makes `godot/checks/exported/game.xscn` the main scene through `run/main_scene.templated`), and runs it headless. It prints `EXPORT templated`, then the game's own `GAME <id> PASS|FAIL` lines and `DONE`.

It needs the export templates of the engine's own version (Editor > Manage Export Templates), which the builder has for 4.7.2 and 4.8.0; add `--godot=4.7.2` after `run` for the extra run. Run it before a release that touches the export path, and on a new Godot version.

```
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --stall 600 --log .tmp/godot-export-templated.log --slot heavy --timeout 1800 -- pwsh -NoProfile -File godot/export.ps1 -Templated
```

### Editor checks

`godot/editor-checks.ps1` copies `godot/`, `src/` and `metadata/` into `.tmp/editor-checks/run/` with the checks plugin and fixtures of `tools/editor-checks/`, so the tracked files stay untouched, then starts a windowed editor twice (`--xscn-editor-checks=run`, then `reopen`).

The plugin writes its results to `.tmp/editor-checks/results/results.txt`, with a screenshot per check, and the script prints `EDITOR-CHECKS passed <p>, failed <f>, expected <n>`. The script also echoes each editor's error output live and fails the run on any engine line starting with `ERROR: `, `SCRIPT ERROR: ` or `SHADER ERROR: ` (case-sensitive; warnings stay informational) or starting `Fatal error.`, even when every check passed and the editor exited 0: after that editor's exit line it prints `STEP editor-<mode> engine errors: <n>` and one `ENGINE-ERROR editor-<mode> <kind> <line>` per case, `<kind>` being `ERROR`, `SCRIPT-ERROR`, `SHADER-ERROR` or `FATAL`. An editor still running after its ceiling (600 s for `run`, 420 s for `reopen`) is killed and fails the run. It scans rather than the plugin logging, because the errors at the editor's exit come after the plugin's `DONE`. Run it after a change to the addon's editor behaviour.

Two traps in `tools/editor-checks/addons/editor_checks/editor_checks.gd`. A wait on `EditorFileSystem.is_scanning()` going false ends before the main thread applies a full scan after the first one (`is_scanning()` is false in the frame whose node pass applies it), so wait one more frame; the first scan and a changes scan stay true until after the apply. And a helper there must not reuse an `EditorPlugin` virtual's name (`_clear`, `_edit`, `_handles`): a mismatched signature fails the plugin's parse ("The function signature doesn't match the parent"), and a matching one parses and silently overrides the virtual.

In an editor check, `scan_sources` on `EditorFileSystem` stands for the editor gaining focus, which calls the same `scan_changes` (`editor/editor_node.cpp`, `NOTIFICATION_APPLICATION_FOCUS_IN`): a changed file that is not imported and is already loaded is reloaded from disk. `scan` does not reload it. The reload is applied on a later frame, before `sources_changed`. Focus also offers to reload open scenes changed on disk, which `scan_sources` does not.

```
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --log .tmp/editor-checks.log --slot heavy --timeout 1200 -- pwsh -NoProfile -File godot/editor-checks.ps1
```

The script opens editor windows, so the gate routes it to a builder's hidden desktop. `.gate/desktop.toml` holds the hidden-desktop pattern, and the same exact pattern must be under `repos` and `desktop` in this PC's gate `remote.json` (`gate remote add`), or the run is not routed. A routed run makes `.tmp/editor-checks/` on the builder.

A probe can run in the real editor without a route of its own: an untracked module initializer under `godot/` that takes over `editor-checks.ps1`'s import step. Such an initializer must send a child editor's output to a file: a reader callback runs on a pool thread, which waits for the initializer, and the child hangs on a full pipe.

The editor loads the scripts of files present at its scan, so a `_static_init` marker is only valid for a file written after the scan. The engine notices a rebuilt assembly by whole-second file times, so two reloads within one second are seen as one. An `RID allocations ... were leaked at exit` line can appear in an editor that quits soon after an import, without any addon fault.

## The metadata file

`metadata/godot-<major>.<minor>.json` is regenerated on each new Godot minor version, with that version's console binary; a patch release keeps the API, so the file for its minor version stays. The format and what the dump reads are in [`../tools/metadata-dump/README.md`](../tools/metadata-dump/README.md).

```
pwsh -NoProfile -File tools/metadata-dump/dump.ps1 -Godot <path to a Godot 4.7 or 4.8 binary>
```

`-Godot` falls back to `$env:GODOT_PATH`, then `$env:GODOT_BIN`, and `-OutDir` writes somewhere other than `metadata/`. The extension API file goes to `.tmp/metadata-dump/`, and the script exits with the dump run's Godot status, or 1 when that run exits 0 after a script error, a `Fatal error.` line or without printing its `dump.gd: wrote` line, or when the extension API run exits non-zero or prints a `Fatal error.` line.

The run fails when Godot logs any error while it reads ClassDB, so a new error cannot hide; the one harmless error `OpenXRRenderModelManager` logs when ClassDB builds it is muted for that class alone.

Check the new file with the dump folder's `check.gd`, where `godot` is the Godot binary; it prints `CHECK <id> PASS` or `CHECK <id> FAIL <detail>` per known fact and exits 1 when any failed:

```
godot --headless --path tools/metadata-dump --script res://check.gd -- --file <absolute path to the JSON>
```

The hover docs file beside it is written by `tools/class-docs/generate.ps1` ([`../tools/class-docs/README.md`](../tools/class-docs/README.md)). The 4.8 files are regenerated with:

```
pwsh -NoProfile -File tools/metadata-dump/dump.ps1 -Godot F:/Godot/4.8-stable/Godot_v4.8-stable_mono_win64/Godot_v4.8-stable_mono_win64_console.exe
pwsh -NoProfile -File tools/class-docs/generate.ps1 -GodotSource F:/Godot/src-4.8-stable -Metadata metadata/godot-4.8.json -GodotVersion 4.8.0 -Out metadata/docs/godot-4.8.json
```

A Godot bump also regenerates `src/GodotXaml.Core/Names/GodotCaseTables.g.cs` with `tools/case-tables/generate.ps1` ([`../tools/case-tables/README.md`](../tools/case-tables/README.md)).

## Language server executables

The language server ships as a NativeAOT executable per runtime identifier: win-x64, win-arm64, linux-x64, linux-arm64, osx-x64 and osx-arm64. NativeAOT does not cross-compile across operating systems, so a Windows machine publishes only the `win-` ones. It needs the platform's native toolchain: the Visual Studio C++ tools on Windows, and clang and zlib on Linux.

```
pwsh -NoProfile -File tools/gate.ps1 run --log .tmp/publish.log --slot heavy --timeout 1500 -- pwsh -NoProfile -File tools/publish-server.ps1 -Rid win-x64
```

`tools/publish-server.ps1 -Rid <rid> [-Out <folder>]` publishes into `.tmp/publish/<rid>/` and fails on any publish warning. `-Out` must be a folder under `.tmp/publish/`; the script refuses any other. When the identifier is this machine's, it runs the smoke test on the executable first. It then writes `godot-xaml-ls-<version>-<rid>.zip` beside the publish folder, holding the executable alone, with the version from `VersionPrefix` in `Directory.Build.props`.

For another identifier it says the zip was not smoke-tested. `-HostRid <rid>` names the identifier to take as this machine's, which is how a test makes it smoke or skip.

A release's six zips are built by `.github/workflows/build-server.yml`, not on one machine: see the Language server entry of [`ARCHITECTURE.md`](ARCHITECTURE.md) for its jobs and the macOS signing. Its zips are unsigned from `publish-server.ps1`; the macOS ones that ship are the signed and notarised copies, rezipped with the executable at the zip's root, a layout `sign-macos.ps1 -Step Notarise` checks before it submits the zip to Apple. `gh workflow run build-server.yml --ref main` (no tag) is a dry run that builds, signs and smoke-tests all six and attaches nothing; it runs the workflow as it is on `main`, so it proves a release-CI change only once that change is on `main`.

`tools/smoke-server.ps1 -Exe <path> [-TimeoutSeconds <n>]` launches an executable and drives one session over stdio: `initialize` (name, version, capabilities), `initialized` and the server's "started" log, a `$/cancelRequest`, a `didOpen` whose `publishDiagnostics` must carry a GX code under camelCase keys, a hover on a class tag with its description, a completion with items and a definition on a theme name, then `shutdown` and `exit`.

For the definition it opens a second document, a Theme, and the answer must be that document, at the attribute that sets the item.

The process must exit 0 and write nothing to stdout but framed messages.

Its stderr must hold no exception text and no `godot-xaml.jsonrpc` warning or error. Every read is bounded, and the process is killed on a failure.

A change that adds a message type adds it to `Protocol/LspJsonContext.cs`. A change that adds an RPC method declares it on `ILanguageServerTarget`, whose generated shape is what registers it.

## Releases

The release procedure is the `prepare-release` skill, [`../.claude/skills/prepare-release/SKILL.md`](../.claude/skills/prepare-release/SKILL.md), invoked as `/prepare-release`. Its pack step runs `tools/pack-release.ps1 -Version <v>`, which builds the two NuGet packages and the addon zip under `.tmp/release/<v>/`; without `-Local` it refuses a version whose tag is on `origin` or which nuget.org lists, and with `-Local` it packs `<v>-local.<UTC stamp>` for trying an install on this machine, its zip's `plugin.cfg` naming that version, and asks neither. `-CheckOnly` runs the version-home and published checks and packs nothing.
