using System.Collections.Immutable;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Themes;

// Gathers the facts of one document; both file forms add to it, so they agree on what a type, a use and a theme file are.
internal sealed class ThemeFactsBuilder
{
    public const string Variation = "theme_type_variation";

    public const string Theme = "theme";

    private readonly ImmutableArray<ThemeTypeDeclaration>.Builder _types = ImmutableArray.CreateBuilder<ThemeTypeDeclaration>();
    private readonly ImmutableArray<ThemeTypeUse>.Builder _uses = ImmutableArray.CreateBuilder<ThemeTypeUse>();
    private readonly ImmutableArray<string>.Builder _themeFiles = ImmutableArray.CreateBuilder<string>();
    private readonly HashSet<string> _seenFiles = new(StringComparer.Ordinal);

    private readonly ImmutableArray<string>.Builder _classes = ImmutableArray.CreateBuilder<string>();
    private readonly HashSet<string> _seenClasses = new(StringComparer.Ordinal);
    private readonly ImmutableArray<string>.Builder _strings = ImmutableArray.CreateBuilder<string>();
    private readonly HashSet<string> _seenStrings = new(StringComparer.Ordinal);

    // Where each type of the Theme being read stands in _types.
    private readonly Dictionary<string, int> _themeTypes = new(StringComparer.Ordinal);

    public void StartTheme() => _themeTypes.Clear();

    // The position counts only for the type's first item. The last base_type wins, as Godot sets properties in order.
    public void AddItem(XscnThemeItemName item, GodotValue? value, LinePosition position)
    {
        if (!_themeTypes.TryGetValue(item.Type, out int index))
        {
            index = _types.Count;
            _themeTypes.Add(item.Type, index);
            _types.Add(new ThemeTypeDeclaration(item.Type, null, position.Line, position.Column));
        }

        if (item.Kind == XscnThemeItemNames.Base)
        {
            _types[index] = _types[index] with { Base = NameOf(value) };
        }
    }

    public void AddUse(GodotValue? value, string? nodeClass, LinePosition position)
    {
        if (NameOf(value) is { } name)
        {
            _uses.Add(new ThemeTypeUse(name, nodeClass, position.Line, position.Column));
        }
    }

    public void AddThemeFile(string path)
    {
        if (_seenFiles.Add(path))
        {
            _themeFiles.Add(path);
        }
    }

    // A class of a node that the metadata does not know.
    public void AddClass(string name)
    {
        if (_seenClasses.Add(name))
        {
            _classes.Add(name);
        }
    }

    // Every name a value holds, itself or at any depth inside it.
    public void AddStrings(GodotValue value)
    {
        foreach (GodotValue inner in TscnValues.SelfAndDescendants(value))
        {
            if (inner is GodotPackedStrings packed)
            {
                foreach (string item in packed.Items)
                {
                    AddString(item);
                }
            }
            else if (NameOf(inner) is { } text)
            {
                AddString(text);
            }
        }
    }

    // A name of a theme item (Palette.blood) uses the type it names.
    public void AddNamedType(string reference)
    {
        if (XscnThemeNames.TrySplit(reference, out string type, out _))
        {
            AddString(type);
        }
    }

    private void AddString(string text)
    {
        if (text.Length > 0 && _seenStrings.Add(text))
        {
            _strings.Add(text);
        }
    }

    public ThemeFacts Build() =>
        new(_types.ToImmutable(), _uses.ToImmutable(), _themeFiles.ToImmutable(), _classes.ToImmutable(), _strings.ToImmutable());

    private static string? NameOf(GodotValue? value) =>
        value switch
        {
            GodotStringName { Value.Length: > 0 } name => name.Value,
            GodotString { Value.Length: > 0 } text => text.Value,
            _ => null,
        };
}
