Status: a map read at bb3342b. Since fixed: the save and load break and the convert-back break (b52bbd8), the metadata (5cc299d), version ordering (c35108b), the property families (367affd) and the addon build (a318111). Still open: the lines on the beta scene format (GXAML-294), the fixtures (GXAML-296) and the wording (GXAML-299).

PROTOCOL: 1 overlay: none, read CLAUDE.md; 2 README: done; 3 Task Index: done (rows: version choice, 4.8 scene conversion, running-engine refusal, harnesses); 4 design docs: done (DECISIONS "Godot 4.8 scenes", the beta 2 research note); 5 source: done (repo, and Godot 4.7.2 / 4.8-beta2 / 4.8-stable sources); 6 tree search: done for version claims. Nothing was built or run: every behaviour claim about 4.8 stable is read from source.

# GXAML-290: 4.8 stable against this repo

## Headline: 4.8 stable does not have the scene format that the repo's 4.8 work was built on

- Stable's loader refuses a `[resource]` section in a scene: `F:/Godot/src-4.8-stable/scene/resources/resource_format_text.cpp:699-704` ("Unexpected 'resource' tag in a scene file"), the same as 4.7.2 (`:725`). Beta 2 had no such refusal.
- Stable's saver writes no scene `[resource]` (`:1860`) and no nested `[node]` sections under a sub-resource (no `_parse_nodes`; beta 2 `:1721`, `:2114-2142`). A built-in PackedScene is saved as `_bundled` again (`packed_scene.cpp:2703`, `PROPERTY_USAGE_STORAGE`).
- **Break (ordinary projects):** under 4.8 metadata the way back still sets `[resource]` for any scene holding a PackedScene sub-resource (`src/GodotXaml.Core/Conversion/XscnToTscn.Scene.cs:105-108`), and the addon drops it only when the running Godot is older than 4.8 (`godot/addons/godot_xaml/XscnLoading.cs:231-240`). So on 4.8 stable a `.xscn` with any built-in PackedScene should fail to load, preview, export and `convert --back`, including one the 4.8 editor just saved.
- **Break:** `x:Scene` or an embedded scene written by hand (or converted from a beta file) is accepted under 4.8 (`XscnFormatVocabulary.cs:97,138`; `XscnLoading.cs:244-260`) and produces text stable cannot load (embedded) or refuses (`[resource]`).
- **Broken proof:** `tests/fixtures/tscn48/` scene cases are beta output; `compare.ps1`'s 4.8 set, the checks that run only under 4.8 (`godot/checks/Checks.cs:8684-8695`, `:8909`) and `generate.ps1 -FourEight` (`tools/scene-fixtures/scene48_cases.gd`) should all fail or write different bytes on stable.
- The stable clone is grafted (one commit), so the revert commit and its reason are unmeasured. Confirm the three points above with one Godot run first.

## Surfaces

| Surface | State | Evidence |
|---|---|---|
| Bundled metadata | stale (beta 2) | `metadata/godot-4.8.json:99165` "4.8-beta2"; research note line 5 says regenerate at stable |
| Hover docs | stale (beta 2) | `metadata/docs/godot-4.8.json:55554,55556`; 127 files of `doc/classes` differ beta2 to stable (no member added or removed seen) |
| Metadata deltas at stable | missing | `LineBase3D` new abstract class and `Line3D` moved under it; `MultiplayerPeerExtension`, `MultiplayerAPIExtension`, `WebRTCDataChannelExtension` now virtual; hints of `Shortcut.events`, `PhysicalBone3D.mass`. Grep-level diff; the dump is the measure |
| C# name tables | case tables work; 4.8 names not proven | `core/string/ucaps.h` and `naming_utils.cpp` identical beta2 to stable; `GodotSharpEnumTests.cs:30` and `GodotSharpMemberNameTests.cs:153` compare only 4.7 metadata with GodotSharp 4.7.2 (`Directory.Packages.props:7-8`); `bindings_generator.cpp` changed 3 lines since beta 2 (unread) |
| `.tscn` to `.xscn` | works for stable files; extra beta path dead | stable files have no 4.8 sections; `_bundled` stays value text (`TscnToXscn.cs:50-66`) |
| `.xscn` to `.tscn` | **broken** for PackedScene sub-resources | headline |
| Value text | not proven on 4.8, likely same | `variant_parser.cpp` identical beta2 to stable; `tests/fixtures/values/` is 4.7 only |
| CLI version choice | works | marker, else project's `config/features`, else newest numeric: `src/GodotXaml.Cli/MetadataFile.cs` (`Of`, `UnmarkedFor`), `GodotMetadata.cs:140-173` |
| CLI convert / check / format / upgrade | 4.8 typing works (beta data); `convert --back` broken as above | `GodotMetadata.cs:105` still lists `BundledVersions` ordinally (GXAML-266) |
| Language server | works with beta data; offers `x:Scene` / embedded scene that stable cannot load | `TagCompletions.cs`, `CompletionHandler.cs` gate on `ReadsScenes`; `ProjectCache.cs:128-142` |
| Addon loader / saver / rename | version choice works; load broken as above | `XscnMetadata.cs` (marker, running, newest); saver stamps running version |
| 4.7-marked file loaded in 4.8 | not proven | read and ordered with 4.7 metadata, where `AnimationNodeBlendSpace2D.triangles` is a class-list name; 4.8 lists it dynamically (research note, "Classes and properties"), as do order changes on `DirectionalLight3D`, `SpinBox` |
| Export plugin | same break through conversion; no 4.8 export ever recorded | `godot/export.ps1` run not in DEVELOPMENT's 4.8 list |
| Preview server | not proven on 4.8 | E13-E16 run only in `editor-checks.ps1`, 4.7 |
| Addon csproj, SDK, TFM | `net10.0` matches 4.8's minimum; compile against GodotSharp 4.8.0 not proven | `godot/GodotXaml.Addon.csproj:1,3` (`Godot.NET.Sdk/4.7.2`); stable `ProjectGenerator.cs:15`; the harness builds before the import rewrites the Sdk line; `build-addon.yml:53` builds 4.7.2 only. Core package stays `net8.0` (`GodotXaml.Core.csproj:3`), fine |
| `checks.ps1` | accepts 4.8; two checks pass without asserting under 4.7; other cases fake the version | `DEVELOPMENT.md:69,79`; `Checks.cs:5604,5658,5718` pin "4.7"; `:5745` pins 4.7 and 4.8; `:5771` 4.99; `:5819,8123,8523` fake 4.8; `:8103,8221,8629` fake 4.7; `:8685` `FourEightRuns` |
| `compare.ps1` | 4.8 set is beta-format | `compare.ps1:50-123` |
| `export.ps1`, `editor-checks.ps1`, `compare-project.ps1` | not proven on 4.8 | no `--version` read; messages say 4.7 (`export.ps1:52`, `editor-checks.ps1:43`, `compare-project.ps1:219`); `tools/export-probe/project.godot:9`, `godot/project.godot` features "4.7" |
| `test-checks.ps1`, `test-compare-project.ps1` | stub 4.7.2 and beta strings | `test-checks.ps1:65,102,693,979-990`; `test-compare-project.ps1:81,94` |
| CI | no Godot binary anywhere; no 4.8 SDK build leg | `.github/workflows/build-addon.yml`; `build-server.yml` and `publish-nuget.yml` are version-neutral (server embeds both versions) |
| Gate builders | missing for 4.8 | `.gate/toolchain.toml:2` pins `godot = "4.7.2"`; `DEVELOPMENT.md:62,69`: a routed run tests 4.7.2, 4.8 runs are `--local`. A routed 4.8 run needs a builder with the 4.8 engine and a way to hand it that `GODOT_PATH` (gate side, unread) |
| Generators | 4.7-only | `tools/metadata-dump/check.gd:2` asserts 4.7 facts, `dump.ps1:4`, `project.godot:9`; `value-fixtures/generate.ps1:4`; `case-tables/generate.ps1:37` defaults to `4.8-beta2` |
| Fixtures | missing | No 4.8 counterpart for anything in `tests/fixtures/scenes/` (every case, 26 `.tscn` plus the `.tres`), `stored/`, `values/`, `xscn/`, `converted/`. `tscn48/` holds only scene/embedded cases and `blend2d_scripted`. `DynamicFamilyCoverageTests.cs:101` reads `scenes/` only, and `:62-64` excepts 4.8 `triangles`; `TscnRoundTripTests`, `SubResourceIdTests` also `scenes/` only |
| Installed skill | wrong for stable | `agents/skill/godot-xaml/reference.md:17-18,83`; `SKILL.md:26` example `x:Godot="4.7"` |
| Package metadata | no version claim | `Core.csproj:16,21`, `Cli.csproj:10,14`, `plugin.cfg` |

## Every "4.7" / "4.8 beta" a user reads

- `README.md:32` ("4.7 or 4.8 beta", tested 4.7.2 and beta 2), `:74` ("4.7 and the Godot 4.8 beta").
- `docs/guide/getting-started.md:3` (4.7+), `:17` (4.8 beta), `:18` (4.7 TargetFramework lines, Android).
- `docs/guide/limitations.md:7` (4.7, tested 4.7.2), `:8` (Android), `:9` ("come from Godot 4.7's metadata", already wrong). `docs/guide/troubleshooting.md:9`.
- `docs/format/README.md:3` ("for Godot 4.7"), `:47,95,309-338`; `:383,399-401` ("Godot 4.7" id paths, correct); `values.md:5`; `diagnostics.md:163,167,359-365,419,423`.
- `llms.txt:3` (4.7+). `src/GodotXaml.Core/README.md:10-11` (`BundledVersions; // "4.7"`). `src/GodotXaml.Cli/README.md:189` ("it carries 4.7").
- `CHANGELOG.md:7-9` (0.6.0: history, "taken from Godot 4.8 beta 2"; correct it in a new entry, not in place). `.github/ISSUE_TEMPLATE/friction.yml:23` (placeholder).
- Messages: `XscnLoading.cs:260`, `TscnToXscn.cs:59`, the parser and writer "needs Godot 4.8 or later".
- Developer docs: `CLAUDE.md:3,19`, `DEVELOPMENT.md:10-11,22-23,62-69,137`, `ARCHITECTURE.md:3,88-89,409`, `DECISIONS.md:73-84`, `docs/README.md` glossary "Embedded scene".

## User moving a project from 4.7 to 4.8 with godot-xaml installed

1. Commit; let `convert`/`upgrade` backups not be the only copy. Undocumented as a 4.8 step.
2. Update addon, `GodotXaml.Core`, CLI and language server together to a release that supports stable (`getting-started.md:60-62`). 0.6.0 does not: it has beta data and the `[resource]` break.
3. Target `net10.0` (`getting-started.md:18`); 4.8 itself requires it. Install the .NET SDK it asks for.
4. Open in the 4.8 editor: Godot rewrites the csproj `Sdk` to 4.8.0 and backs up the old one (DEVELOPMENT.md:60 describes this for the harness only; no user doc). Build, reimport.
5. Scenes: files keep their `x:Godot="4.7"` until saved, then are restamped 4.8 (`upgrading.md:3`). After step 4 unmarked files read as 4.8.
6. Optionally `godot-xaml upgrade --to 4.8 --check`, then without `--check`. `upgrading.md:7` says run it only when release notes say a version changes how a file reads; no doc says what changes for 4.7 to 4.8 (`AnimationNodeBlendSpace2D.triangles`, `EditorSpinSlider.control_state`, research note). GXAML-282 touches the `triangles` warning.
7. Breaks: any scene with a built-in PackedScene sub-resource (headline). A project that came through 4.8 beta with `x:Scene`/embedded scenes has files stable cannot load, and beta-saved `.tscn` files with `[resource]` likewise; neither is documented.
8. `upgrading.md` has no 4.7-to-4.8 section; Getting started says "4.8 beta"; an Android note exists (`limitations.md:8`).

## OPEN DECISIONS

- Beta scene format: (a) remove `x:Scene`, embedded scenes, `GXC0123`, `GX0122`, the reader's 4.8 sections, `tscn48`/`converted48` scene pairs; or (b) keep them as a diagnostic-only refusal so beta files get a clear message; or (c) gate them on a later version in case Godot brings them back. The loader break must be fixed under all three. Recommendation: fix now, then (a) with a kept refusal message.
- Whether to support reading beta-saved files at all (0.6.0 users on beta).
- Whether 4.8 becomes the default proof engine (builders, `toolchain.toml`, GodotSharp packages) with 4.7.2 as the second leg, or the reverse.

## Proposed sub-issues, in order

| # | Title | Goal | Files | Size | Depends on |
|---|---|---|---|---|---|
| 1 | Load PackedScene sub-resources on Godot 4.8 stable | Never write a scene `[resource]`; prove with a run | `XscnToTscn.Scene.cs`, `XscnLoading.cs`, `TscnWriter.cs`, `SceneBackTests*`, `Checks.cs` + `checks.ps1` count | S | none |
| 2 | Retire the beta scene format | Per the decision above | `Core/Tscn/`, `Core/Conversion/`, `Core/Xscn/` (the ARCHITECTURE "Add a format element or a 4.8-only construct" and "new model home" rows), LSP completions, addon strip/refusal, `CliProgramTests.Upgrade.cs`, fixtures, `compare.ps1`, `Compare.cs`, `test-checks.ps1`, `scene48_cases.gd`, DECISIONS, format docs, skill | L | 1, decision |
| 3 | Regenerate metadata and hover docs from 4.8 stable | Replace beta data; new research note; TypingDiff | `metadata/godot-4.8.json`, `metadata/docs/godot-4.8.json`, `tools/metadata-dump/` (check.gd), `BundledMetadataTests`, `DynamicPropertyFamilies` | M | none (GXAML-266 alongside) |
| 4 | Check 4.8 C# names against GodotSharp 4.8.0 | Name tests for both versions | `GodotSharp*Tests.cs`, test csproj, `Directory.Packages.props` | M | 3 |
| 5 | 4.8 value, scene and dynamic-family fixtures | Run the generators under 4.8; coverage and compare read them | `tools/scene-fixtures/`, `tools/value-fixtures/`, `tests/fixtures/`, `DynamicFamilyCoverageTests.cs`, `compare.ps1` | L | 2, 3; GXAML-286 first |
| 6 | Run every harness on 4.8 | checks, compare, export, editor-checks, compare-project; Sdk 4.8.0 build | `godot/*.ps1`, `Harness.psm1`, addon csproj, `export-probe` | M | 1, 3 |
| 7 | Prove a 4.7 project moved to 4.8 | 4.7-marked files (`triangles`, order changes) load and save; `upgrade` round trip | `compare-project.ps1`, `UpgradeCommand.cs` | M | 3, 6; GXAML-282 |
| 8 | Route 4.8 runs and add a CI leg | builders, `toolchain.toml`, `.gate/desktop.toml`, `build-addon.yml` 4.8 matrix | gate config, workflow, DEVELOPMENT | S | 6 |
| 9 | Say 4.8 everywhere a user reads | every line listed above, a 4.7-to-4.8 upgrade section, CHANGELOG | docs, skill, README, llms.txt | M | 1-7; fold GXAML-275 |

Existing items: GXAML-286 (in progress) before 5. GXAML-266 (in progress) with 3. GXAML-288 is obsolete if 2 removes embedded scenes. GXAML-287 gains weight: `_bundled` is how stable stores a built-in scene. GXAML-265 still applies (stable capitalises the connection-field texts and fails a nameless node); re-read its texts against stable. GXAML-282 belongs with 7.

GXAML-270, 278 are independent but 278 matters more with two versions. GXAML-283, 285, 279, 263, 277, 280, 281, 185, 183, 234, 245 are not needed for 4.8 support.

## DOC DRIFT

- `docs/DECISIONS.md:75-82` says 4.8 saves a scene `[resource]` and embedded scenes; 4.8 stable `resource_format_text.cpp:699-704,1860` does not; doc and code both wrong; DECISIONS. Same claim in `docs/format/README.md:309-338`, `diagnostics.md:167,359-365`, `ARCHITECTURE.md:19,255-257`, `docs/README.md` glossary, skill `reference.md:17-18`, `CHANGELOG.md:7`.
- `docs/DECISIONS.md:80` ("the next save in a Godot 4.8 editor writes the nested form"); stable saver writes `_bundled`; doc wrong.
- `docs/DEVELOPMENT.md:69` says `checks.ps1` reads `--version`; `godot/checks.ps1` does not (only `compare.ps1:51`); doc wrong; DEVELOPMENT.
- `docs/DEVELOPMENT.md:62` "Only checks.ps1 and compare.ps1 accept a 4.8 binary"; the other scripts check no version; doc wrong or the refusal is missing; DEVELOPMENT.
- `docs/guide/limitations.md:9` (4.7 metadata only) vs `GodotMetadata.cs:99-105` (4.7 and 4.8); doc wrong.
- `src/GodotXaml.Core/README.md:10` and `src/GodotXaml.Cli/README.md:189` name 4.7 as the only carried version; doc wrong.
- `CLAUDE.md:19` names the beta 2 source and engine "until 4.8 stable replaces both"; stable is out; CLAUDE.md.

## TASK INDEX GAP

Row: "Support a new Godot version (or move a bundled one from beta to stable)": diff the engine source for the saver/loader and ClassDB → `tools/metadata-dump/` → `tools/class-docs/` → `tools/case-tables/` → `Directory.Packages.props` and addon csproj → fixture generators → `godot/*.ps1` and `Harness.psm1` → `.gate/toolchain.toml`, workflows → user docs and skill.

## MISSING ENTRY POINT

none
