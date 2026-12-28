using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Godot.NativeInterop;
using FileAccess = Godot.FileAccess;

namespace GodotXaml.Addon;

/// <summary>What a build under <see cref="XscnPreviewGuard"/> gave.</summary>
/// <typeparam name="T">What the build makes.</typeparam>
/// <param name="Value">What the build returned, which the caller owns even when it is refused; the default when it never ran.</param>
/// <param name="Refusal">Why the value must not be shown, or null.</param>
internal readonly record struct GuardedBuild<T>(T? Value, string? Refusal);

/// <summary>
/// The net behind the judge of a preview with scripts off. While a scope is open, a loader in front of Godot's own
/// (<see cref="XscnPreviewGuardLoader"/>) answers each path the opening thread loads that is not known to be safe with a
/// stand-in, a <see cref="PackedDataContainer"/>, and records it, so a path the judge missed runs no code and refuses the
/// preview. A canary, a file of the scope's own that only the guard answers with its stand-in, proves at both ends of the build
/// that the loader is in front. One scope is open at a time. Main thread only, but for the loader's questions, which another
/// thread asks in vain.
/// </summary>
internal sealed class XscnPreviewGuard : IDisposable
{
    private const string CanaryText = "[gd_resource type=\"Resource\" format=3]\n\n[resource]\n";

    private const string Unanswered = "the watch over what Godot loads did not answer, so project code could have run; render the preview again";

    // Godot's own limit of loaders (ResourceLoader::MAX_LOADERS).
    private const int MaxLoaders = 64;

    private static volatile XscnPreviewGuard? armed;

    private readonly int thread = System.Environment.CurrentManagedThreadId;

    private readonly Func<string, bool> accepts;

    // The canary's file, and that path as Godot asks for it.
    private readonly string canaryFile;

    private readonly string canary;

    // Every stand-in by its instance id, held as a Variant: a C# caller that loads one shares its wrapper and may dispose it.
    private readonly Dictionary<ulong, Variant> standIns = [];

    private readonly ulong canaryStandIn;

    // What answers when making a stand-in fails.
    private readonly ulong spare;

    private readonly HashSet<string> allowed = new(StringComparer.Ordinal);

    private readonly List<string> recorded = [];

    private XscnPreviewGuard(Func<string, bool> accepts, string canaryFile)
    {
        this.accepts = accepts;
        this.canaryFile = canaryFile;
        canary = ProjectSettings.LocalizePath(canaryFile);
        canaryStandIn = NewStandIn(canary);
        spare = NewStandIn("");
    }

    /// <summary>Whether a scope is open, on any thread.</summary>
    internal static bool IsOpen => armed is not null;

    /// <summary>The open scope when this thread opened it, else null.</summary>
    internal static XscnPreviewGuard? OnThisThread => armed is { } scope && scope.thread == System.Environment.CurrentManagedThreadId ? scope : null;

    /// <summary>The loader, made by the first scope; Godot may have dropped it since. Read only by the checks.</summary>
    internal static XscnPreviewGuardLoader? Loader { get; private set; }

    /// <summary>The path of the last scope's canary, in <c>LocalizePath</c>'s form, or null. Read only by the checks.</summary>
    internal static string? LastCanary { get; private set; }

    /// <summary>
    /// Runs the build with every load of this thread watched. A build that throws throws from here, the scope closed.
    /// </summary>
    /// <typeparam name="T">What the build makes.</typeparam>
    /// <param name="accepts">Whether a path, in <c>LocalizePath</c>'s form, may load as it is on disk.</param>
    /// <param name="build">The build, which is not called when the watch cannot start.</param>
    /// <returns>What the build returned, with a refusal when it asked for an unsafe path or the watch did not hold.</returns>
    /// <exception cref="InvalidOperationException">A scope is already open (<see cref="IsOpen"/>).</exception>
    internal static GuardedBuild<T> Run<T>(Func<string, bool> accepts, Func<T> build)
    {
        if (IsOpen)
        {
            throw new InvalidOperationException("a preview is already being built under the guard; wait until it is done");
        }

        using XscnPreviewGuard? scope = Open(accepts, out string reason);
        if (scope is null)
        {
            return new GuardedBuild<T>(default, $"the watch over what Godot loads could not start: {reason}");
        }

        if (!scope.AnswersOnceAdded())
        {
            return new GuardedBuild<T>(default, Unanswered);
        }

        T value;
        bool answered;
        try
        {
            value = build();
        }
        finally
        {
            answered = scope.AnswersCanary();
        }

        return new GuardedBuild<T>(value, scope.Refusal(answered));
    }

    /// <summary>
    /// Takes every registration of the loader out of Godot's loaders, for the addon's reload and exit; does nothing when none
    /// was made or a scope is open. Whether one is there is asked of Godot with a path no loader claims, since Godot prints an
    /// error for removing an absent loader.
    /// </summary>
    internal static void Remove()
    {
        if (IsOpen || Loader is not { } loader)
        {
            return;
        }

        string probe;
        try
        {
            probe = AddonTempFolder.Get().PathJoin($"{Guid.NewGuid():N}.gxprobe");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"godot-xaml: the preview guard's loader was left in place: {exception.Message}");
            return;
        }

        // A scope that another loader had come in front of has added it a second time.
        bool registered = XscnPreviewGuardLoader.IsAsked(probe);
        for (int removed = 0; registered && removed < MaxLoaders; removed++)
        {
            ResourceLoader.RemoveResourceFormatLoader(loader);
            registered = XscnPreviewGuardLoader.IsAsked(probe);
        }

        if (registered)
        {
            GD.PushWarning("godot-xaml: the preview guard's loader was left in place: Godot still asks it after every removal");
            return;
        }

        Loader = null;
        loader.Dispose();
    }

    /// <summary>Lets the scope this thread has open load the path as it is on disk; does nothing with none open.</summary>
    /// <param name="path">The path of a file the addon wrote itself.</param>
    internal static void Allow(string path) => OnThisThread?.allowed.Add(ProjectSettings.LocalizePath(path));

    /// <summary>
    /// Whether the guard answers the path rather than Godot's loaders: the canary, a C# script, a path that is not in its own
    /// <c>LocalizePath</c> form, since Godot opens it as written, and every other path not known to be safe. A failure to tell
    /// records the path and answers it.
    /// </summary>
    /// <param name="path">The path, as Godot remapped it.</param>
    /// <returns>False for a path that loads as it is on disk.</returns>
    internal bool Intercepts(string path)
    {
        try
        {
            string local = ProjectSettings.LocalizePath(path);
            return local == canary || IsCSharpScript(path) || !string.Equals(path, local, StringComparison.Ordinal) || !LoadsAsItIs(local);
        }
        // An exception that reached Godot would be an empty answer, and the file would load.
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            RecordFailure(path, exception);
            return true;
        }
    }

    /// <summary>
    /// The answer for an intercepted path, which is recorded: a stand-in whose path cache holds the original path, so that
    /// <c>Resource::set_path</c> returns early and never caches it. When a resource is already cached by that path the path cache
    /// stays empty, since setting another path would drop that resource from the cache. A C# script gets an error code, after
    /// which Godot loads the real one, since the C# runtime ends the process when it finds no script at the first <c>new</c> of a
    /// type.
    /// </summary>
    /// <param name="path">The path, as Godot remapped it.</param>
    /// <param name="originalPath">The path before the remap, or the source file of an import target.</param>
    /// <returns>The stand-in or the error code.</returns>
    internal Variant Answer(string path, string originalPath)
    {
        try
        {
            string local = ProjectSettings.LocalizePath(path);
            if (local == canary)
            {
                return standIns[canaryStandIn];
            }

            recorded.Add(local);
            if (IsCSharpScript(path))
            {
                return (int)Error.Unavailable;
            }

            return standIns[NewStandIn(ResourceLoader.HasCached(originalPath) ? "" : originalPath)];
        }
        // An exception that reached Godot would be an empty answer, and the file would load.
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            RecordFailure(path, exception);
            return standIns[spare];
        }
    }

    /// <summary>Takes every stand-in out of Godot's cache, closes the scope and deletes the canary.</summary>
    public void Dispose()
    {
        try
        {
            ForgetStandIns();
        }
        finally
        {
            armed = null;
            foreach (Variant standIn in standIns.Values)
            {
                standIn.Dispose();
            }

            DeleteCanary();
        }
    }

    // Writes a canary and opens a scope on this thread, or gives null and why the canary could not be written.
    private static XscnPreviewGuard? Open(Func<string, bool> accepts, out string reason)
    {
        reason = "";
        string file;
        try
        {
            file = AddonTempFolder.Get().PathJoin($"{Guid.NewGuid():N}.tres");
            File.WriteAllText(file, CanaryText);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            reason = exception.Message;
            return null;
        }

        var scope = new XscnPreviewGuard(accepts, file);
        armed = scope;
        LastCanary = scope.canary;
        return scope;
    }

    // Whether the guard answers its canary, its loader added in front when it does not at first: Godot drops every scripted
    // loader each time it updates its script classes.
    private bool AnswersOnceAdded()
    {
        if (AnswersCanary())
        {
            return true;
        }

        ResourceLoader.AddResourceFormatLoader(Loader ??= new XscnPreviewGuardLoader(), atFront: true);
        return AnswersCanary();
    }

    private bool AnswersCanary()
    {
        using Resource? loaded = ResourceLoader.Load(canaryFile, "", ResourceLoader.CacheMode.Ignore);
        return loaded?.GetInstanceId() == canaryStandIn;
    }

    private bool LoadsAsItIs(string path) =>
        allowed.Contains(path)
        || accepts(path)
        || !MayNameAFile(path)
        || XscnPreviewReferences.ClassificationInPlace(path).Kind == PreviewReferenceKind.Kept;

    // Whether Godot could find a file to load for the path. A network path counts as one, the disk not asked about it, and so
    // does a file whose only trace is a sidecar, by which Godot loads another.
    private static bool MayNameAFile(string path) =>
        XscnPreviewReferences
            .LoadedFiles(path)
            .Any(file =>
                file.UnsafeReason is not null
                || XscnPreviewStrings.IsRemotePath(file.Path)
                || FileAccess.FileExists(file.Path)
                || FileAccess.FileExists(file.Path + ".import")
                || FileAccess.FileExists(file.Path + ".remap")
            );

    private static bool IsCSharpScript(string path) =>
        path.StartsWith("csharp://", StringComparison.OrdinalIgnoreCase) || path.GetExtension().Equals("cs", StringComparison.OrdinalIgnoreCase);

    // The instance id of a new stand-in the scope holds.
    private ulong NewStandIn(string path)
    {
        // Godot 4.8 calls the class obsolete as a way to store data. No project file holds it, which is all that counts here.
#pragma warning disable CS0618
        using Resource standIn = new PackedDataContainer();
#pragma warning restore CS0618
        standIn.SetPathCache(path);
        ulong id = standIn.GetInstanceId();
        standIns.Add(id, standIn);
        return id;
    }

    private void RecordFailure(string path, Exception exception)
    {
        recorded.Add(path);
        GD.PushWarning($"godot-xaml: the preview guard could not judge {path}: {exception.Message}");
    }

    private string? Refusal(bool answered)
    {
        string[] paths = [.. recorded.Distinct(StringComparer.Ordinal)];
        if (paths.Length == 0)
        {
            return answered ? null : Unanswered;
        }

        string named = paths.Length == 1 ? paths[0] : $"{paths[0]} ({paths.Length - 1} more were asked for)";
        return $"{named} was asked for while the preview was built and may run code, which the check of the document did not find; "
            + XscnPreviewInstances.AllowScriptsHint;
    }

    // Godot's Resource::set_path sets a resource's own path and its key in the cache together, so the key of a cached stand-in
    // is its own path, whatever path was asked for. That may be no key, as a uid:// path is: given to the stand-in as its path,
    // it would leave the stand-in cached under its file's.
    private void ForgetStandIns()
    {
        foreach (Variant held in standIns.Values)
        {
            using Resource standIn = held.As<Resource>();
            string path = standIn.ResourcePath;
            if (path.Length > 0 && ResourceLoader.HasCached(path) && CachedId(path) == standIn.GetInstanceId())
            {
                standIn.ResourcePath = "";
            }
        }
    }

    // The instance id of the resource cached by the path, read without making a C# wrapper: another caller may hold the
    // resource's one wrapper, which could then neither be disposed nor left.
    private static ulong CachedId(string path)
    {
        using Variant key = path;
        using Variant cached = ResourceLoader.Singleton.Call(ResourceLoader.MethodName.GetCachedRef, key);
        using godot_variant native = cached.CopyNativeVariant();
        return cached.VariantType == Variant.Type.Object ? native.ObjectId : 0;
    }

    private void DeleteCanary()
    {
        try
        {
            File.Delete(canaryFile);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"godot-xaml: could not remove the preview guard's temp file {canaryFile}: {exception.Message}");
        }
    }
}
