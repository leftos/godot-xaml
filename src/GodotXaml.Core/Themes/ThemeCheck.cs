using System.Collections.Immutable;
using GodotXaml.Core.Metadata;

namespace GodotXaml.Core.Themes;

/// <summary>A document of the project and its theme facts.</summary>
/// <param name="Path">The file's path, which findings repeat.</param>
/// <param name="Facts">What the file says about theme types.</param>
/// <param name="InAddons">Whether the file lies under <c>addons/</c>, whose types are never listed as unused.</param>
public sealed record ThemeSource(string Path, ThemeFacts Facts, bool InAddons);

/// <summary>What is wrong with a theme type name.</summary>
public enum ThemeFindingKind
{
    /// <summary>A node names a type no theme of the project and no default theme has.</summary>
    UnknownVariation,

    /// <summary>A node names a type that no theme gives a base, so Godot ignores the name.</summary>
    VariationWithoutBase,

    /// <summary>A type's base is neither an engine class nor a theme type.</summary>
    UnknownBase,

    /// <summary>Nothing names a type a theme declares.</summary>
    UnusedType,
}

/// <summary>One thing found about a theme type name.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="Path">The file it is in.</param>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column.</param>
/// <param name="Name">The variation or type.</param>
/// <param name="Other">The base of an <see cref="ThemeFindingKind.UnknownBase"/>; otherwise null.</param>
public sealed record ThemeFinding(ThemeFindingKind Kind, string Path, int Line, int Column, string Name, string? Other);

/// <summary>Judges the theme type names of a whole project.</summary>
public static class ThemeCheck
{
    /// <summary>
    /// Finds the variations Godot would ignore, the bases that name nothing and the types nothing names. Names compare ordinally.
    /// </summary>
    /// <param name="sources">Every document of the project that says something about theme types.</param>
    /// <param name="scriptLiterals">The string literals of the project's scripts, which mark a type as used and never make one known.</param>
    /// <remarks>The strings a document holds mark a type as used in the same way, and an extension's class counts as an engine class.</remarks>
    /// <param name="metadata">The engine classes.</param>
    /// <returns>The findings, by source order, then line, then column.</returns>
    public static ImmutableArray<ThemeFinding> Of(IReadOnlyList<ThemeSource> sources, IReadOnlySet<string> scriptLiterals, GodotMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(scriptLiterals);
        ArgumentNullException.ThrowIfNull(metadata);
        var names = new Names(sources, scriptLiterals, metadata);
        return [.. sources.SelectMany(source => names.Judge(source).OrderBy(found => found.Line).ThenBy(found => found.Column))];
    }

    // What the whole project declares and names.
    private sealed class Names
    {
        private readonly GodotMetadata _metadata;
        private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
        private readonly HashSet<string> _withBase = new(StringComparer.Ordinal);
        private readonly HashSet<string> _used;
        private readonly HashSet<string> _extensionClasses;

        public Names(IReadOnlyList<ThemeSource> sources, IReadOnlySet<string> scriptLiterals, GodotMetadata metadata)
        {
            _metadata = metadata;
            _used = new HashSet<string>(scriptLiterals, StringComparer.Ordinal);
            _used.UnionWith(sources.SelectMany(source => source.Facts.Uses).Select(use => use.Name));
            _used.UnionWith(sources.SelectMany(source => source.Facts.Strings));
            _extensionClasses = sources.SelectMany(source => source.Facts.Classes).ToHashSet(StringComparer.Ordinal);
            foreach (ThemeTypeDeclaration type in sources.SelectMany(source => source.Facts.Types))
            {
                Declare(type);
            }
        }

        public IEnumerable<ThemeFinding> Judge(ThemeSource source)
        {
            foreach (ThemeTypeUse use in source.Facts.Uses)
            {
                if (Variation(use) is { } kind)
                {
                    yield return new ThemeFinding(kind, source.Path, use.Line, use.Column, use.Name, null);
                }
            }

            foreach (ThemeTypeDeclaration type in source.Facts.Types)
            {
                if (type.Base is { } baseType && !IsKnownBase(baseType))
                {
                    yield return new ThemeFinding(ThemeFindingKind.UnknownBase, source.Path, type.Line, type.Column, type.Name, baseType);
                }

                if (!source.InAddons && IsUnused(type.Name))
                {
                    yield return new ThemeFinding(ThemeFindingKind.UnusedType, source.Path, type.Line, type.Column, type.Name, null);
                }
            }
        }

        private void Declare(ThemeTypeDeclaration type)
        {
            _declared.Add(type.Name);
            if (type.Base is { } baseType)
            {
                _withBase.Add(type.Name);

                // A type that is its own base is not thereby used.
                if (!string.Equals(baseType, type.Name, StringComparison.Ordinal))
                {
                    _used.Add(baseType);
                }
            }
        }

        private ThemeFindingKind? Variation(ThemeTypeUse use)
        {
            if (_withBase.Contains(use.Name) || GodotDefaultVariations.Names.Contains(use.Name))
            {
                return null;
            }

            if (string.Equals(use.Name, use.NodeClass, StringComparison.Ordinal))
            {
                return null;
            }

            return _declared.Contains(use.Name) ? ThemeFindingKind.VariationWithoutBase : ThemeFindingKind.UnknownVariation;
        }

        private bool IsClass(string name) => _metadata.FindClass(name) is not null || _extensionClasses.Contains(name);

        private bool IsKnownBase(string name) => IsClass(name) || _declared.Contains(name) || GodotDefaultVariations.Names.Contains(name);

        private bool IsUnused(string name) => !_used.Contains(name) && !IsClass(name) && !GodotDefaultVariations.Names.Contains(name);
    }
}
