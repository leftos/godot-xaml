namespace GodotXaml.Core.LoadPaths;

/// <summary>The work limit both load-path finders share.</summary>
internal static class LoadPathLimits
{
    // 16,777,216 (2^24): the code points the shader tokenizer runs may read in all, and the UTF-16 units the BBCode
    // candidates may hold in all.
    internal const int MaxUnits = 16_777_216;
}
