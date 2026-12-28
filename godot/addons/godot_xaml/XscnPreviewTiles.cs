using System;
using System.Collections.Generic;
using Godot;
using GodotXaml.Core.Conversion;

namespace GodotXaml.Addon;

/// <summary>What the trial of a built scene's tiles gave.</summary>
/// <param name="Refusal">The error that names a tile whose scene builds nothing, or null when there is none.</param>
/// <param name="TileSetRead">Whether the TileSet of at least one layer was read, a scene tile placed or not.</param>
internal readonly record struct TileTrial(ConversionIssue? Refusal, bool TileSetRead);

/// <summary>
/// Finds a scene tile whose scene Godot builds nothing from. A TileSet keeps such a scene when its first node has a CanvasItem
/// class (TileSetScenesCollectionSource::set_scene_tile_scene), and a tile map inside a tree then reads the node it did not get
/// (TileMapLayer::_scenes_update_cell), which ends the process. Only an instantiation tells such a scene, since
/// PackedScene::can_instantiate is true for it. Main thread only: it calls Godot.
/// </summary>
internal static class XscnPreviewTiles
{
    private const int TransformBits = (int)(
        TileSetAtlasSource.TransformFlipH | TileSetAtlasSource.TransformFlipV | TileSetAtlasSource.TransformTranspose
    );

    /// <summary>
    /// Instantiates the scene of every scene tile that a cell under the root uses, and that a cell under those instances uses,
    /// each scene once. Every instance is freed, and none enters a tree.
    /// </summary>
    /// <param name="root">The root of the built scene, not yet inside a scene tree; the caller keeps it.</param>
    /// <param name="resPath">The document's path, the issue's location.</param>
    /// <returns>An error that names the first tile found whose scene builds nothing, if any, and whether a TileSet was read.</returns>
    internal static TileTrial Try(Node root, string resPath)
    {
        var walk = new Walk();
        ConversionIssue? refusal = BrokenTile(root, parentPath: "", walk) is { } message
            ? new ConversionIssue(ConversionCodes.InstanceNotStripped, ConversionSeverity.Error, message, resPath)
            : null;
        return new TileTrial(refusal, walk.TileSetRead);
    }

    // The scenes tried, by instance id, and whether a layer's TileSet was read, which makes a C# wrapper of it.
    private sealed class Walk
    {
        internal HashSet<ulong> Tried { get; } = [];

        internal bool TileSetRead { get; set; }
    }

    /// <summary>
    /// Lets go of the resources a build read, so their files leave Godot's cache and an edited tile scene is read anew. Called
    /// after a refusal, and when a preview that may hold the project's files is freed (<see cref="PreviewScene.FreeWith"/>), once
    /// the root is freed and every method that held a wrapper has returned.
    /// </summary>
    /// <remarks>
    /// Godot keeps an object's C# wrapper alive while native code refers to the object too, and the wrapper keeps the object: an
    /// instanced scene holds its TileSet, that its source, and that the tile's scene, so each collection frees one link of the
    /// chain. They go on for as long as one frees an object of Godot's; a wrapper other code holds stays.
    /// </remarks>
    internal static void Release()
    {
        XscnLoading.LetGo();
        double before;
        double count = Performance.GetMonitor(Performance.Monitor.ObjectCount);
        do
        {
            before = count;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            count = Performance.GetMonitor(Performance.Monitor.ObjectCount);
        } while (count < before);
    }

    // The parent path is that of the tile map the root is a trial instance for, empty for the document's own root. A scene
    // already tried is not tried again, which also ends a scene that holds itself.
    private static string? BrokenTile(Node root, string parentPath, Walk walk)
    {
        foreach (TileMapLayer layer in TileMapLayers(root))
        {
            foreach ((int source, int tile, PackedScene scene) in PlacedSceneTiles(layer, walk))
            {
                if (walk.Tried.Add(scene.GetInstanceId()) && TrialFailure(PathOf(root, layer, parentPath), source, tile, scene, walk) is { } failure)
                {
                    return failure;
                }
            }
        }

        return null;
    }

    private static string? TrialFailure(string mapPath, int source, int tile, PackedScene scene, Walk walk)
    {
        Node? instance = scene.Instantiate(PackedScene.GenEditState.Disabled);
        if (instance is null)
        {
            return $"the tile map {mapPath} has a scene tile (source {source}, tile {tile}) whose scene builds nothing, "
                + "which ends Godot when the tile is drawn";
        }

        try
        {
            return BrokenTile(instance, mapPath, walk);
        }
        finally
        {
            instance.Free();
        }
    }

    // Internal children too: an old TileMap holds its layers as such.
    private static IEnumerable<TileMapLayer> TileMapLayers(Node root)
    {
        var pending = new Stack<Node>([root]);
        while (pending.TryPop(out Node? node))
        {
            if (node is TileMapLayer layer)
            {
                yield return layer;
            }

            for (int index = node.GetChildCount(includeInternal: true) - 1; index >= 0; index--)
            {
                pending.Push(node.GetChild(index, includeInternal: true));
            }
        }
    }

    // The scene tiles the layer's cells use, each once: Godot instantiates no other (TileMapLayer::_scenes_update_cell). The
    // TileSet, its sources and the scenes can be the project's own cached resources, whose C# wrappers other code may hold,
    // so none is disposed here (see Release).
    private static IEnumerable<(int Source, int Tile, PackedScene Scene)> PlacedSceneTiles(TileMapLayer layer, Walk walk)
    {
        if (layer.TileSet is not { } tileSet)
        {
            yield break;
        }

        walk.TileSetRead = true;
        foreach ((int source, int tile) in PlacedTiles(layer))
        {
            if (
                tileSet.HasSource(source)
                && tileSet.GetSource(source) is TileSetScenesCollectionSource scenes
                && scenes.HasSceneTileId(tile)
                && scenes.GetSceneTileScene(tile) is { } scene
            )
            {
                yield return (source, tile, scene);
            }
        }
    }

    // The source and the alternative tile of every used cell, each pair once. A scenes collection's tile id is its alternative
    // tile, less the bits that flip or turn it, and its one place in the atlas is the origin
    // (TileSetScenesCollectionSource::has_tile, has_alternative_tile).
    private static HashSet<(int Source, int Tile)> PlacedTiles(TileMapLayer layer)
    {
        var placed = new HashSet<(int Source, int Tile)>();
        using var cells = (Godot.Collections.Array)layer.GetUsedCells();
        foreach (Variant item in cells)
        {
            using (item)
            {
                Vector2I cell = item.AsVector2I();
                if (layer.GetCellAtlasCoords(cell) == Vector2I.Zero)
                {
                    placed.Add((layer.GetCellSourceId(cell), layer.GetCellAlternativeTile(cell) & ~TransformBits));
                }
            }
        }

        return placed;
    }

    // The path from the document's root: a tile's instance is a child of its tile map once drawn. The document's root itself,
    // whose path is ".", goes by its name.
    private static string PathOf(Node root, TileMapLayer layer, string parentPath)
    {
        using StringName rootName = root.Name;
        string rootPath = parentPath.Length == 0 ? rootName.ToString() : $"{parentPath}/{rootName}";
        if (layer == root)
        {
            return rootPath;
        }

        using NodePath path = root.GetPathTo(layer);
        return parentPath.Length == 0 ? path.ToString() : $"{rootPath}/{path}";
    }
}
