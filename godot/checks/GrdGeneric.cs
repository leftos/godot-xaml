using Godot;

namespace GodotXaml.AddonChecks;

/// <summary>
/// A generic resource, whose script for a constructed type Godot loads by a <c>csharp://</c> path with no file. It has a file
/// of its own name, since only such a class gets a script path.
/// </summary>
/// <typeparam name="T">Makes the constructed type; holds nothing.</typeparam>
public partial class GrdGeneric<T> : Resource;
