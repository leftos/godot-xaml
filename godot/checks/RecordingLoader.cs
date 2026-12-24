using System.Collections.Generic;
using System.Threading;
using Godot;

namespace GodotXaml.AddonChecks;

/// <summary>
/// A resource loader that loads nothing and notes each path Godot asks the loaders about. Put in front of the others, it sees
/// every load and every existence test before one of them takes it, the path as Godot remapped it. It is no global class, since a
/// preview with scripts off refuses a project that declares a loader as one.
/// </summary>
public partial class RecordingLoader : ResourceFormatLoader
{
    // A load can ask from a worker thread.
    private readonly Lock gate = new();

    private readonly List<(string Path, string Type)> notes = [];

    /// <summary>The paths asked about so far, each with the type hint, in order.</summary>
    internal (string Path, string Type)[] Notes
    {
        get
        {
            lock (gate)
            {
                return [.. notes];
            }
        }
    }

    /// <inheritdoc/>
    public override bool _RecognizePath(string path, StringName type)
    {
        string hint = type.ToString();
        lock (gate)
        {
            notes.Add((path, hint));
        }

        return false;
    }

    /// <inheritdoc/>
    public override long _GetResourceUid(string path) => ResourceUid.InvalidId;
}
