using System;
using System.Linq;
using Godot;

namespace GodotXaml.AddonChecks;

/// <summary>
/// Loads the file its <c>--load=&lt;path&gt;</c> user argument names and quits with <see cref="Loaded"/>, for a check of a file
/// that could kill the process that loads it: the check starts this scene in a Godot of its own and reads its exit code.
/// </summary>
public partial class Survives : Node
{
    /// <summary>The user argument that names the file.</summary>
    internal const string LoadArgument = "--load=";

    /// <summary>The exit code of a load that gave a resource, which no crash and no failed start gives.</summary>
    internal const int Loaded = 10;

    private const int NotLoaded = 11;

    /// <inheritdoc/>
    public override void _Ready()
    {
        string argument = OS.GetCmdlineUserArgs().First(given => given.StartsWith(LoadArgument, StringComparison.Ordinal));
        string path = argument[LoadArgument.Length..];
        using Resource? resource = ResourceLoader.Load(path);
        GetTree().Quit(resource is null ? NotLoaded : Loaded);
    }
}
