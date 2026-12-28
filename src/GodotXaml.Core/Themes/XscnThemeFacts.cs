using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Themes;

/// <summary>The theme facts of a parsed <c>.xscn</c> or <c>.xres</c> document.</summary>
public static class XscnThemeFacts
{
    /// <summary>Reads the theme types a document declares and names.</summary>
    /// <param name="document">The parsed document.</param>
    /// <param name="text">The text it was parsed from, for lines and columns.</param>
    /// <param name="metadata">The engine classes.</param>
    /// <returns>The facts.</returns>
    public static ThemeFacts Of(XscnDocument document, string text, GodotMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(metadata);
        var walk = new Walk(new LineMap(text), metadata);
        walk.Element(document.Root);
        foreach (XscnResource resource in document.Resources)
        {
            walk.Resource(resource);
        }

        return walk.Facts.Build();
    }

    private sealed class Walk(LineMap lines, GodotMetadata metadata)
    {
        public ThemeFactsBuilder Facts { get; } = new();

        public void Element(XscnElement element)
        {
            if (element is XscnNodeElement node)
            {
                Node(node);
            }
            else if (element is XscnResource resource)
            {
                Resource(resource);
            }
        }

        public void Resource(XscnResource resource)
        {
            bool theme = XscnThemeLayout.IsTheme(metadata, resource.Type);
            if (theme)
            {
                Theme(resource);
            }

            foreach (XscnProperty property in resource.Properties)
            {
                TypedTheme(property, resource.Type);
                Value(property, isThemeItem: theme && XscnThemeItemNames.Split(property.GodotName) is not null);
            }
        }

        private void Node(XscnNodeElement node)
        {
            string? nodeClass = ClassOf(node);
            foreach (XscnProperty property in node.Properties)
            {
                NodeProperty(property, nodeClass, node.Span);
                TypedTheme(property, (node as XscnNode)?.Type);
                Value(property, isThemeItem: false);
            }

            foreach (GodotValue bound in node.Connections.SelectMany(connection => connection.Binds))
            {
                Facts.AddStrings(bound);
            }

            foreach (XscnNodeElement child in node.Children)
            {
                Node(child);
            }
        }

        // The node's class by its tag; one the metadata does not know is an extension's class, which counts as a class.
        private string? ClassOf(XscnNodeElement node)
        {
            if (node is XscnNode { Type: XscnUnknownType unknown })
            {
                Facts.AddClass(unknown.Name);
                return unknown.Name;
            }

            return node is XscnNode { Type: XscnClassType type } ? type.Class.Name : null;
        }

        private void NodeProperty(XscnProperty property, string? nodeClass, TextSpan span)
        {
            if (property.GodotName == ThemeFactsBuilder.Variation)
            {
                Facts.AddUse(ValueOf(property), nodeClass, Position(span));
            }
            else if (property.GodotName == ThemeFactsBuilder.Theme && PathOf(property.Value) is { } path)
            {
                Facts.AddThemeFile(path);
            }
        }

        // The path a theme's value names: a file's, or a path value's own. A path value of a uid alone names none.
        private static string? PathOf(XscnValue value) =>
            value switch
            {
                XscnFile file => file.Path,
                XscnScalar { Value: GodotPathRef reference } => reference.Path,
                _ => null,
            };

        // A file on a property the element's class types as a Theme; a script's own property has no type here.
        private void TypedTheme(XscnProperty property, XscnType? type)
        {
            if (
                property.Value is XscnFile file
                && type is XscnClassType { Class: var cls }
                && metadata.FindProperty(cls, property.GodotName) is { } info
                && XscnThemeLayout.IsTheme(metadata, metadata.FindClass(info.ClassName))
            )
            {
                Facts.AddThemeFile(file.Path);
            }
        }

        // What an inline resource holds counts wherever it is; a theme item's own value names nothing, but the item it was read
        // by name from does.
        private void Value(XscnProperty property, bool isThemeItem)
        {
            if (property.Reference is { } reference)
            {
                Facts.AddNamedType(reference);
            }

            if (property.Value is XscnInline inline)
            {
                Resource(inline.Resource);
            }
            else if (!isThemeItem && property.Value is XscnScalar scalar)
            {
                Facts.AddStrings(scalar.Value);
            }
        }

        private void Theme(XscnResource theme)
        {
            Facts.StartTheme();
            foreach (XscnProperty property in theme.Properties)
            {
                if (XscnThemeItemNames.Split(property.GodotName) is { } item)
                {
                    TextSpan span = theme.ThemeTypes.FirstOrDefault(type => type.Name == item.Type)?.Span ?? theme.Span;
                    Facts.AddItem(item, ValueOf(property), Position(span));
                }
            }
        }

        private LinePosition Position(TextSpan span) => lines.OneBased(span.Start);

        private static GodotValue? ValueOf(XscnProperty property) => (property.Value as XscnScalar)?.Value;
    }
}
