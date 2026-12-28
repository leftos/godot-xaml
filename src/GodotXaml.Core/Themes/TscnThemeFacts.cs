using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Themes;

/// <summary>The theme facts of a <c>.tscn</c> or <c>.tres</c> text.</summary>
public static class TscnThemeFacts
{
    /// <summary>Reads the theme types a file declares and names.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="metadata">The engine classes.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="TscnParseException">The text is not one Godot's loader reads.</exception>
    public static ThemeFacts Of(string text, GodotMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(metadata);

        // resource_format_text.cpp:1127-1136: the loader skips a leading UTF-8 BOM.
        string source = text.Length > 0 && text[0] == (char)0xFEFF ? text[1..] : text;
        var scanner = new TscnScanner(source);
        try
        {
            var reader = new Reader(metadata, TscnReader.ReadHeader(scanner).Header.Type);
            for (TscnItem? item = scanner.Next(); item is not null; item = scanner.Next())
            {
                reader.Add(item);
            }

            return reader.Facts.Build();
        }
        catch (GodotValueParseException error)
        {
            throw new TscnParseException(error.Reason, error.Line, error.Column, error);
        }
    }

    // The section the property lines being read belong to.
    private enum Section
    {
        Other,
        Theme,
        Node,
    }

    private sealed class Reader(GodotMetadata metadata, string? resourceType)
    {
        private readonly Dictionary<string, string> _extPaths = new(StringComparer.Ordinal);
        private Section _section;
        private string? _nodeClass;

        public ThemeFactsBuilder Facts { get; } = new();

        public void Add(TscnItem item)
        {
            if (item is TscnTag tag)
            {
                Start(tag);
            }
            else if (item is TscnAssign assign)
            {
                Assign(assign);
            }
        }

        private void Start(TscnTag tag)
        {
            _section = Section.Other;
            var fields = new TscnTagFields(tag);
            switch (tag.Name)
            {
                case "ext_resource":
                    ExtResource(fields);
                    break;
                case "resource":
                    StartResource(resourceType);
                    break;
                case "sub_resource":
                    StartResource(fields.String("type"));
                    break;
                case "node":
                    StartNode(fields);
                    break;
                case "connection" when fields.Value("binds") is { } binds:
                    Facts.AddStrings(binds);
                    break;
            }
        }

        // A Theme the file refers to is one of its theme files, whatever property uses it.
        private void ExtResource(TscnTagFields fields)
        {
            if (fields.String("id") is { } id && fields.String("path") is { } path)
            {
                _extPaths[id] = path;
                if (fields.String("type") is { } type && XscnThemeLayout.IsTheme(metadata, metadata.FindClass(type)))
                {
                    Facts.AddThemeFile(path);
                }
            }
        }

        // A type the metadata does not know is an extension's class, which counts as a class.
        private void StartNode(TscnTagFields fields)
        {
            _section = Section.Node;
            _nodeClass = fields.Name("type") is { Length: > 0 } type ? type : null;
            if (_nodeClass is not null && metadata.FindClass(_nodeClass) is null)
            {
                Facts.AddClass(_nodeClass);
            }
        }

        private void StartResource(string? type)
        {
            if (type is not null && XscnThemeLayout.IsTheme(metadata, metadata.FindClass(type)))
            {
                _section = Section.Theme;
                Facts.StartTheme();
            }
        }

        private void Assign(TscnAssign assign)
        {
            if (_section == Section.Theme && XscnThemeItemNames.Split(assign.Name) is { } item)
            {
                Facts.AddItem(item, assign.Value, new LinePosition(assign.Line, assign.Column));
                return;
            }

            Facts.AddStrings(assign.Value);
            if (_section == Section.Node)
            {
                NodeProperty(assign);
            }
        }

        private void NodeProperty(TscnAssign assign)
        {
            if (assign.Name == ThemeFactsBuilder.Variation)
            {
                Facts.AddUse(assign.Value, _nodeClass, new LinePosition(assign.Line, assign.Column));
            }
            else if (assign.Name == ThemeFactsBuilder.Theme && PathOf(assign.Value) is { } path)
            {
                Facts.AddThemeFile(path);
            }
        }

        // The path a theme's value names: an ext_resource's, or a path value's own. A path value of a uid alone names none.
        private string? PathOf(GodotValue value) =>
            value switch
            {
                GodotResourceRef { Kind: GodotRefKind.External } external => _extPaths.GetValueOrDefault(external.Id),
                GodotPathRef reference => reference.Path,
                _ => null,
            };
    }
}
