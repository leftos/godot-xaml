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
    // files and text resources it reaches.
    internal readonly record struct Verdict(string? Refusal, long Cost)
    {
        // The most text resources inside each other that loading it can lead through.
        internal int Nested { get; init; }
    }

    /// <summary>
    /// A preview's answers for the paths its documents name: each path judged by the files Godot may load for it and, where
    /// one is a shader file or a text resource, by everything it includes or names. It also holds what one preview may ask
    /// about and make Godot do, so one instance serves one preview. Main thread only: it calls Godot.
    /// </summary>
    internal sealed class Verdicts
    {
        // The most distinct paths the texts and shader files of a preview ask about: each one probes the disk.
        private const int MaxAsked = 65_536;

        // The most work one file, and all that a preview loads together, may give Godot, in bytes read, each file counted as
        // FileCost more. An include that fails to preprocess drops the files it included
        // (scene/resources/shader_include.cpp, ShaderInclude::set_code), so its includer loads them all again: each link of a
        // chain doubles the work of those after it, and a few small files could hold the editor for hours.
        internal const long MaxCost = 67_108_864;
        internal const long FileCost = 4096;

        private readonly Dictionary<string, Verdict> known = new(StringComparer.Ordinal);

        // The paths the texts and shader files asked about.
        private readonly HashSet<string> asked = new(StringComparer.Ordinal);

        // What each path's files are by themselves, so a walk that meets a path again does not probe the disk for it again.
        private readonly Dictionary<string, Probe> probes = new(StringComparer.Ordinal);

        private readonly XscnPreviewShaderFiles shaderFiles = new();

        private readonly NamedResources namedResources;

        /// <summary>The shader texts met so far. Their macros are judged once every document of the preview is.</summary>
        internal XscnPreviewMacros Macros { get; } = new();

        // The referenced files whose work is in the total.
        private readonly HashSet<string> kept = new(StringComparer.Ordinal);

        private long spent;

        /// <summary>Makes the answers of one preview, with nothing judged.</summary>
        internal Verdicts() => namedResources = new NamedResources(this, shaderFiles);

        /// <summary>Counts a path a text or a shader file asks about, before anything is asked about it.</summary>
        /// <param name="path">The resolved path.</param>
        /// <returns>False for a new path when the preview has asked about as many as it may.</returns>
        internal bool TryCount(string path) => asked.Contains(path) || (asked.Count < MaxAsked && asked.Add(path));

        /// <summary>
        /// Adds the work of one load to the preview's total, or, while a text resource is judged, to that resource's: only the
        /// document that names it spends that.
        /// </summary>
        /// <param name="cost">The work.</param>
        /// <returns>False, with nothing added, when the preview's total would pass its limit.</returns>
        internal bool TrySpend(long cost)
        {
            if (namedResources.TryCharge(cost))
            {
                return true;
            }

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
            Verdict verdict = Judged(path);
            namedResources.Met(verdict);
            return verdict;
        }

        private Verdict Judged(string path)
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
                known[safe] = new Verdict(Refusal: null, cost) { Nested = walk.Nested };
                ReportSafe(safe);
            }

            return known[path];
        }

        // Tells the checks of a path that may load, and of every file that may load in its place.
        private void ReportSafe(string path)
        {
            if (XscnPreviewReferences.JudgedProbe is { } report)
            {
                report(path);
                foreach (string file in Probed(path).Files)
                {
                    report(file);
                }
            }
        }

        // What a path's files are by themselves: the first reason among them, or those that are shader files, with the work and
        // the nesting of the text resource among them.
        private sealed record Probe(string? Refusal, ImmutableArray<PreviewLoadedFile> ShaderFiles, long Cost, int Nested)
        {
            // Every file Godot may load for the path, none when none of them is on disk.
            internal ImmutableArray<string> Files { get; init; } = [];
        }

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

            // The most text resources inside each other that anything met leads through, which every path of the walk is given:
            // it can be more than a path's own, never less.
            internal int Nested { get; set; }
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

                walk.Nested = Math.Max(walk.Nested, probe.Nested);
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
                Macros.AddInclude(asker, ask.Path);
                if (IsKnownSafe(ask.Path))
                {
                    walk.Nested = Math.Max(walk.Nested, known[ask.Path].Nested);
                }
                else if (walk.Files.TryAdd(ask.Path, []))
                {
                    walk.Waiting.Enqueue((ask.Path, named));
                }
            }

            Macros.Add(asker, named, contents.Text);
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

        // Gives the path, and every path its shader files include, its cost: the sum of its files', 0 with none that costs. The
        // reason instead when one of them is past the limit or leads back to itself. It calls itself for each include, and
        // each call within another is for another shader file this walk read, so the files a preview may read bound the depth.
        private string? Costed(string path, Walk walk)
        {
            long total = Probed(path).Cost;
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

        // A path that leads back to itself is asked about again while it is judged, so an answer can be there already: it is a
        // refusal, as this one then is.
        private Probe Probed(string path)
        {
            if (!probes.TryGetValue(path, out Probe? probe))
            {
                Verdict verdict = FilesVerdict(path, out List<PreviewLoadedFile> files);
                ImmutableArray<PreviewLoadedFile> shaders = [.. files.Where(file => XscnPreviewReferences.IsShaderFile(file.Path))];
                probe = new Probe(verdict.Refusal, shaders, verdict.Cost, verdict.Nested) { Files = [.. files.Select(file => file.Path)] };
                probes[path] = probe;
            }

            return probe;
        }

        // The first reason among the files Godot may load for the path, a shader file's includes left out; with none, the
        // files and the work of the text resource among them, or no file when none of them is on disk.
        private Verdict FilesVerdict(string path, out List<PreviewLoadedFile> files)
        {
            if (RemoteFileRefusal(path, out files) is { } remote)
            {
                return new Verdict(remote, Cost: 0);
            }

            long cost = 0;
            int nested = 0;
            foreach (PreviewLoadedFile file in files)
            {
                Verdict verdict = FileVerdict(file, path);
                if (verdict.Refusal is not null)
                {
                    return verdict;
                }

                cost = checked(cost + verdict.Cost);
                nested = Math.Max(nested, verdict.Nested);
            }

            return new Verdict(Refusal: null, cost) { Nested = nested };
        }

        // Why a file Godot may load for the path is a network path; null with none, the files then given, or no file when none
        // of them is on disk. The files are walked one at a time, since the walk probes the disk for the sidecar of the file it
        // gave last: a network path among them ends it before that.
        private static string? RemoteFileRefusal(string path, out List<PreviewLoadedFile> files)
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

            return null;
        }

        private static bool Exists(string path) =>
            FileAccess.FileExists(path) || FileAccess.FileExists(path + ".import") || FileAccess.FileExists(path + ".remap");

        private static string Named(PreviewLoadedFile file, string asked) => file.Path == asked ? asked : $"{file.Path}, loaded in place of {asked}";

        // Why one file cannot be loaded as it is on disk, a shader file's includes left out; no reason when it holds nothing
        // that runs.
        private Verdict FileVerdict(PreviewLoadedFile file, string asked)
        {
            if (file.UnsafeReason is { } reason)
            {
                return new Verdict($"{reason}; {XscnPreviewInstances.AllowScriptsHint}", Cost: 0);
            }

            string named = Named(file, asked);
            PreviewClassification classification = XscnPreviewReferences.ClassificationInPlace(file.Path);
            return classification.Kind switch
            {
                PreviewReferenceKind.Kept => default,
                PreviewReferenceKind.TextResource when file.Path == asked => namedResources.Of(asked),
                _ => new Verdict(KindRefusal(classification, named), Cost: 0),
            };
        }

        private static string KindRefusal(PreviewClassification classification, string named) =>
            classification.Kind switch
            {
                PreviewReferenceKind.Script => ScriptRefusal(named),
                PreviewReferenceKind.TextScene => $"{named} is a scene the preview cannot strip in place; {XscnPreviewInstances.AllowScriptsHint}",
                PreviewReferenceKind.TextResource => UnjudgedRefusal(named),
                _ => XscnPreviewInstances.Refusal(classification, named)
                    ?? $"{named} cannot be shown to hold no script; {XscnPreviewInstances.AllowScriptsHint}",
            };

        /// <summary>The refusal of a file that is a script.</summary>
        /// <param name="named">How the message names the file.</param>
        /// <returns>The message.</returns>
        internal static string ScriptRefusal(string named) => $"{named} is a script; {XscnPreviewInstances.AllowScriptsHint}";

        /// <summary>The refusal of a text resource whose text is not judged.</summary>
        /// <param name="named">How the message names the file.</param>
        /// <returns>The message.</returns>
        internal static string UnjudgedRefusal(string named) =>
            $"{named} is a text resource, which may hold a script; {XscnPreviewInstances.AllowScriptsHint}";
    }
}
