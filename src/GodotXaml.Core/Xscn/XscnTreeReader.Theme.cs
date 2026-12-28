using GodotXaml.Core.Diagnostics;
using Microsoft.Language.Xml;
using TextSpan = GodotXaml.Core.Diagnostics.TextSpan;

namespace GodotXaml.Core.Xscn;

/// <summary>
/// The <c>x:ThemeType</c> elements of a Theme. Each item is set on the Theme itself, under its Godot name, so a grouped
/// Theme reads as a flat one does; the element leaves a record that holds no value.
/// </summary>
internal sealed partial class XscnTreeReader
{
    // The class whose resources, and those of every class inheriting it, hold theme types.
    private const string ThemeClass = "Theme";

    // The theme override family that a Godot with theme sounds has (scene/gui/control.cpp).
    private const string SoundFamily = "theme_override_sounds/";

    // Whether the metadata's Godot has theme sounds, looked up at the first sound.
    private bool? hasSounds;

    private void AddThemeType(ElementParts parent, IXmlElementSyntax element)
    {
        if (parent.IsNode || parent.Class is not { } cls || !metadata.Inherits(cls, ThemeClass))
        {
            Report(XscnCodes.MisplacedElement, $"<{FullName(element)}> belongs inside a Theme.", NameSpan(element));
            return;
        }

        ThemeParts theme = parent.Theme ??= new ThemeParts(parent.Properties);
        List<AttributeText> attributes = [.. FirstOfEachName(element).Select(Attribute)];
        string? name = ThemeTypeName(theme, element, attributes.Find(IsThemeTypeName));
        var type = new ThemeTypeParts(parent, theme, new ElementParts(element, ElementKind.ThemeType, null, isRoot: false), name);
        foreach (AttributeText attribute in attributes.Where(attribute => !IsThemeTypeName(attribute)))
        {
            ReadThemeAttribute(type, attribute);
        }

        ReadThemeTypeContent(type);
        if (name is null)
        {
            return;
        }

        if (attributes.Count == 1 && !element.Elements.Any())
        {
            Warn(XscnCodes.EmptyThemeType, $"The theme type {name} sets nothing, so Godot stores nothing for it.", NameSpan(element));
        }

        theme.Types.Add(
            new XscnThemeType
            {
                Name = name,
                LeadingComments = TakePending(parent),
                TrailingComments = CommentList(type.Element.Pending),
                Span = SpanOf(element.AsNode),
            }
        );
    }

    private static bool IsThemeTypeName(AttributeText attribute) => attribute is { Prefix.Length: 0, LocalName: "Name" };

    // The type's name, or null after a diagnostic; what a type without a usable name holds is read for its own errors and
    // not kept.
    private string? ThemeTypeName(ThemeParts theme, IXmlElementSyntax element, AttributeText? name)
    {
        if (name is null)
        {
            Report(XscnCodes.MissingAttribute, $"<{FullName(element)}> needs Name=\"…\", the theme type.", NameSpan(element));
        }
        else if (name.Value.Length == 0)
        {
            Report(XscnCodes.MissingAttribute, $"<{FullName(element)}> has an empty Name; every theme type needs one.", name.Span);
        }
        else if (name.Value.Contains('/', StringComparison.Ordinal))
        {
            Report(XscnCodes.InvalidValue, "Expected a theme type's name, which holds no '/'.", name.ValueSpan);
        }
        else if (!theme.TypeNames.Add(name.Value))
        {
            string message = $"The Theme already has an <{FullName(element)}> named {name.Value}; this one is not read.";
            Report(XscnCodes.RepeatedThemeItem, message, name.ValueSpan);
        }
        else
        {
            return name.Value;
        }

        return null;
    }

    private void ReadThemeAttribute(ThemeTypeParts type, AttributeText attribute)
    {
        if (attribute.Prefix.Length > 0 || XscnThemeItemNames.SplitAttribute(attribute.LocalName) is not { } item)
        {
            UnknownAttribute(type.Element.Syntax, attribute);
            return;
        }

        CheckKindInVersion(item.Kind, attribute.NameSpan);
        XscnValue value = ReadValue(attribute, item.Kind.Type);
        AddThemeItem(type, new XscnProperty(GodotNameOf(type, item), value), attribute.NameSpan);
    }

    // A theme type holds only its own property elements, each an item set to a resource.
    private void ReadThemeTypeContent(ThemeTypeParts type)
    {
        IXmlElementSyntax element = type.Element.Syntax;
        foreach (SyntaxNode item in element.Content.Skip(CommentInStartTag(element) ? 1 : 0))
        {
            if (item is not IXmlElementSyntax child)
            {
                ReadLooseItem(item, type.Element.Pending);
            }
            else if (!TooDeep(child) && !RefusedBetaScene(child))
            {
                elementDepth++;
                ReadThemeTypeChild(type, child);
                elementDepth--;
            }
        }
    }

    private void ReadThemeTypeChild(ThemeTypeParts type, IXmlElementSyntax child)
    {
        if (KindOf(child) != TagKind.Property)
        {
            string owner = FullName(type.Element.Syntax);
            string message = $"<{FullName(child)}> does not belong in {owner}, which holds only its own property elements.";
            Report(XscnCodes.MisplacedElement, message, NameSpan(child));
        }
        else if (HeldProperty(type.Element, child, name => ThemeElementName(type, child, name)) is { } property)
        {
            AddThemeItem(type, property, NameSpan(child));
        }
    }

    // The Godot name of the item a property element names, or null after a diagnostic for one that holds no resource.
    private string? ThemeElementName(ThemeTypeParts type, IXmlElementSyntax element, string name)
    {
        // Another owner's element is reported as such already.
        if (!FullName(element).StartsWith(FullName(type.Element.Syntax) + ".", StringComparison.Ordinal))
        {
            return null;
        }

        if (XscnThemeItemNames.SplitAttribute(name) is { } item && item.Kind.Type == ObjectType)
        {
            CheckKindInVersion(item.Kind, NameSpan(element));
            return GodotNameOf(type, item);
        }

        string kindName = name.Split('.')[0];
        bool known =
            XscnFormatVocabulary.ThemeTypeAttributes.Contains(kindName) || XscnThemeItemNames.Kinds.Any(kind => kind.AttributeName == kindName);
        string message = $"<{FullName(element)}> is no item that holds a resource, which Fonts, Icons, Sounds and Styles have.";
        Report(XscnCodes.InvalidPropertyElement, WithNewerToolHint(message, known), NameSpan(element));
        return null;
    }

    private static string GodotNameOf(ThemeTypeParts type, (XscnThemeItemKind Kind, string Item) item) =>
        XscnThemeItemNames.Compose(type.Name ?? "", item.Kind, item.Item);

    private void CheckKindInVersion(XscnThemeItemKind kind, TextSpan span)
    {
        if (kind != XscnThemeItemNames.Sounds)
        {
            return;
        }

        hasSounds ??= metadata.Classes.Any(c => c.ThemeOverrides.Any(item => item.Name.StartsWith(SoundFamily, StringComparison.Ordinal)));
        if (!hasSounds.Value)
        {
            Warn(XscnCodes.ThemeKindNotInVersion, $"Godot {metadata.Version} has no theme {kind.GodotName}, so it ignores this item.", span);
        }
    }

    // Sets an x:ThemeType's item on its Theme, unless the Theme has it already in either form.
    private void AddThemeItem(ThemeTypeParts type, XscnProperty property, TextSpan span)
    {
        if (type.Name is null)
        {
            return;
        }

        if (type.Theme.Flat.Contains(property.GodotName) || !type.Theme.Grouped.Add(property.GodotName))
        {
            ReportRepeatedItem(property.GodotName, span);
            return;
        }

        type.Owner.Properties.Add(property);
    }

    // Sets a property an x:Prop or a property element gives, unless an x:ThemeType before it holds that item. Two of them may
    // set one property; the last one wins.
    private void AddProperty(ElementParts parts, XscnProperty property, TextSpan span)
    {
        if (parts.Theme is { } theme)
        {
            if (theme.Grouped.Contains(property.GodotName))
            {
                ReportRepeatedItem(property.GodotName, span);
                return;
            }

            theme.Flat.Add(property.GodotName);
        }

        parts.Properties.Add(property);
    }

    private void ReportRepeatedItem(string godotName, TextSpan span) =>
        Report(XscnCodes.RepeatedThemeItem, $"The Theme already sets {godotName}; the first value is kept.", span);

    private void Warn(string code, string message, TextSpan span) => diagnostics.Add(new XscnDiagnostic(code, XscnSeverity.Warning, message, span));

    /// <summary>What a Theme's <c>x:ThemeType</c> elements have given so far.</summary>
    /// <param name="before">The properties the Theme has before its first <c>x:ThemeType</c>.</param>
    private sealed class ThemeParts(IEnumerable<XscnProperty> before)
    {
        public List<XscnThemeType> Types { get; } = [];

        public HashSet<string> TypeNames { get; } = new(StringComparer.Ordinal);

        // The Godot names the x:ThemeType elements set.
        public HashSet<string> Grouped { get; } = new(StringComparer.Ordinal);

        // The Godot names the Theme sets in any other way.
        public HashSet<string> Flat { get; } = new(before.Select(property => property.GodotName), StringComparer.Ordinal);
    }

    /// <summary>An <c>x:ThemeType</c> being read.</summary>
    /// <param name="Owner">The Theme's element.</param>
    /// <param name="Theme">What the Theme's types have given.</param>
    /// <param name="Element">The <c>x:ThemeType</c>.</param>
    /// <param name="Name">The type's name, or null when it has no usable one and nothing of it is kept.</param>
    private sealed record ThemeTypeParts(ElementParts Owner, ThemeParts Theme, ElementParts Element, string? Name);
}
