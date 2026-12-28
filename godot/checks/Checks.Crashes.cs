using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.AddonChecks;

// Documents that make Godot's own code read past an array or through a null node, which ends the process.
public partial class Checks
{
    // The delay-load error of a Godot that died in its own Windows start-up (docs/DEVELOPMENT.md); it is started once more.
    private const int StartupCrashExitCode = unchecked((int)0xC06D007F);

    private const string InstancedChildPath = OutFolder + "instanced_child.tscn";

    private const string InstancingParentPath = OutFolder + "instancing_parent.xscn";

    private static readonly string[] FirstNodeOwners = ["X", "", "../X"];

    private static readonly bool[] ScriptsOffAndAllowed = [false, true];

    // A hang guard, not a time budget: the child loads one small file and quits.
    private static readonly TimeSpan SurvivalHangGuard = TimeSpan.FromMinutes(2);

    // C352: a built-in scene that names a value or a bind it does not hold loads, as Godot loads the same .tscn. Each file is
    // loaded in a Godot of its own, since the fault ends the process.
    private static string AMalformedBuiltInSceneLoads() =>
        Failures(
            MalformedLoadFailure("a value the variants hold", CrashBundledValue("Vector2(1, 2)", 0)),
            MalformedLoadFailure("a value past the variants", CrashBundledValue("Vector2(1, 2)", 5)),
            MalformedLoadFailure("a value of -1", CrashBundledValue("Vector2(1, 2)", -1)),
            MalformedLoadFailure("a value over no variants", CrashBundledValue("", 0)),
            MalformedLoadFailure("a bind past the variants", CrashBundledBind(7)),
            MalformedLoadFailure("a bind of -1", CrashBundledBind(-1))
        );

    private static string CrashBundledValue(string variants, int value) =>
        Bundled("\"Root\", \"Node2D\", \"position\"", variants, 1, $"-1, -1, 1, 0, -1, 1, 2, {value}, 0");

    private static string CrashBundledBind(int bind) =>
        Bundled("\"Root\", \"Node2D\", \"ready\", \"set_name\"", "\"x\"", 1, "-1, -1, 1, 0, -1, 0, 0")
            .Replace(
                "\"conn_count\": 0, \"conns\": PackedInt32Array()",
                $"\"conn_count\": 1, \"conns\": PackedInt32Array(0, 0, 2, 3, 2, 1, {bind}, 0)",
                StringComparison.Ordinal
            );

    // The scene in an .xscn and in an .xres, which take the load route's one walk.
    private static string MalformedLoadFailure(string what, string bundled)
    {
        const string scene = OutFolder + "malformed.xscn";
        const string resource = OutFolder + "malformed.xres";
        string held = $"<PackedScene _Bundled='{bundled}' />";
        return Failures(
            WithOutFile(
                scene,
                $"<Control {PreviewWorldNamespace} Name=\"Root\">\n  <Control.Metadata.held>\n    {held}\n"
                    + "  </Control.Metadata.held>\n</Control>\n",
                () => SurvivalFailure($"{what}, in an .xscn", scene)
            ),
            WithOutFile(
                resource,
                $"<Resource {PreviewWorldNamespace}>\n  <Resource.Metadata.held>\n    {held}\n  </Resource.Metadata.held>\n</Resource>\n",
                () => SurvivalFailure($"{what}, in an .xres", resource)
            )
        );
    }

    // What the exit code of a Godot that loads the file says went wrong, or nothing when the file loaded.
    private static string SurvivalFailure(string what, string path)
    {
        int? code = SurvivalExitCode(path);
        code = code == StartupCrashExitCode ? SurvivalExitCode(path) : code;
        return code switch
        {
            Survives.Loaded => "",
            null => $"{what}: Godot hung loading it",
            _ => $"{what}: Godot ended with 0x{code:X8} loading it",
        };
    }

    // Null for a Godot stopped by the hang guard.
    private static int? SurvivalExitCode(string path)
    {
        var start = new ProcessStartInfo(OS.GetExecutablePath()) { UseShellExecute = false };
        string[] arguments =
        [
            "--headless",
            "--path",
            Globalized("res://"),
            "--scene",
            "res://checks/Survives.tscn",
            "--",
            Survives.LoadArgument + path,
        ];
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process child = Process.Start(start) ?? throw new InvalidOperationException($"{start.FileName} did not start");
        if (child.WaitForExit(SurvivalHangGuard))
        {
            return child.ExitCode;
        }

        child.Kill(entireProcessTree: true);
        return null;
    }

    // C366: a loaded scene that is let go leaves no scene it instances in Godot's cache, so an edited one is read anew. No
    // collection runs in between, which would let go of a wrapper the load made of the instanced scene.
    private async Task<string> ADroppedSceneLeavesNoInstancedSceneInTheCache()
    {
        DeleteFolder(OutFolder);
        Directory.CreateDirectory(Globalized(OutFolder));
        try
        {
            File.WriteAllText(Globalized(InstancedChildPath), "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node2D\"]\n");
            File.WriteAllText(Globalized(InstancingParentPath), InstancingScene(InstancedChildPath));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (!GC.TryStartNoGCRegion(NoGcRegionBytes))
            {
                return $"no no-GC region of {NoGcRegionBytes / (1024 * 1024)} MB could be started";
            }

            string failure = "";
            try
            {
                failure = await InstancedSceneCacheFailure();
            }
            finally
            {
                try
                {
                    GC.EndNoGCRegion();
                }
                catch (InvalidOperationException exception)
                {
                    failure = Failures(failure, $"a GC ran inside the no-GC region: {exception.Message}");
                }
            }

            return failure;
        }
        finally
        {
            DeleteFolder(OutFolder);
        }
    }

    // The loader lets go of what it returned a frame later (DroppedSceneLeavesTheCache).
    private async Task<string> InstancedSceneCacheFailure()
    {
        Resource? loaded = ResourceLoader.Load(InstancingParentPath);
        bool cachedWhileHeld = ResourceLoader.HasCached(InstancedChildPath);
        loaded?.Dispose();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        return Failures(
            loaded is null ? $"{InstancingParentPath} did not load" : "",
            cachedWhileHeld ? "" : $"{InstancedChildPath} was not cached while the scene that instances it was held",
            ResourceLoader.HasCached(InstancedChildPath) ? $"{InstancedChildPath} is still cached after the scene that instances it was dropped" : ""
        );
    }

    // C353: Godot looks the owner of a scene's first node up through a root that is not made yet, so no text the addon hands
    // Godot gives that node one. A child's owner stays.
    private static string NoTextGivesTheFirstNodeAnOwner() => Failures([.. FirstNodeOwners.SelectMany(FirstNodeOwnerFailures), ChildOwnerFailure()]);

    private static IEnumerable<string> FirstNodeOwnerFailures(string owner)
    {
        string scene = $"[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node2D\" owner=\"{owner}\"]\n";
        TscnDocument stripped = XscnPreviewScene.WithoutScripts(TscnReader.Read(scene));
        yield return OwnerFailure($"a stripped .tscn with owner \"{owner}\"", TscnWriter.Write(stripped));
        string text = $"<Node2D {PreviewWorldNamespace} Name=\"Root\" x:Owner=\"{owner}\" />\n";
        XscnParseResult parsed = XscnParser.Parse(text, XscnDocumentKind.Scene, XscnMetadata.Value);
        TscnDocument converted = XscnLoading.ToTscn(parsed.Document, PreviewPath).Document;
        yield return OwnerFailure($"an .xscn with owner \"{owner}\"", TscnWriter.Write(converted));
    }

    private static string OwnerFailure(string what, string written) =>
        written.Contains(" owner=", StringComparison.Ordinal) ? $"{what} is written with it: \"{Escaped(written)}\"" : "";

    private static string ChildOwnerFailure()
    {
        const string scene =
            "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node2D\"]\n\n" + "[node name=\"C\" type=\"Node2D\" parent=\".\" owner=\"I\"]\n";
        string written = TscnWriter.Write(TscnReader.Read(scene));
        return written.Contains(" owner=\"I\"", StringComparison.Ordinal) ? "" : $"a child lost its owner: \"{Escaped(written)}\"";
    }

    // C354: a scene tile whose scene Godot builds nothing from ends the process as the tile map instances it, so its document
    // previews nothing, with an issue, with scripts off and allowed. Nothing here is put in the tree, where Godot would crash.
    private static string APreviewRefusesASceneTileThatGivesNothing()
    {
        const string root = "[node name=\"Root\" type=\"Node2D\"]\n\n";
        const string parented = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node2D\" parent=\".\"]\n";
        const string orphan = "[gd_scene format=3]\n\n" + root + "[node name=\"C\" type=\"Node2D\"]\n";
        const string child = root + "[node name=\"C\" parent=\".\" instance=ExtResource(\"1_i\")]\n";
        const string empty = "[gd_resource type=\"PackedScene\" format=3]\n\n[resource]\n";
        string nested = "[gd_scene format=3]\n\n" + SceneExt("PackedScene", "tile_inner.tscn") + child;
        string holding = "[gd_scene format=3]\n\n" + SceneExt("Resource", "tile_inner.tres") + child;
        string tiled = TileSetScene(SceneExt("PackedScene", "tile_inner.tscn"), "ExtResource(\"1_i\")");
        return Failures(
            TileFailure("a first node with a parent", "Inst", ("tile_scene.tscn", parented)),
            TileFailure("a later node with no parent", "Inst", ("tile_scene.tscn", orphan)),
            TileFailure("an instance of a scene that gives nothing", "Inst", ("tile_scene.tscn", nested), ("tile_inner.tscn", parented)),
            TileFailure("an instance of an empty PackedScene", "Inst", ("tile_scene.tscn", holding), ("tile_inner.tres", empty)),
            TileFailure("a tile map inside the tile's scene", "Inst/Root", ("tile_scene.tscn", tiled), ("tile_inner.tscn", parented)),
            TileFailure("a scene of one node", refusedMap: null, ("tile_scene.tscn", "[gd_scene format=3]\n\n" + root)),
            UnplacedTileFailure("[gd_scene format=3]\n\n" + root, parented),
            EditedTileFailure("[gd_scene format=3]\n\n" + root, parented),
            ReadTileSetFailure("an atlas source alone", "[sub_resource type=\"TileSetAtlasSource\" id=\"S\"]\n"),
            ReadTileSetFailure(
                "a scene tile that no cell uses",
                SceneExt("PackedScene", "tile_scene.tscn")
                    + "[sub_resource type=\"TileSetScenesCollectionSource\" id=\"S\"]\nscenes/1/scene = ExtResource(\"1_i\")\n"
            ),
            SelfHoldingTileFailure()
        );
    }

    // With scripts allowed the trial reads a tile map's TileSet whether or not a scene tile is placed: once the preview is
    // freed, the TileSet's file has left Godot's cache. The section is the TileSet's one source, S.
    private static string ReadTileSetFailure(string what, string section)
    {
        const string tileSet = OutFolder + "tile_set.tres";
        return WithOutFile(
            OutFolder + "tile_map.tscn",
            "[gd_scene format=3]\n\n"
                + SceneExt("TileSet", "tile_set.tres")
                + "[node name=\"Root\" type=\"TileMapLayer\"]\ntile_set = ExtResource(\"1_i\")\n",
            () =>
            {
                string scene = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node2D\"]\n";
                File.WriteAllText(Globalized(OutFolder + "tile_scene.tscn"), scene);
                string text = $"[gd_resource type=\"TileSet\" format=3]\n\n{section}\n[resource]\nsources/0 = SubResource(\"S\")\n";
                File.WriteAllText(Globalized(tileSet), text);
                using var setting = new PreviewSettingScope();
                ProjectSettings.SetSetting(PreviewScriptsSetting, true);
                PreviewScene preview = XscnPreviewScene.Instantiate(
                    InstancingScene(OutFolder + "tile_map.tscn"),
                    PreviewPath,
                    scriptsRequested: true
                );
                bool gave = preview.Root is not null;
                bool cachedWhileHeld = ResourceLoader.HasCached(tileSet);
                preview.Free();
                return Failures(
                    gave ? "" : $"{what}: the preview has no root: {PreviewProblems(preview)}",
                    cachedWhileHeld ? "" : $"{what}: {tileSet} was not cached while the preview was held",
                    ResourceLoader.HasCached(tileSet) ? $"{what}: {tileSet} is still cached after the preview was freed" : ""
                );
            }
        );
    }

    // A tile map whose scene tile is the scene that holds the map, which no file can say, since Godot refuses a cyclic load:
    // the trial ends, and refuses nothing.
    private static string SelfHoldingTileFailure()
    {
        using var scene = new PackedScene();
        using var source = new TileSetScenesCollectionSource();
        using var tileSet = new TileSet();
        var layer = new TileMapLayer { Name = "Root", TileSet = tileSet };
        int tile = source.CreateSceneTile(scene);
        layer.SetCell(Vector2I.Zero, tileSet.AddSource(source), Vector2I.Zero, tile);
        Error packed = scene.Pack(layer);
        layer.Free();
        source.SetSceneTileScene(tile, scene);
        try
        {
            bool held = source.GetSceneTileScene(tile) == scene;
            Node root = scene.Instantiate();
            bool placed = root is TileMapLayer map && map.GetCellAlternativeTile(Vector2I.Zero) == tile;
            TileTrial trial = XscnPreviewTiles.Try(root, PreviewPath);
            root.Free();
            return packed == Error.Ok && held && placed && trial.Refusal is null
                ? ""
                : $"a scene that holds itself: packed: {packed}, held: {held}, placed: {placed}, refusal: {trial.Refusal?.Message}";
        }
        finally
        {
            source.SetSceneTileScene(tile, null);
        }
    }

    // What is wrong with the previews of a tile map whose one tile is the first file; refusedMap is the path of the tile map
    // the refusal names, null when the document previews.
    private static string TileFailure(string what, string? refusedMap, params (string Name, string Text)[] files) =>
        TileMapFailure(what, refusedMap, TileSetScene(SceneExt("PackedScene", files[0].Name), "ExtResource(\"1_i\")"), files);

    // A tile that no cell uses is never drawn, so a broken one refuses nothing. Tile 1 has the cell, tile 2 none.
    private static string UnplacedTileFailure(string good, string broken)
    {
        string resources =
            SceneExt("PackedScene", "tile_scene.tscn")
            + SceneExt("PackedScene", "tile_unplaced.tscn").Replace("id=\"1_i\"", "id=\"2_i\"", StringComparison.Ordinal);
        return TileMapFailure(
            "a broken tile that no cell uses",
            refusedMap: null,
            TileSetScene(resources, "ExtResource(\"1_i\")\nscenes/2/scene = ExtResource(\"2_i\")"),
            [("tile_scene.tscn", good), ("tile_unplaced.tscn", broken)]
        );
    }

    // With scripts allowed the trial reads the project's own files: once a preview is freed, the next one reads a tile's
    // edited file, not the old scene from Godot's cache.
    private static string EditedTileFailure(string good, string broken) =>
        WithOutFile(
            OutFolder + "tile_map.tscn",
            TileSetScene(SceneExt("PackedScene", "tile_scene.tscn"), "ExtResource(\"1_i\")"),
            () =>
            {
                string tile = Globalized(OutFolder + "tile_scene.tscn");
                File.WriteAllText(tile, good);
                using var setting = new PreviewSettingScope();
                string before = TilePreviewFailure("a tile before its edit", refusedMap: null, scripts: true);
                File.WriteAllText(tile, broken);
                return Failures(before, TilePreviewFailure("a tile broken after a preview", "Inst", scripts: true));
            }
        );

    private static string TileMapFailure(string what, string? refusedMap, string map, (string Name, string Text)[] files) =>
        WithOutFile(
            OutFolder + "tile_map.tscn",
            map,
            () =>
            {
                foreach ((string name, string text) in files)
                {
                    File.WriteAllText(Globalized(OutFolder + name), text);
                }

                using var setting = new PreviewSettingScope();
                return Failures([.. ScriptsOffAndAllowed.Select(scripts => TilePreviewFailure($"{what}, scripts {scripts}", refusedMap, scripts))]);
            }
        );

    private static string TilePreviewFailure(string what, string? refusedMap, bool scripts)
    {
        ProjectSettings.SetSetting(PreviewScriptsSetting, scripts);
        PreviewScene preview = XscnPreviewScene.Instantiate(InstancingScene(OutFolder + "tile_map.tscn"), PreviewPath, scripts);
        bool gave = preview.Root is not null;
        preview.Free();
        string expected = refusedMap is null
            ? ""
            : $"{ConversionCodes.InstanceNotStripped} the tile map {refusedMap} has a scene tile (source 0, tile 1) whose scene builds nothing, "
                + "which ends Godot when the tile is drawn";
        string problems = PreviewProblems(preview);
        return gave == refusedMap is null && problems == expected ? "" : $"{what}: root: {gave}, problems: [{problems}]";
    }
}
