using System.Diagnostics.CodeAnalysis;
using Godot;
using GodotXaml.Addon;

namespace GodotXaml.EditorChecks;

/// <summary>Says whether the preview guard's loader is registered, read by the editor checks.</summary>
[Tool]
[GlobalClass]
public partial class GuardProbe : RefCounted
{
    /// <summary>Asks Godot's loaders whether the guard's is among them now.</summary>
    /// <returns>True when the guard's loader is registered.</returns>
    [SuppressMessage("Performance", "CA1822", Justification = "GDScript calls it on an instance.")]
    public bool IsGuardRegistered() => XscnPreviewGuardLoader.IsAsked("res://none.gxprobe");
}
