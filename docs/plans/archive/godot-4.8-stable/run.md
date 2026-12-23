# GXAML-290: godot-xaml on Godot 4.8 stable, measured

Status: resolved. Since this run, root causes 1 (its worst effect), 2, 3 and 4 are fixed but for the beta scene format (GXAML-294) and `observer` (GXAML-308), and the 4.8 export templates are installed. Worktree X:/dev/godot-xaml.wt/gxaml-290-probe at bb3342b. Engine v4.8.stable.mono.official.6b1d9928d, control 4.7.2.stable.mono.official.ed1daf0bf. Paths are relative to the worktree unless absolute; "stable:" is F:/Godot/src-4.8-stable.

## Root causes, by weight

1. **Godot 4.8 stable does not have the scene [resource] section or nested PackedScene sections that beta 2 had.** Stable's loader refuses [resource] in a scene (stable:scene/resources/resource_format_text.cpp:699-704), and its saver writes a built-in PackedScene as `_bundled` (stable: same file, :1860). godot-xaml takes "4.8 or later" as having both (src/GodotXaml.Core/Xscn/XscnFormatVocabulary.cs:97, ReadsScenes :135).
   - The worst effect hits files that use no 4.8 construct: src/GodotXaml.Core/Conversion/XscnToTscn.Scene.cs:107-108 writes [resource] for any scene with a PackedScene sub-resource under 4.8 metadata. The addon saves such a scene with OK, and the saved .xscn then does not load.
2. **The addon project does not build with Godot.NET.Sdk/4.8.0 under -warnaserror**: 40 CS1591 errors. 4.8's source generators emit `protected internal new static partial class GodotInternal` with no doc comment (stable:modules/mono/editor/Godot.NET.Sdk/Godot.SourceGenerators/ScriptMethodsGenerator.cs:209-210), and godot/GodotXaml.Addon.csproj has GenerateDocumentationFile with the repo's TreatWarningsAsErrors. Under 4.8 this fails the .NET publish in every export of export.ps1, which still prints 19/19.
3. **New 4.8 dynamic property keys are missing from src/GodotXaml.Core/Conversion/DynamicPropertyFamilies.cs.** Values survive; the order on the way back to .tscn differs from Godot's.
4. **Line3D is gone**; its base is the non-instantiable LineBase3D. One Core test names Line3D.

## Measurements

| Case, under 4.8 stable | godot-xaml expects | Godot does |
|---|---|---|
| Scene with a built-in PackedScene, no marker | loads | "Unexpected 'resource' tag in a scene file", null |
| Same, x:Godot="4.8" | loads | same error, null |
| Same, x:Godot="4.7" | loads | loads; saving it returns OK and restamps it 4.8; the saved file then fails to load |
| x:Scene ResourceName="Hello" | loads | same error, null |
| Scene saved with resource_name and metadata on the PackedScene | x:Scene kept | Godot's own text saver drops both and returns OK; so does the addon |

Rig: scratch project .tmp/user48 (removed); output in .tmp/user48-run.log and .tmp/user48-probe2b.log. The 4.7-marked row is the control: same content, 4.7 metadata, no [resource] written, and it loads.

## Steps

All through `pwsh -NoProfile -File tools/gate.ps1 run --local --reason "Godot 4.8 stable is on this PC only" --log .tmp/<name>.log ...`. G48 is the 4.8 stable console exe.

### 1. Metadata: exit 0 (dump48.log), output .tmp/m48/godot-4.8.json
`tools/metadata-dump/dump.ps1 -Godot G48 -OutDir .tmp/m48`. check.gd on the result: K1-K24 PASS. Whole diff against metadata/godot-4.8.json:
- Class removed: Line3D. Class added: LineBase3D (not instantiable, no properties; same enums MaterialMode, MeshAlignment, TilingMode).
- Trail3D: parent Line3D -> LineBase3D; the enumType of mesh_alignment, material_mode and tiling_mode follows; it now carries defaultOverrides.
- ShaderGraph: parent RefCounted -> Resource.
- PhysicalBone3D.mass hint string: 0.01,1000,0.01,... -> 0.001,1000,0.001,...
- Shortcut.events hint string: 24/17:InputEvent -> 24/17:InputEvent,-InputEventShortcut.
- Default overrides removed: MultiplayerPeerExtension encode_buffer_max_size and refuse_new_connections; WebRTCDataChannelExtension encode_buffer_max_size.
- No other property, type, enum, default, signal, theme override, global enum or order change.
- Fix: commit the regenerated file.

### 2. Hover docs: exit 0, 165 s (docs48.log), output .tmp/m48/docs-4.8.json
`tools/class-docs/generate.ps1 -GodotSource F:/Godot/src-4.8-stable -Metadata .tmp/m48/godot-4.8.json -GodotVersion 4.8.0 -Out .tmp/m48/docs-4.8.json`: 1064 classes, 26 metadata classes with no doc file.
- Class entries: LineBase3D added, Line3D removed. 14 other classes changed: 17 members, 7 constants and 1 signal reworded, 2 members added, 1 removed (all three in ProjectSettings), and class text in StatusIndicator and TextureRect.
- Reworded: Animation, EditorSettings, GLTFPhysicsShape, GPUParticles3D, GraphEdit, Light3D, ProjectSettings, ScriptLanguage, SpinBox (format, plural_format), StatusIndicator, TabContainer, TextureRect, Trail3D, WebXRInterface.
- Fix: commit the regenerated file.

### 3. Case tables: exit 0 (cases48.log)
`tools/case-tables/generate.ps1 -Ucaps F:/Godot/src-4.8-stable/core/string/ucaps.h -Out .tmp/m48/GodotCaseTables.g.cs -GodotVersion 4.8.0`: 1525 and 1508 pairs, identical to the committed ones. Only the header's version and path lines differ. Fix: the default -GodotVersion in generate.ps1:37 and the header.

### 4. Fixtures
**tscn48**: `tools/scene-fixtures/generate.ps1 -FourEight -Godot G48 -OutDir .tmp/tscn48`, exit 0, 7 files (fix48.log). Apart from unique_id, only embedded_target.tscn is the same.
- scene_meta: no [resource]; resource_name and metadata/answer are lost.
- embedded_empty: no [resource].
- embedded_only, embedded_scene, embedded_instance, scene_holder.tres: the nested nodes, connections and editables become a `_bundled` dictionary, and the scenes have no [resource]. embedded_scene also loses its two scene metadata entries.
- blend2d_scripted.* is not written by the generator, so it has no stable counterpart.

**4.7 fixtures resaved** (45 files, .tmp/resave/{47raw,47edit,48raw,48edit}, all exit 0, no load or save failure):
- raw (load, save): 4.8 and 4.7.2 write identical bytes for all 45.
- edit (instantiate with GEN_EDIT_STATE_MAIN, repack, save; scenes only), 4.8 against 4.7.2, additions only:
  - bones/N/skin_scale = Vector3(1, 1, 1) on every Skeleton3D bone: bone_chain_settings, physics_bones, skeleton_bones, two_bone_ik_modifiers.
  - settings/N/joints/M/use_rest_for_limitation = false: bone_chain_settings.
  - settings/N/global = false on copy and convert transform modifiers: two_bone_ik_modifiers.
  - parameters/observer = null: animation_player_library.
- edit also changes placeholder, placeholder_order, shader_parameters and skeleton_modification_chains against the fixtures, identically under both engines: an effect of the repacking script, not of 4.8.
- CLI round trip of the 48edit set with stable metadata: every value kept. Order moved in skeleton_bones (2 lines) and two_bone_ik_modifiers (72 lines); 0 lines in both for the 47edit set.

**Other new 4.8 dynamic properties** (dyn48*.log):
- theme_override_sounds/*: round-trips exactly, as ThemeOverrideSounds.*.
- Theme `<Type>/sounds/*`: kept, 2 lines reordered; no row in the Theme pattern (:600).
- BoneSpaceAdjuster3D settings/N/*: no row, so entries come back in name order (settings/10 before settings/2). Read back in Godot, the values sampled were equal.
- A VisualShader holding a VisualShaderNodeGroup, and AnimationNodeBlendSpace2D.triangles: exact.
- ShaderGraph as a resource of its own was not exercised; it has no row.

### 5. Checks and compare
**checks.ps1: exit 1, 178/180** (checks48.log).
- C180 AFourEightSaveOfSceneContentRoundTrips: saved text has no x:Scene, and the file does not load. Root cause 1.
- C181 AScriptsOffPreviewOfAnEmbeddedSceneRunsNoProjectCode: the preview has no root ("Unknown tag 'sub_resource' in file"). Root cause 1.

**compare.ps1: exit 1, 47/53** (compare48.log). embedded_empty, embedded_instance, embedded_only, embedded_scene, scene_meta and scene_holder fail with "did not load" on both sides: Godot refuses the committed beta 2 source files too. Root cause 1. embedded_target and all 46 of the 4.7 set pass.

With stable metadata swapped into a scratch copy, both give the same results (stable-checks.log, stable-compare.log). checks.ps1 and compare.ps1 were not run under 4.7.2 here.

**Skipped by version**: C180 and C181 only (Checks.cs:8685 FourEightRuns, used at :8691 and :8909); they pass without asserting under 4.7.2. No check is skipped under 4.8.
**Faked by version** (XscnMetadata.RunningVersion):
- as 4.7: C145, C146, C152, C159, C160, C161, C177
- as 4.8: C151, C162, C175
- as 4.99: C149
- as a version passed in: C147, C148

C162 and C175 pass while resting on "4.8 loads x:Scene", which is false on stable. C152's scene uses Line3D (Checks.cs:149).

### 6. Export
Only 4.7.2.stable.mono templates are installed; 4.8.stable.mono is missing. export.ps1 uses --export-pack only, which skips the template check (stable:editor/editor_node.cpp:1447 against :1470), so I ran it.
- First run: exit 1, 18/19 (export48.log). EXPORT all failed on godot/cases/embedded_*, left there by compare.ps1.
- After moving those leftovers to the Recycle Bin: exit 0, 19/19 (export48b.log), but each of the 7 exports logs "Export .NET Project: Failed to build project". Root cause 2. The packs hold the converted scenes, but the project's .NET publish failed.
- 4.7.2 control: exit 0, 19/19, no such line (export47.log).
- A templated export, and running an exported game, are untested under 4.8.

### 7. The addon as a user has it
Scratch project: Godot.NET.Sdk/4.8.0, net10.0, PackageReference GodotXaml.Core 0.6.0, addons/ copied from the worktree (no diff from tag v0.6.0).
- dotnet build: exit 0, 0 warnings, 0 errors; -c ExportRelease the same.
- --import twice: exit 0, no warning or error.
- The guide's main_menu.xscn loads, instantiates and saves; it gains x:Godot="4.8".
- New 4.8 content saves and reloads: Trail3D, SpinBox.Format, Label.ResizeFontToFit, SizeFlagsHorizontal="Maximize".
- Failures: every scene with a built-in PackedScene, and x:Scene (table above).
- --export-pack: exit 0, the .NET publish succeeds; the unloadable scenes are reported as "ERROR: godot-xaml:". A user project with GenerateDocumentationFile and warnings as errors would meet root cause 2 (inferred, not run).

### 8. Test suites with stable metadata and docs (git archive of HEAD in .tmp/stable, removed)
- Build: exit 0, 0 warnings.
- Core: exit 2, 2319 of 2320 pass. StableKeyTests.APreviousFileReadWithNewerMetadataPairsItsEntriesWithThatMetadata fails: GX0107 "No Godot class is named Line3D" (tests/GodotXaml.Core.Tests/Conversion/StableKeyTests.cs:54, asserted at :60). Fix: Trail3D in place of Line3D at :54 and :67, and in Checks.cs:149.
- CLI: exit 0, 344 of 344. LanguageServer (extra): exit 0, 163 of 163.
- These suites cannot see root cause 1: their 4.8 fixtures are beta 2's.

## Fixes

1. **Scene constructs.** No Godot in hand but beta 2 reads them. Smallest change: make XscnFormatVocabulary.ScenesSince (:97) a version no bundled metadata reaches, so ReadsScenes is false for 4.8. That one gate drives HasSceneResourceSection (XscnToTscn.Scene.cs:107), the GXC0123 refusals in XscnToTscn.cs:97 and TscnToXscn.cs, GX0122, and the addon's RunningOlderThanScenes (XscnLoading.cs:244).

   x:Scene is then refused with a clear message instead of a Godot parse error. The messages, guides and DECISIONS.md that say "Godot 4.8 or later" change with it, as do the 4.8 fixtures, goldens, their tests and checks C159-C162, C175, C177, C180, C181. **Owner's decision:** switch the feature off this way, or remove it.
   - It must not touch the `_bundled` path that works under 4.7 metadata.
   - Not built or tried; the 4.7-marked control is the evidence for it.
2. **CS1591.** Add CS1591 to NoWarn in godot/GodotXaml.Addon.csproj. Separately, make godot/export.ps1 (Test-CleanExport) fail on "Export .NET Project: Failed to build project".
3. **DynamicPropertyFamilies.cs.** "skin_scale" after "scale" in BoneKeys (:46); "global" before "relative" in CopyKeys (:366) and ConvertKeys (:369-381); "sounds" in the Theme pattern (:600); a SizedFirst row for BoneSpaceAdjuster3D sized by setting_size with keys bone_name, bone, use_bone_skin_scale, bone_scale (stable:scene/3d/bone_space_adjuster_3d.cpp). EveryFamilyClassIsAGodotClass requires each family class in every bundled version, so that row needs a per-version allowance.
4. **Regenerate** metadata, docs and the case-table header; replace Line3D in the test and the check.
5. **Text that still says beta 2:** README.md, CLAUDE.md, docs/README.md, docs/DEVELOPMENT.md, docs/ARCHITECTURE.md, docs/guide/getting-started.md, godot/test-checks.ps1, tools/case-tables/generate.ps1, tools/scene-fixtures/README.md, TscnWriterTests.cs. docs/guide/limitations.md:7,9 speaks of 4.7 only.

## Failing tests

For tests/GodotXaml.Core.Tests/Conversion/SceneBackTests.FourEight.cs. Run in the scratch copy: 5 failures (1 fact, 4 theory cases), 109 others pass (probe-test.log). The first fails because the converted text holds [resource], which Godot refuses; the second compares against the order Godot's own _get_property_list gives.

```csharp
    // Godot 4.8 stable saves a built-in PackedScene as _bundled and refuses a scene file with a [resource] section
    // (4.8-stable scene/resources/resource_format_text.cpp:699-704), as 4.7 does.
    [Fact]
    public void AFourEightSceneWithABundledPackedSceneGetsNoResourceSection()
    {
        var packed = new XscnResource
        {
            Type = Class48("PackedScene"),
            Properties = [new XscnProperty("_bundled", new XscnScalar(new GodotInt(0)))],
        };
        var root = new XscnNode
        {
            Type = Class48("Node"),
            Name = "Root",
            Properties = [new XscnProperty("metadata/scene", new XscnInline(packed))],
        };
        var document = new XscnDocument(XscnDocumentKind.Scene, [], [], [], root, null);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(document, Metadata48, Options);

        Assert.Empty(back.Issues);
        Assert.Equal("PackedScene", Assert.Single(back.Document.SubResources).Type);
        Assert.DoesNotContain("[resource]", TscnWriter.Write(back.Document), StringComparison.Ordinal);
    }

    // The keys Godot 4.8 added to a bone and to a transform modifier's setting keep the place its _get_property_list gives them.
    [Theory]
    [InlineData("Skeleton3D", "bones/0/name = \"b\"\nbones/0/scale = Vector3(1, 1, 1)\nbones/0/skin_scale = Vector3(2, 1, 1)\nbones/0/bone_meta/tag = 1\n")]
    [InlineData("CopyTransformModifier3D", "setting_count = 1\nsettings/0/invert = 1\nsettings/0/global = true\nsettings/0/relative = false\nsettings/0/additive = true\n")]
    [InlineData("ConvertTransformModifier3D", "setting_count = 1\nsettings/0/reference/range_max = 1.0\nsettings/0/global = true\nsettings/0/relative = false\n")]
    [InlineData("BoneSpaceAdjuster3D", "setting_size = 1\nsettings/0/bone_name = &\"b\"\nsettings/0/bone = 0\nsettings/0/use_bone_skin_scale = false\nsettings/0/bone_scale = Vector3(1, 2, 1)\n")]
    public void AFourEightDynamicKeyKeepsGodotsOrder(string type, string properties)
    {
        TscnDocument saved = TscnReader.Read($"[gd_scene format=3]\n\n[node name=\"Root\" type=\"{type}\"]\n{properties}");

        ConversionResult<XscnDocument> forward = TscnToXscn.Convert(saved, Metadata48, Options);
        string written = XscnWriter.Write(forward.Document, Metadata48);
        XscnParseResult parsed = XscnParser.Parse(written, XscnDocumentKind.Scene, Metadata48);
        ConversionResult<TscnDocument> back = XscnToTscn.Convert(parsed.Document, Metadata48, Options);

        Assert.Equal(
            Assert.Single(saved.Nodes).Properties.Select(property => property.Name),
            Assert.Single(back.Document.Nodes).Properties.Select(property => property.Name)
        );
    }
```

## Ruled out

- The metadata swap causes the check and compare failures: same failures with either file.
- 4.8 rewrites 4.7 scenes on a plain resave: 45 of 45 byte-identical to 4.7.2.
- The publish failure is general: absent under 4.7.2, and absent in the user project.
- EXPORT all fails on 4.8 by itself: it passes once compare's leftovers are gone.

## Tree state

`git status --short`: empty. HEAD bb3342b. No process of mine is left. One probe script of mine had a parse error and hung until I stopped its own gate job.
Moved to the Recycle Bin: the scratch projects (.tmp/stable, user48, dyn48, rt, rt7), godot/.godot, godot/cases and the copied fixture scripts, the Core bin and obj, tools/scene-fixtures/cases, two app_userdata folders, two Godot build-log folders, and 48 temp files the addon kept in %TEMP%/godot-xaml that my logs name.
Kept in X:/dev/godot-xaml.wt/gxaml-290-probe/.tmp: m48/, tscn48/, resave/ and the logs.

## Not covered

- godot/editor-checks.ps1 under 4.8: not asked for, and it is documented as 4.7 only.
- Exports with 4.8 templates.

## Lessons for docs/DEVELOPMENT.md

- "Export proof": compare.ps1 leaves godot/cases/, which the "all resources" presets export; clear it first.
- "Export proof": a passing export.ps1 does not show that the .NET publish worked.
- "The metadata file": regenerate -FourEight fixtures at stable too; a beta's file format can be withdrawn.
