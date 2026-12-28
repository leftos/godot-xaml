using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Conversion;

namespace GodotXaml.AddonChecks;

// The checks of the guard behind the judge (XscnPreviewGuard), in scopes of their own and around a preview's build: what a build
// loads is the real file only when it is known to be safe, and anything else runs no script and refuses the build.
public partial class Checks
{
    private const string GrdFolder = OutFolder + "grd/";

    // A front loader that answers every .tres itself, as another plugin's could.
    private sealed partial class GrdFrontLoader : ResourceFormatLoader
    {
        public override bool _RecognizePath(string path, StringName type) => path.EndsWith(".tres", StringComparison.Ordinal);

        public override Variant _Load(string path, string originalPath, bool useSubThreads, int cacheMode) => new Resource();

        public override long _GetResourceUid(string path) => ResourceUid.InvalidId;
    }

    // A loader of a check's own that, the first time Godot asks it about one path, loads another: the engine asking for
    // something the judge did not foresee. It also notes whether a scope was open then.
    private sealed partial class GrdAskingLoader : ResourceFormatLoader
    {
        internal string Trigger { get; init; } = "";

        internal string Asks { get; init; } = "";

        internal bool Asked { get; private set; }

        internal bool OpenWhenAsked { get; private set; }

        public override bool _RecognizePath(string path, StringName type)
        {
            if (!Asked && path == Trigger)
            {
                Asked = true;
                OpenWhenAsked = XscnPreviewGuard.IsOpen;
                using Resource? loaded = ResourceLoader.Load(Asks);
            }

            return false;
        }

        public override long _GetResourceUid(string path) => ResourceUid.InvalidId;
    }

    // The stand-ins a check keeps past the end of a scope, freed when the check is over. Each is held as a Variant, a reference of
    // the check's own: the scope shares a resource's one C# wrapper and disposes it.
    private sealed class GrdHeld : IDisposable
    {
        private readonly List<Variant> standIns = [];

        public void Keep(Resource standIn) => standIns.Add(standIn);

        // The first stand-in kept, which the caller disposes, or null when none was.
        public Resource? First() => standIns.Count > 0 ? standIns[0].As<Resource>() : null;

        public void Dispose() => standIns.ForEach(standIn => standIn.Dispose());
    }

    // C380: a script, a resource with a script and one with a built-in script give stand-ins that Godot never caches, run
    // nothing, and load as they are once the scope is closed.
    private static string TheGuardAnswersForWhatCouldRunCode()
    {
        const string script = GrdFolder + "a.gd";
        const string scripted = GrdFolder + "a.tres";
        const string builtIn = GrdFolder + "a_built_in.tres";
        string[] paths = [script, scripted, builtIn];
        return ShaWithFiles(
            [(script, GrdHostile()), (scripted, GrdScripted(script)), (builtIn, GrdBuiltIn())],
            () =>
            {
                using var held = new GrdHeld();
                string guarded = StrWithoutMarker(() =>
                {
                    GuardedBuild<string> built = XscnPreviewGuard.Run(
                        GrdNone,
                        () => Failures([.. paths.Select(path => GrdHeldStandInFailure(path, held))])
                    );
                    bool counted = built.Refusal?.Contains('2') == true;
                    return Failures(
                        GrdNotCached(paths),
                        GrdRefusedFailure(built, script),
                        counted ? "" : $"the refusal does not count the two others: {built.Refusal}"
                    );
                });
                try
                {
                    return Failures(guarded, GrdScriptFailure(script), GrdScriptedFailure(scripted), GrdScriptedFailure(builtIn));
                }
                finally
                {
                    Engine.Singleton.RemoveMeta(StrMarker);
                }
            }
        );
    }

    // C381: an accepted file, one the addon says it wrote, the load route's own text, an imported file kept in place and a path
    // that names nothing get Godot's own answer.
    private static string TheGuardLetsSafePathsLoad()
    {
        const string accepted = GrdFolder + "b_accepted.tres";
        const string written = GrdFolder + "b_written.tres";
        const string route = GrdFolder + "b_route.xres";
        const string missing = GrdFolder + "b_missing.tres";
        const string image = "user://preview_grd_held.png";
        const string imported = "res://.godot/imported/preview_grd_held.res";
        string[] files = [accepted, written, missing, image, imported];
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        using var box = new StyleBoxFlat();
        Error saved = ResourceSaver.Save(box, imported);
        try
        {
            return ShaWithFiles(
                [(accepted, NamedClean), (written, NamedClean)],
                () =>
                    ShaWithImport(
                        image,
                        imported,
                        () =>
                        {
                            string before = GrdNotCached(files);
                            GuardedBuild<string> built = XscnPreviewGuard.Run(
                                path => path is accepted or imported,
                                () =>
                                {
                                    XscnPreviewGuard.Allow(written);
                                    using Variant routed = XscnLoadRoute.Load(
                                        route,
                                        NamedClean,
                                        isScene: false,
                                        "",
                                        ResourceFormatLoader.CacheMode.Ignore
                                    );
                                    using var gradient = routed.AsGodotObject() as Gradient;
                                    return Failures(
                                        GrdLoadedFailure(accepted, "Gradient"),
                                        GrdLoadedFailure(written, "Gradient"),
                                        gradient is null ? "the load route's text gave no Gradient" : "",
                                        GrdLoadedFailure(image, "StyleBoxFlat"),
                                        GrdLoadedFailure(missing, "nothing")
                                    );
                                }
                            );
                            return Failures(saved == Error.Ok ? "" : $"setup: saving {imported} gave {saved}", before, GrdAcceptedFailure(built));
                        }
                    )
            );
        }
        finally
        {
            DeleteFiles(imported);
        }
    }

    // C382: a C# script loads as it is, by a load and by the first new of its type, since a stand-in would end the process, and
    // refuses the build; so does a generic type, whose script has no file.
    private static string TheGuardLetsCSharpScriptsLoadAndRefuses()
    {
        const string loaded = "res://checks/Survives.cs";
        const string made = CasesPath + "DerivedCheckedResource.cs";
        string before = GrdNotCached(loaded, made);
        GuardedBuild<string> byLoad = XscnPreviewGuard.Run(GrdNone, () => GrdLoadedFailure(loaded, "CSharpScript"));
        GuardedBuild<string> byNew = XscnPreviewGuard.Run(
            GrdNone,
            () =>
            {
                using var resource = new DerivedCheckedResource { Count = 5 };
                using Variant script = resource.GetScript();
                using Variant count = resource.Get("Count");
                return Failures(
                    script.VariantType == Variant.Type.Object ? "" : "the new resource has no script",
                    count.AsInt32() == 5 ? "" : $"the new resource's Count is {count}, not 5"
                );
            }
        );
        GuardedBuild<string> byGeneric = XscnPreviewGuard.Run(
            GrdNone,
            () =>
            {
                using var resource = new GrdGeneric<int>();
                using Variant script = resource.GetScript();
                return script.VariantType == Variant.Type.Object ? "" : "the new generic resource has no script";
            }
        );
        return Failures(
            before,
            GrdRefusedFailure(byLoad, loaded),
            GrdRefusedFailure(byNew, made),
            Labeled("a generic type", GrdRefusedFailure(byGeneric, "csharp://"))
        );
    }

    // C383: a guard that is out of the way when the build ends refuses it, though it recorded nothing, and the next scope is
    // answered again.
    private static string TheGuardRefusesABuildItLostSightOf()
    {
        GuardedBuild<string> removed = XscnPreviewGuard.Run(
            GrdNone,
            () =>
            {
                ResourceLoader.RemoveResourceFormatLoader(XscnPreviewGuard.Loader);
                return "";
            }
        );
        string afterRemoved = GrdAnsweredFailure();
        using var front = new GrdFrontLoader();
        GuardedBuild<string> covered;
        try
        {
            covered = XscnPreviewGuard.Run(
                GrdNone,
                () =>
                {
                    ResourceLoader.AddResourceFormatLoader(front, atFront: true);
                    return "";
                }
            );
        }
        finally
        {
            ResourceLoader.RemoveResourceFormatLoader(front);
        }

        return Failures(
            Labeled("the loader removed", GrdRefusedFailure(removed)),
            Labeled("after it", afterRemoved),
            Labeled("another loader in front", GrdRefusedFailure(covered)),
            Labeled("after it", GrdAnsweredFailure())
        );
    }

    // C384: a path the guard fails to judge gives a stand-in and refuses the build.
    private static string TheGuardRefusesWhatItCannotJudge()
    {
        const string script = GrdFolder + "c.gd";
        const string scripted = GrdFolder + "c.tres";
        return ShaWithFiles(
            [(script, GrdHostile()), (scripted, GrdScripted(script))],
            () =>
                StrWithoutMarker(() =>
                {
                    string before = GrdNotCached(script, scripted);
                    GuardedBuild<string> built = XscnPreviewGuard.Run(
                        path => throw new FormatException($"no answer for {path}"),
                        () => GrdStandInFailure(scripted)
                    );
                    return Failures(before, GrdRefusedFailure(built, scripted), GrdNotCached(scripted));
                })
        );
    }

    // C385: the guard answers nothing with no scope open, and nothing another thread loads while one is.
    private static string TheGuardLeavesOtherLoadsAlone()
    {
        const string script = GrdFolder + "d.gd";
        const string unarmed = GrdFolder + "d_unarmed.tres";
        const string worker = GrdFolder + "d_worker.tres";
        return ShaWithFiles(
            [(script, GrdHostile()), (unarmed, GrdScripted(script)), (worker, GrdScripted(script))],
            () =>
            {
                try
                {
                    string before = GrdNotCached(script, unarmed, worker);
                    string registered = GrdAnsweredFailure();
                    string outside = GrdScriptedFailure(unarmed);
                    GuardedBuild<string> built = XscnPreviewGuard.Run(
                        GrdNone,
                        () =>
                        {
                            Task<string> load = Task.Run(() => GrdScriptedFailure(worker));
                            return load.Wait(TimeSpan.FromMilliseconds(PreviewHangGuardMs)) ? load.Result : "the worker's load hung";
                        }
                    );
                    return Failures(before, registered, outside, GrdAcceptedFailure(built));
                }
                finally
                {
                    Engine.Singleton.RemoveMeta(StrMarker);
                }
            }
        );
    }

    // C386: a scripted resource the project holds keeps its values and its script when the build loads its file over it.
    private static string TheGuardLeavesAHeldResourceAsItIs()
    {
        const string script = GrdFolder + "e.gd";
        const string scripted = GrdFolder + "e.tres";
        return ShaWithFiles(
            [(script, "extends Resource\n\n@export var count := 1\n"), (scripted, GrdScripted(script) + "count = 7\n")],
            () =>
            {
                string before = GrdNotCached(script, scripted);
                using Resource held = ResourceLoader.Load(scripted);
                held.Set("count", 42);
                GuardedBuild<string> built = XscnPreviewGuard.Run(
                    GrdNone,
                    () =>
                    {
                        // The answer is the held resource, whose one wrapper is not to be disposed here.
                        Resource? loaded = ResourceLoader.Load(scripted, "", ResourceLoader.CacheMode.Replace);
                        return ReferenceEquals(loaded, held) ? "" : $"the load gave {loaded?.GetClass() ?? "nothing"}, not the held resource";
                    }
                );
                using Variant count = held.Get("count");
                using Variant kept = held.GetScript();
                return Failures(
                    before,
                    GrdRefusedFailure(built, scripted),
                    count.AsInt32() == 42 ? "" : $"the held resource's count is {count}, not 42",
                    kept.VariantType == Variant.Type.Object ? "" : "the held resource lost its script",
                    ResourceLoader.HasCached(scripted) ? "" : "the held resource left the cache"
                );
            }
        );
    }

    // C387: a build that throws throws out of the scope and closes it, and a build cannot open a second scope.
    private static string TheGuardClosesWithABuildThatThrows()
    {
        string thrown = "the build's exception did not come out";
        try
        {
            XscnPreviewGuard.Run<string>(GrdNone, () => throw new FormatException("from the build"));
        }
        catch (FormatException)
        {
            thrown = "";
        }

        string open = XscnPreviewGuard.IsOpen ? "the scope is still open after the build threw" : "";
        string next = GrdAnsweredFailure();
        GuardedBuild<string> outer = XscnPreviewGuard.Run(
            GrdNone,
            () =>
            {
                try
                {
                    XscnPreviewGuard.Run(GrdNone, () => "");
                    return "a second scope opened inside the first";
                }
                catch (InvalidOperationException)
                {
                    return XscnPreviewGuard.IsOpen ? "" : "the refused second scope closed the first";
                }
            }
        );
        return Failures(thrown, open, next, GrdAcceptedFailure(outer));
    }

    // C388: a path Godot loads another file in place of is judged by that file, and neither is left in the cache. Godot reads
    // the project's translation remaps only as it starts, so the remap here is a .remap sidecar, which the same function
    // follows (ResourceLoader::_path_remap) and hands the loaders in the same form.
    private static string TheGuardJudgesTheFileLoadedInAPathsPlace() =>
        Failures(
            GrdRemappedFailure(),
            Labeled("a remap to a path not in Godot's form", GrdDotDottedFailure()),
            Labeled("a remap to a network path", GrdNetworkRemapFailure()),
            Labeled("a held resource under an import source", GrdHeldSourceFailure()),
            Labeled("a recorded uid of a cached stand-in's file", GrdUidOfCachedFailure())
        );

    private static string GrdRemappedFailure()
    {
        const string script = GrdFolder + "f.gd";
        const string scripted = GrdFolder + "f.tres";
        const string asked = GrdFolder + "f.json";
        return ShaWithFiles(
            [(script, GrdHostile()), (scripted, GrdScripted(script)), (asked, "{}")],
            () =>
                StrWithoutMarker(() =>
                {
                    WriteRemap(asked, scripted);
                    string before = GrdNotCached(script, scripted, asked);
                    using var held = new GrdHeld();
                    GuardedBuild<string> built = XscnPreviewGuard.Run(GrdNone, () => GrdHeldStandInFailure(asked, held));
                    return Failures(before, GrdRefusedFailure(built, scripted), GrdNotCached(script, scripted, asked));
                })
        );
    }

    // The localized form of the remap's target is accepted and names no file that is there as written.
    private static string GrdDotDottedFailure()
    {
        const string script = GrdFolder + "g.gd";
        const string evil = GrdFolder + "evil.tres";
        const string asked = GrdFolder + "g.json";
        return ShaWithFiles(
            [(script, GrdHostile()), (evil, GrdScripted(script)), (asked, "{}")],
            () =>
                StrWithoutMarker(() =>
                {
                    WriteRemap(asked, GrdFolder + "none/../evil.tres");
                    string before = GrdNotCached(script, evil, asked);
                    using var held = new GrdHeld();
                    GuardedBuild<string> built = XscnPreviewGuard.Run(path => path == evil, () => GrdHeldStandInFailure(asked, held));
                    return Failures(before, GrdRefusedFailure(built, evil), GrdNotCached(script, evil, asked));
                })
        );
    }

    // The remap's target opens a share on Windows though its localized form names nothing.
    private static string GrdNetworkRemapFailure()
    {
        const string asked = GrdFolder + "h.json";
        return ShaWithFiles(
            [(asked, "{}")],
            () =>
            {
                WriteRemap(asked, "!/a:/../../UNC/127.0.0.1/none/x.tres");
                using var held = new GrdHeld();
                GuardedBuild<string> built = XscnPreviewGuard.Run(GrdNone, () => GrdHeldStandInFailure(asked, held));
                return Failures(GrdRefusedFailure(built), GrdNotCached(asked));
            }
        );
    }

    // A resource the project holds under an import source's path stays cached when the source's import target is answered.
    private static string GrdHeldSourceFailure()
    {
        const string asked = GrdFolder + "i.json";
        const string source = "user://preview_grd_source.png";
        const string target = "res://.godot/imported/preview_grd_source.res";
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        using var box = new StyleBoxFlat();
        Error saved = ResourceSaver.Save(box, target);
        try
        {
            return ShaWithFiles(
                [(asked, "{}")],
                () =>
                    ShaWithImport(
                        source,
                        target,
                        () =>
                        {
                            WriteRemap(asked, source);
                            using var held = new Resource();
                            held.TakeOverPath(source);
                            using var standIns = new GrdHeld();
                            GuardedBuild<string> built = XscnPreviewGuard.Run(
                                path => path == source,
                                () =>
                                {
                                    using Resource? loaded = ResourceLoader.Load(asked);
                                    if (loaded is not null)
                                    {
                                        standIns.Keep(loaded);
                                    }

                                    return "";
                                }
                            );
                            return Failures(
                                saved == Error.Ok ? "" : $"setup: saving {target} gave {saved}",
                                GrdRefusedFailure(built, target),
                                GrdNotCached(asked, target),
                                ResourceLoader.HasCached(source) ? "" : "the held resource left the cache"
                            );
                        }
                    )
            );
        }
        finally
        {
            DeleteFiles(target);
        }
    }

    // The stand-in of an import target is cached under the path of a file that has a uid, and another import's target is that
    // file's uid:// text, so the scope records a path that names the cached stand-in's key and is not it.
    private static string GrdUidOfCachedFailure()
    {
        const string asked = GrdFolder + "j.json";
        const string other = "user://preview_grd_uid_other.png";
        const string source = "user://preview_grd_uid_source.png";
        const string target = "res://.godot/imported/preview_grd_uid_source.res";
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        using var box = new StyleBoxFlat();
        Error saved = ResourceSaver.Save(box, target);
        long id = ResourceUid.CreateId();
        ResourceUid.AddId(id, asked);
        try
        {
            string uid = ResourceUid.IdToText(id);
            return ShaWithFiles(
                [(asked, "{}")],
                () =>
                    ShaWithImport(
                        source,
                        target,
                        () => ShaWithImport(other, uid, () => Failures(GrdSaved(saved, target), GrdUidScopeFailure(asked, source, other, uid)))
                    )
            );
        }
        finally
        {
            ResourceUid.RemoveId(id);
            DeleteFiles(target);
        }
    }

    private static string GrdUidScopeFailure(string asked, string source, string other, string uid)
    {
        WriteRemap(asked, source);
        using var held = new GrdHeld();
        GuardedBuild<string> built = XscnPreviewGuard.Run(path => path == source || path == other, () => GrdAskTwice(asked, other, held));
        string refused = GrdRefusedFailure(built, uid);
        bool stuck = GrdUncachedStuck(asked, held);
        using Resource? loaded = ResourceLoader.Load(asked);
        return Failures(
            refused,
            stuck ? $"{asked} is cached after the scope" : "",
            loaded?.GetClass() == "StyleBoxFlat" ? "" : $"{asked} gave {loaded?.GetClass() ?? "nothing"}, not the real resource"
        );
    }

    // Loads the file imported to the uid of a path, then that path, whose stand-in gets cached.
    private static string GrdAskTwice(string asked, string other, GrdHeld held)
    {
        using Resource? second = ResourceLoader.Load(other);
        using Resource? standIn = ResourceLoader.Load(asked);
        if (standIn is not null)
        {
            held.Keep(standIn);
        }

        return ResourceLoader.HasCached(asked) ? "" : "setup: the stand-in is not cached";
    }

    // Whether the stand-in is still cached, taking it out if so: left in the cache, it would dangle there once freed.
    private static bool GrdUncachedStuck(string asked, GrdHeld held)
    {
        bool stuck = ResourceLoader.HasCached(asked);
        using Resource? standIn = stuck ? held.First() : null;
        if (standIn is not null)
        {
            standIn.SetPathCache(asked);
            standIn.ResourcePath = "";
        }

        return stuck;
    }

    // C389: a loader taken out between two scopes is put back by the second, and Remove prints no error, whether the loader is
    // there or not; behind another front loader, Remove takes out every registration of it.
    private static string TheGuardIsAddedAgainAndRemovedCleanly()
    {
        var log = new WarningLog();
        OS.AddLogger(log);
        string first;
        string second;
        string removed;
        string behind;
        string twice;
        try
        {
            XscnPreviewGuard.Remove();
            XscnPreviewGuard.Remove();
            first = GrdAnsweredFailure();
            ResourceLoader.RemoveResourceFormatLoader(XscnPreviewGuard.Loader);
            XscnPreviewGuard.Remove();
            second = GrdAnsweredFailure();
            XscnPreviewGuard.Remove();
            removed = XscnPreviewGuard.Loader is null ? "" : "the loader is still known after Remove";
            XscnPreviewGuard.Remove();
            behind = GrdRemovedBehindFrontFailure(twice: false);
            twice = GrdRemovedBehindFrontFailure(twice: true);
        }
        finally
        {
            OS.RemoveLogger(log);
        }

        return Failures(
            Labeled("the first scope", first),
            Labeled("the scope after the loader was taken out", second),
            removed,
            Labeled("behind another front loader", behind),
            Labeled("registered twice", twice),
            log.Entries.Count == 0 ? "" : $"Godot logged {LogText(log.Entries)}"
        );
    }

    // Another loader that answers .tres stands before the guard while it is removed; twice, a scope opened behind it has added
    // the guard a second time. The loader's native object lives for as long as Godot holds a registration of it.
    private static string GrdRemovedBehindFrontFailure(bool twice)
    {
        XscnPreviewGuard.Remove();
        string registered = GrdAnsweredFailure();
        string again = "";
        ulong loader;
        using var front = new GrdFrontLoader();
        ResourceLoader.AddResourceFormatLoader(front, atFront: true);
        try
        {
            if (twice)
            {
                again = GrdAnsweredFailure();
            }

            loader = XscnPreviewGuard.Loader!.GetInstanceId();
            XscnPreviewGuard.Remove();
        }
        finally
        {
            ResourceLoader.RemoveResourceFormatLoader(front);
        }

        return Failures(
            registered,
            again,
            GodotObject.IsInstanceIdValid(loader) ? "Godot still holds the guard's loader" : "",
            XscnPreviewGuard.Loader is null ? "" : "the loader is still known after Remove"
        );
    }

    // C395: a preview with scripts off whose build asks for a path the judge did not see is refused, the path named and no
    // script run; the same document previews once nothing asks for it, and a preview with scripts allowed is not guarded.
    private static string APreviewsBuildIsGuarded()
    {
        const string script = GrdFolder + "k.gd";
        const string scripted = GrdFolder + "k.tres";
        const string clean = GrdFolder + "k_clean.tres";
        const string texture =
            "[gd_resource type=\"GradientTexture2D\" format=3]\n\n[sub_resource type=\"Gradient\" id=\"Gradient_a\"]\n\n"
            + "[resource]\ngradient = SubResource(\"Gradient_a\")\n";
        string document = StrLabelPreview($"[img]{clean}[/img]");
        return ShaWithFiles(
            [(script, GrdHostile()), (scripted, GrdScripted(script)), (clean, texture)],
            () =>
                Failures(
                    Labeled("scripts off, another path asked for", StrWithoutMarker(() => GrdRefusedPreviewFailure(document, clean, scripted))),
                    Labeled("the same document after it", StrWithoutMarker(() => GrdCleanPreviewFailure(document))),
                    Labeled("scripts allowed", GrdAllowedPreviewFailure(document, clean, scripted))
                )
        );
    }

    private static string GrdRefusedPreviewFailure(string document, string trigger, string asks)
    {
        using var loader = new GrdAskingLoader { Trigger = trigger, Asks = asks };
        PreviewScene preview = GrdPreviewThrough(loader, document, scripts: false);
        bool root = preview.Root is not null;
        preview.Free();
        bool refused =
            preview.Issues is [{ Code: ConversionCodes.InstanceNotStripped, Severity: ConversionSeverity.Error } issue]
            && issue.Location == PreviewPath
            && issue.Message.Contains(asks, StringComparison.Ordinal);
        return Failures(
            loader.Asked ? "" : $"the build did not ask for {trigger}",
            root ? "the preview gave a root" : "",
            preview.ScriptsRan ? "ScriptsRan is true" : "",
            refused ? "" : $"not the one {ConversionCodes.InstanceNotStripped} error naming {asks}: [{PreviewProblems(preview)}]",
            GrdNotCached(asks)
        );
    }

    private static string GrdCleanPreviewFailure(string document)
    {
        PreviewScene preview = XscnPreviewScene.Instantiate(document, PreviewPath, scriptsRequested: false);
        bool root = preview.Root is not null;
        preview.Free();
        return Failures(root ? "" : "the preview has no root", preview.Issues.IsEmpty ? "" : PreviewProblems(preview));
    }

    private static string GrdAllowedPreviewFailure(string document, string trigger, string asks)
    {
        using var setting = new PreviewSettingScope();
        ProjectSettings.SetSetting(PreviewScriptsSetting, true);
        using var loader = new GrdAskingLoader { Trigger = trigger, Asks = asks };
        try
        {
            PreviewScene preview = GrdPreviewThrough(loader, document, scripts: true);
            bool root = preview.Root is not null;
            preview.Free();
            return Failures(
                loader.Asked ? "" : $"the build did not ask for {trigger}",
                loader.OpenWhenAsked ? "a guard scope was open" : "",
                root ? "" : $"the preview has no root: {PreviewProblems(preview)}"
            );
        }
        finally
        {
            Engine.Singleton.RemoveMeta(StrMarker);
        }
    }

    // The preview of the document, with the loader in front of every other while it is built.
    private static PreviewScene GrdPreviewThrough(GrdAskingLoader loader, string document, bool scripts)
    {
        ResourceLoader.AddResourceFormatLoader(loader, atFront: true);
        try
        {
            return XscnPreviewScene.Instantiate(document, PreviewPath, scripts);
        }
        finally
        {
            ResourceLoader.RemoveResourceFormatLoader(loader);
        }
    }

    // C391: a path is noted for the preview made last of those alive, and each preview answers for its own alone.
    private static string APathIsNotedForTheInnermostPreview()
    {
        const string before = GrdFolder + "l_before.tres";
        const string during = GrdFolder + "l_during.tres";
        const string after = GrdFolder + "l_after.tres";
        using var outer = new XscnPreviewInstances();
        XscnPreviewInstances.NoteAccepted(before);
        using var inner = new XscnPreviewInstances();
        XscnPreviewInstances.NoteAccepted(during);
        string both = GrdAcceptsFailure("the outer while the inner lives", outer, [before], [during, after]);
        inner.Dispose();
        XscnPreviewInstances.NoteAccepted(after);
        return Failures(
            both,
            GrdAcceptsFailure("the inner", inner, [during], [before, after]),
            GrdAcceptsFailure("the outer", outer, [before, after], [during])
        );
    }

    private static string GrdAcceptsFailure(string what, XscnPreviewInstances instances, string[] own, string[] others) =>
        Failures([
            .. own.Select(path => instances.Accepts(path) ? "" : $"{what} does not accept {path}"),
            .. others.Select(path => instances.Accepts(path) ? $"{what} accepts {path}" : ""),
        ]);

    // C394: a preview server pumped inside an open scope starts and answers nothing, and renders once the scope is closed.
    private Task<string> APreviewServerWaitsWhileAScopeIsOpen()
    {
        const int guardedFrames = 20;
        string project = Globalized("res://");
        return WithPreviewServer(
            async (server, driver) =>
            {
                await driver.PauseAsync().ConfigureAwait(false);
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                driver.Guarded = true;
                await client.SendAsync(PreviewSceneRenderJson(1)).ConfigureAwait(false);
                await client.SendAsync(PreviewBarePingJson(2)).ConfigureAwait(false);
                Dictionary<string, JsonElement> replies = await client.ReceiveThroughAsync([2]).ConfigureAwait(false);
                driver.Paused = false;
                for (int frame = 0; frame < guardedFrames; frame++)
                {
                    await driver.NextFrameAsync().ConfigureAwait(false);
                }

                await client.SendAsync(PreviewBarePingJson(3)).ConfigureAwait(false);
                await client.ReceiveThroughAsync([3], replies).ConfigureAwait(false);
                bool answered = PreviewReply(replies, 1) is not null;
                driver.Guarded = false;
                if (!answered)
                {
                    await client.ReceiveThroughAsync([1], replies).ConfigureAwait(false);
                }

                return Failures(
                    driver.StartedWhileGuarded ? "a render started inside the scope" : "",
                    answered ? "a render was answered inside the scope" : "",
                    PreviewLoadedFailure(replies, 1, "the render after the scope")
                );
            }
        );
    }

    private static bool GrdNone(string path) => false;

    // The text of a script that sets the marker once Godot loads it.
    private static string GrdHostile() => File.ReadAllText(Globalized(StrScript));

    private static string GrdScripted(string script) =>
        $"[gd_resource type=\"Resource\" format=3]\n\n[ext_resource type=\"Script\" path=\"{script}\" id=\"1_s\"]\n\n"
        + "[resource]\nscript = ExtResource(\"1_s\")\n";

    private static string GrdBuiltIn() =>
        $"[gd_resource type=\"Resource\" format=3]\n\n[sub_resource type=\"GDScript\" id=\"GDScript_g\"]\n{StrLine("script/source", GrdHostile())}\n"
        + "[resource]\nscript = SubResource(\"GDScript_g\")\n";

    private static string GrdNotCached(params string[] paths) =>
        Failures([.. paths.Select(path => ResourceLoader.HasCached(path) ? $"{path} is cached" : "")]);

    private static string GrdLoadedFailure(string path, string expected)
    {
        using Resource? loaded = ResourceLoader.Load(path);
        string given = loaded?.GetClass() ?? "nothing";
        return given == expected ? "" : $"{path} gave {given}, not {expected}";
    }

    private static string GrdSaved(Error saved, string target) => saved == Error.Ok ? "" : $"setup: saving {target} gave {saved}";

    private static string GrdStandInFailure(string path)
    {
        using var held = new GrdHeld();
        return GrdHeldStandInFailure(path, held);
    }

    // Loading the path gives a stand-in, which the caller holds and which is not cached even while it is held.
    private static string GrdHeldStandInFailure(string path, GrdHeld held)
    {
        using Resource? loaded = ResourceLoader.Load(path);
        if (loaded is not null)
        {
            held.Keep(loaded);
        }

        return Failures(
            loaded?.GetClass() == "PackedDataContainer" ? "" : $"{path} gave {loaded?.GetClass() ?? "nothing"}, not a stand-in",
            Labeled("while the stand-in is held", GrdNotCached(path))
        );
    }

    private static string GrdScriptFailure(string path) => GrdLoadedFailure(path, "GDScript");

    // Loading the path gives the real resource, with its script.
    private static string GrdScriptedFailure(string path)
    {
        using Resource? loaded = ResourceLoader.Load(path);
        if (loaded is null)
        {
            return $"{path} gave nothing";
        }

        using Variant script = loaded.GetScript();
        return loaded.GetClass() == "Resource" && script.VariantType == Variant.Type.Object
            ? ""
            : $"{path} gave a {loaded.GetClass()} with the script {script}";
    }

    // The build ran, found nothing wrong, and was refused with a message that holds each path.
    private static string GrdRefusedFailure(GuardedBuild<string> built, params string[] paths) =>
        Failures([
            built.Value ?? "the build did not run",
            built.Refusal is null ? "the build was not refused" : "",
            .. paths.Select(path =>
                built.Refusal?.Contains(path, StringComparison.Ordinal) != false ? "" : $"the refusal does not name {path}: {built.Refusal}"
            ),
        ]);

    private static string GrdAcceptedFailure(GuardedBuild<string> built) =>
        Failures(built.Value ?? "the build did not run", built.Refusal is null ? "" : $"the build was refused: {built.Refusal}");

    private static string GrdAnsweredFailure() => GrdAcceptedFailure(XscnPreviewGuard.Run(GrdNone, () => ""));
}
