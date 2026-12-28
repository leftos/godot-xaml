using System;
using Godot;

namespace GodotXaml.Addon;

/// <summary>
/// The resource loader in front of Godot's own through which <see cref="XscnPreviewGuard"/> watches what a preview's build
/// loads. It holds no rule: while a scope is open on the asking thread it asks the scope, else it recognizes nothing. It is no
/// global class, since Godot would then register a second one behind its own loaders.
/// </summary>
public partial class XscnPreviewGuardLoader : ResourceFormatLoader
{
    // Set on the thread that asks whether the loader is registered, for that one question.
    [ThreadStatic]
    private static bool probing;

    [ThreadStatic]
    private static bool probed;

    /// <summary>Whether the open scope answers the path itself. An existence test asks this too.</summary>
    /// <param name="path">The path, as Godot remapped it.</param>
    /// <param name="type">The type hint, which changes nothing.</param>
    /// <returns>False with no scope open on this thread.</returns>
    public override bool _RecognizePath(string path, StringName type)
    {
        // Godot's glue makes this StringName for the one call, and Godot calls for every load: left alone, each waits for the
        // finalizer.
        using (type)
        {
            if (probing)
            {
                probed = true;
                return false;
            }

            return XscnPreviewGuard.OnThisThread is { } scope && scope.Intercepts(path);
        }
    }

    /// <summary>Whether Godot asks this kind of loader about the path, on this thread: whether one is registered.</summary>
    /// <param name="path">A path no loader claims and nothing is cached by.</param>
    /// <returns>True when a registered guard loader was asked.</returns>
    internal static bool IsAsked(string path)
    {
        probed = false;
        probing = true;
        try
        {
            ResourceLoader.Exists(path);
        }
        finally
        {
            probing = false;
        }

        return probed;
    }

    /// <summary>The open scope's answer for a path it intercepts.</summary>
    /// <param name="path">The path, as Godot remapped it.</param>
    /// <param name="originalPath">The path before the remap, or the source file of an import target.</param>
    /// <param name="useSubThreads">Unused.</param>
    /// <param name="cacheMode">Unused.</param>
    /// <returns>A stand-in, or an error code, after which Godot asks the next loader.</returns>
    public override Variant _Load(string path, string originalPath, bool useSubThreads, int cacheMode) =>
        XscnPreviewGuard.OnThisThread is { } scope ? scope.Answer(path, originalPath) : (int)Error.Unavailable;

    /// <inheritdoc/>
    public override bool _Exists(string path) => false;

    /// <inheritdoc/>
    public override bool _HandlesType(StringName type)
    {
        type.Dispose();
        return false;
    }

    /// <inheritdoc/>
    public override string _GetResourceType(string path) => "";

    /// <inheritdoc/>
    public override long _GetResourceUid(string path) => ResourceUid.InvalidId;
}
