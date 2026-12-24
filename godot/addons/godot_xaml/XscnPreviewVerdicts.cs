using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Godot;
using FileAccess = Godot.FileAccess;

namespace GodotXaml.Addon;

internal static partial class XscnPreviewStrings
{
    // Why a path cannot be loaded as it is on disk with scripts off, null when it can, and the work of loading the shader
    // files it reaches.
    internal readonly record struct Verdict(string? Refusal, long Cost);

    /// <summary>
    /// A preview's answers for the paths its documents name: each path judged by the files Godot may load for it and, where
    /// one is a shader file, by everything it includes. It also holds what one preview may ask about and make Godot do, so one
    /// instance serves one preview. Main thread only: it calls Godot.
    /// </summary>
    internal sealed class Verdicts
    {
        // The most distinct paths the texts and shader files of a preview ask about: each one probes the disk.
        private const int MaxAsked = 65_536;

        // The most work one shader file, and all that a preview loads together, may give Godot, in bytes read, each file
        // counted as FileCost more. An include that fails to preprocess drops the files it included
        // (scene/resources/shader_include.cpp, ShaderInclude::set_code), so its includer loads them all again: each link of a
        // chain doubles the work of those after it, and a few small files could hold the editor for hours.
        private const long MaxCost = 67_108_864;
        private const long FileCost = 4096;

        private readonly Dictionary<string, Verdict> known = new(StringComparer.Ordinal);

        // The paths the texts and shader files asked about.
        private readonly HashSet<string> asked = new(StringComparer.Ordinal);

        // What each path's files are by themselves, so a walk that meets a path again does not probe the disk for it again.
        private readonly Dictionary<string, Probe> probes = new(StringComparer.Ordinal);

        private readonly XscnPreviewShaderFiles shaderFiles = new();

        // The referenced files whose work is in the total.
        private readonly HashSet<string> kept = new(StringComparer.Ordinal);

        private long spent;

        /// <summary>Counts a path a text or a shader file asks about, before anything is asked about it.</summary>
        /// <param name="path">The resolved path.</param>
        /// <returns>False for a new path when the preview has asked about as many as it may.</returns>
        internal bool TryCount(string path) => asked.Contains(path) || (asked.Count < MaxAsked && asked.Add(path));

        /// <summary>Adds the work of one load to the preview's total.</summary>
        /// <param name="cost">The work.</param>
        /// <returns>False, with nothing added, when the total would pass its limit.</returns>
        internal bool TrySpend(long cost)
        {
            if (cost > MaxCost - spent)
            {
                return false;
            }

            spent += cost;
            return true;
        }

        /// <summary>
        /// Why a file the document references, and the preview would keep as it is on disk, cannot be loaded. The work of
        /// loading it is added to the preview's total once, since Godot caches the resource for every other reference to it.
        /// </summary>
        /// <param name="path">The resolved path.</param>
        /// <returns>The reason, or null when it can be loaded.</returns>
        internal string? KeptRefusal(string path)
        {
            Verdict verdict = Of(path);
            if (verdict.Refusal is not null || kept.Contains(path))
            {
                return verdict.Refusal;
            }

            if (!TrySpend(verdict.Cost))
            {
                return XscnPreviewShaderFiles.TooLongRefusal(path);
            }

            kept.Add(path);
            return null;
        }

        /// <summary>Judges a path loaded as it is on disk with scripts off.</summary>
        /// <param name="path">The resolved path.</param>
        /// <returns>
        /// The verdict, with no refusal when the path names nothing or only files that run no code, reach none that do and are
        /// within the preview's limits.
        /// </returns>
        internal Verdict Of(string path)
        {
            if (known.TryGetValue(path, out Verdict answer))
            {
                return answer;
            }

            // Files can include each other, so no path but the one asked for has an answer until the whole walk has found
            // nothing to refuse.
            var walk = new Walk(path);
            if ((Walked(walk) ?? Costed(path, walk)) is { } refusal)
            {
                return known[path] = new Verdict(refusal, Cost: 0);
            }

            foreach ((string safe, long cost) in walk.Costs)
            {
                known[safe] = new Verdict(Refusal: null, cost);
            }

            return known[path];
        }

        // What a path's files are by themselves: the first reason among them, or those that are shader files.
        private sealed record Probe(string? Refusal, ImmutableArray<PreviewLoadedFile> ShaderFiles);

        // A shader file of a walk: how a message names it, its bytes and the paths it asks for.
        private sealed record WalkedFile(string Named, long Length, HashSet<string> Includes);

        // One walk over everything a path reaches.
        private sealed class Walk
        {
            internal Walk(string root)
            {
                Files.Add(root, []);
                Waiting.Enqueue((root, null));
            }

            // The paths still to judge, each with the name of the shader file that includes it.
            internal Queue<(string Asked, string? Includer)> Waiting { get; } = new();

            // The shader files Godot may load for each path met.
            internal Dictionary<string, List<WalkedFile>> Files { get; } = new(StringComparer.Ordinal);

            // The file whose cost is being added up for each path that has no cost yet.
            internal Dictionary<string, string> Open { get; } = new(StringComparer.Ordinal);

            internal Dictionary<string, long> Costs { get; } = new(StringComparer.Ordinal);
        }

        // The first reason among the path and all its shader files reach. Godot loads an include before it looks at how deep
        // it is (shader_preprocessor.cpp), so its own limit ends nothing and every include is followed.
        private string? Walked(Walk walk)
        {
            while (walk.Waiting.TryDequeue(out (string Asked, string? Includer) next))
            {
                Probe probe = Probed(next.Asked);
                if (probe.Refusal is { } refusal)
                {
                    return next.Includer is { } includer ? IncludeRefusal(includer, refusal) : refusal;
                }

                foreach (PreviewLoadedFile file in probe.ShaderFiles)
                {
                    if (ShaderFileRefusal(file, next.Asked, walk) is { } why)
                    {
                        return why;
                    }
                }
            }

            return null;
        }

        // Why a shader file cannot be loaded by its own text; when that shows nothing, null, each path it includes that has
        // no answer yet then waiting its turn. A relative include starts from the folder of the file opened while the file's
        // own code is set, and from the folder of the path asked for when another shader includes it.
        private string? ShaderFileRefusal(PreviewLoadedFile file, string asker, Walk walk)
        {
            string named = Named(file, asker);
            XscnPreviewShaderFiles.Contents contents = shaderFiles.Read(file.Path, named);
            if (contents.Refusal is not null || contents.Length is not { } length)
            {
                return contents.Refusal;
            }

            HashSet<string> includes = new(StringComparer.Ordinal);
            string[] folders = [.. new[] { file.Path.GetBaseDir(), asker.GetBaseDir() }.Distinct(StringComparer.Ordinal)];
            foreach (Ask ask in contents.Includes.SelectMany(include => Asks(include, folders)))
            {
                if (AskRefusal(ask, named) is { } why)
                {
                    return why;
                }

                includes.Add(ask.Path);
                if (!IsKnownSafe(ask.Path) && walk.Files.TryAdd(ask.Path, []))
                {
                    walk.Waiting.Enqueue((ask.Path, named));
                }
            }

            walk.Files[asker].Add(new WalkedFile(named, length, includes));
            return null;
        }

        // A path refused before is walked again, for the reason of the file that includes it.
        private bool IsKnownSafe(string path) => known.TryGetValue(path, out Verdict verdict) && verdict.Refusal is null;

        // Why a shader file's include is refused before the disk is asked about it.
        private string? AskRefusal(Ask ask, string named) =>
            ask.Refusal is { } refusal ? IncludeRefusal(named, refusal)
            : !TryCount(ask.Path) ? XscnPreviewShaderFiles.TooLongRefusal(named)
            : null;

        private static string IncludeRefusal(string named, string why) => $"{named} has an #include that makes Godot load a file: {why}";

        // Gives the path, and every path its shader files include, its cost: the sum of its shader files', 0 with none. The
        // reason instead when one of them is past the limit or leads back to itself. It calls itself for each include, and
        // each call within another is for another shader file this walk read, so the files a preview may read bound the depth.
        private string? Costed(string path, Walk walk)
        {
            long total = 0;
            foreach (WalkedFile file in walk.Files[path])
            {
                walk.Open[path] = file.Named;
                if (IncludedCosted(file, walk, out long included) is { } refusal)
                {
                    return refusal;
                }

                // An include that fails loads what it includes twice.
                long cost = checked(file.Length + FileCost + (2 * included));
                if (cost > MaxCost)
                {
                    return XscnPreviewShaderFiles.TooLongRefusal(file.Named);
                }

                total = checked(total + cost);
            }

            walk.Open.Remove(path);
            walk.Costs[path] = total;
            return null;
        }

        // The sum of the costs of the paths a shader file includes, each known safe before this walk or judged by it.
        private string? IncludedCosted(WalkedFile file, Walk walk, out long included)
        {
            included = 0;
            foreach (string include in file.Includes)
            {
                if (walk.Open.TryGetValue(include, out string? open))
                {
                    return $"{open} is a shader file that includes itself, straight or through the files it includes; "
                        + XscnPreviewInstances.AllowScriptsHint;
                }

                if (!IsKnownSafe(include) && !walk.Costs.ContainsKey(include) && Costed(include, walk) is { } refusal)
                {
                    return refusal;
                }

                included = checked(included + (walk.Costs.TryGetValue(include, out long cost) ? cost : known[include].Cost));
            }

            return null;
        }

        private Probe Probed(string path)
        {
            if (!probes.TryGetValue(path, out Probe? probe))
            {
                string? refusal = FilesRefusal(path, out List<PreviewLoadedFile> files);
                probe = new Probe(refusal, [.. files.Where(file => XscnPreviewReferences.IsShaderFile(file.Path))]);
                probes.Add(path, probe);
            }

            return probe;
        }

        // The first reason among the files Godot may load for the path, a shader file's includes left out; with none, the
        // files, or no file when none of them is on disk. The files are walked one at a time, since the walk
        // probes the disk for the sidecar of the file it gave last: a network path among them ends it before that.
        private static string? FilesRefusal(string path, out List<PreviewLoadedFile> files)
        {
            files = [];
            foreach (PreviewLoadedFile file in XscnPreviewReferences.LoadedFiles(path))
            {
                if (RemoteRefusal(file.Path, Named(file, path)) is { } remote)
                {
                    return remote;
                }

                files.Add(file);
            }

            if (!files.Any(file => Exists(file.Path)))
            {
                files = [];
            }

            return files.Select(file => FileRefusal(file, path)).FirstOrDefault(why => why is not null);
        }

        private static bool Exists(string path) =>
            FileAccess.FileExists(path) || FileAccess.FileExists(path + ".import") || FileAccess.FileExists(path + ".remap");

        private static string Named(PreviewLoadedFile file, string asked) => file.Path == asked ? asked : $"{file.Path}, loaded in place of {asked}";

        // Why one file cannot be loaded as it is on disk, a shader file's includes left out; null when it holds nothing that
        // runs.
        private static string? FileRefusal(PreviewLoadedFile file, string asked)
        {
            if (file.UnsafeReason is { } reason)
            {
                return $"{reason}; {XscnPreviewInstances.AllowScriptsHint}";
            }

            PreviewClassification classification = XscnPreviewReferences.ClassificationInPlace(file.Path);
            return classification.Kind == PreviewReferenceKind.Kept ? null : KindRefusal(classification, Named(file, asked));
        }

        private static string KindRefusal(PreviewClassification classification, string named) =>
            classification.Kind switch
            {
                PreviewReferenceKind.Script => $"{named} is a script; {XscnPreviewInstances.AllowScriptsHint}",
                PreviewReferenceKind.TextScene => $"{named} is a scene the preview cannot strip in place; {XscnPreviewInstances.AllowScriptsHint}",
                PreviewReferenceKind.TextResource => $"{named} is a text resource, which may hold a script; {XscnPreviewInstances.AllowScriptsHint}",
                _ => XscnPreviewInstances.Refusal(classification, named)
                    ?? $"{named} cannot be shown to hold no script; {XscnPreviewInstances.AllowScriptsHint}",
            };
    }
}
