using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Xscn;
using GodotXaml.LanguageServer.Protocol;
using Microsoft.Language.Xml;
using TextSpan = GodotXaml.Core.Diagnostics.TextSpan;

namespace GodotXaml.LanguageServer;

/// <summary>
/// Answers go to definition on a theme item's name (<c>{Palette.blood}</c>) with where the item it names is written in the
/// same document: the attribute's name of an <c>x:ThemeType</c>, or the <c>Name</c> text of an <c>x:Prop</c>.
/// </summary>
internal sealed class DefinitionHandler(DocumentStore store, ProjectCache projects, ParseCache cache)
{
    /// <summary>The definition of the name at a position of a document.</summary>
    /// <param name="uri">The document's URI.</param>
    /// <param name="position">The 0-based position, clamped into the text.</param>
    /// <param name="cancellation">The request's cancellation.</param>
    /// <returns>Where the item stands, or null for a document not open or a position on no name of an item.</returns>
    public async Task<Location?> DefinitionAsync(string uri, LspPosition position, CancellationToken cancellation)
    {
        if (store.Find(uri) is not { } document)
        {
            return null;
        }

        // The project's lookup takes its lock and may load metadata: it must not run on the dispatch thread.
        await Task.Yield();

        ProjectContext? project = await projects.ResolveAsync(document).ConfigureAwait(false);
        if (project is null)
        {
            return null;
        }

        LspRange? range = await Task.Run(() => Find(document, project.Metadata, position), cancellation).ConfigureAwait(false);

        // A change or a close that landed while it ran makes the answer describe text the buffer no longer holds.
        return range is not null && store.IsCurrent(document) ? new Location(uri, range) : null;
    }

    private LspRange? Find(OpenDocument document, GodotMetadata metadata, LspPosition position)
    {
        string text = document.Text;
        LineMap lines = new(text);
        int offset = lines.ClampedOffset(new LinePosition(position.Line, position.Character));
        XscnCursorContext context = XscnParser.ContextAt(text, offset, metadata);
        if (context.Kind != XscnCursorKind.AttributeValue || NameIn(text, context.Replace) is not { } name)
        {
            return null;
        }

        XscnDocument parsed = cache.Get(document, metadata).Document;
        if (ThemeNameRules.At(metadata, text, parsed, context) is not { } slot || !slot.Items.ContainsKey(name))
        {
            return null;
        }

        return ThemeItemPlace.Find(text, parsed.FormatPrefix, slot, name) is { } span ? RangeOf(lines, span) : null;
    }

    private static string? NameIn(string text, TextSpan value)
    {
        string decoded = XmlText.DecodeAttribute(text.Substring(value.Start, value.Length));
        return NameRules.KeyReference().Match(decoded) is { Success: true } match ? match.Groups[1].Value : null;
    }

    private static LspRange RangeOf(LineMap lines, TextSpan span)
    {
        LinePosition start = lines.ZeroBased(span.Start);
        LinePosition end = lines.ZeroBased(span.End);
        return new LspRange(new LspPosition(start.Line, start.Column), new LspPosition(end.Line, end.Column));
    }
}

/// <summary>
/// Where a Theme's item is written. The reader's properties hold no position, so the Theme's XML is read again with the
/// reader's rule for an item set more than once: an <c>x:ThemeType</c>'s attribute that comes first is the one, else the
/// last <c>x:Prop</c>.
/// </summary>
internal static class ThemeItemPlace
{
    /// <summary>The span that names an item in its Theme.</summary>
    /// <param name="text">The document's text, broken or not.</param>
    /// <param name="formatPrefix">The prefix the root binds to the format, or null when it binds none.</param>
    /// <param name="slot">The slot, which holds the Theme and the kind of the item.</param>
    /// <param name="name">The item's name, without braces.</param>
    /// <returns>An attribute's name or an <c>x:Prop</c>'s <c>Name</c> text, or null when the XML shows neither.</returns>
    public static TextSpan? Find(string text, string? formatPrefix, ThemeNameSlot slot, string name)
    {
        if (formatPrefix is null || !XscnThemeNames.TrySplit(name, out string type, out string item))
        {
            return null;
        }

        if (ElementAt(text, slot.Theme.Start) is not { } theme)
        {
            return null;
        }

        Wanted wanted = new(type, XscnThemeItemNames.AttributeName(slot.Kind, item), XscnThemeItemNames.Compose(type, slot.Kind, item));
        List<Setting> settings = [.. Settings(theme, formatPrefix, wanted)];
        if (settings.Count == 0)
        {
            return null;
        }

        return settings[0].Grouped ? settings[0].Span : settings.Last(s => !s.Grouped).Span;
    }

    // The element that starts at an offset: each step goes into the last child that starts at or before it.
    private static IXmlElementSyntax? ElementAt(string text, int start)
    {
        SyntaxNode? node = Parser.ParseText(text);
        while (node is not null && !(node is IXmlElementSyntax && node.SpanStart == start))
        {
            node = node.ChildNodes.LastOrDefault(c => c.SpanStart <= start);
        }

        return node as IXmlElementSyntax;
    }

    // The settings of the item among the Theme's own elements, in document order; of the types of one name only the first
    // is read.
    private static IEnumerable<Setting> Settings(IXmlElementSyntax theme, string formatPrefix, Wanted wanted)
    {
        List<IXmlElementSyntax> own = [.. theme.Content.OfType<IXmlElementSyntax>().Where(e => e.NameNode?.Prefix == formatPrefix)];
        IXmlElementSyntax? type = own.FirstOrDefault(e => IsNamed(e, ThemeTypeRules.Element, wanted.Type));
        foreach (IXmlElementSyntax child in own)
        {
            bool grouped = child == type;
            if ((grouped ? AttributeSpan(child, wanted.AttributeName) : PropSpan(child, wanted.GodotName)) is { } span)
            {
                yield return new Setting(grouped, span);
            }
        }
    }

    private static bool IsNamed(IXmlElementSyntax element, string localName, string name) =>
        element.NameNode.LocalName == localName && Attribute(element, "Name")?.Value is { } written && XmlText.DecodeAttribute(written) == name;

    private static TextSpan? AttributeSpan(IXmlElementSyntax type, string attributeName) =>
        Attribute(type, attributeName)?.NameNode is { } name ? new TextSpan(name.SpanStart, name.Width) : null;

    // As the reader has it, an x:Prop without a Value sets nothing.
    private static TextSpan? PropSpan(IXmlElementSyntax element, string godotName) =>
        IsNamed(element, "Prop", godotName) && Attribute(element, "Value") is not null ? ValueSpan(Attribute(element, "Name")) : null;

    private static XmlAttributeSyntax? Attribute(IXmlElementSyntax element, string name) =>
        element.AttributesNode.OfType<XmlAttributeSyntax>().FirstOrDefault(a => a.NameNode?.FullName == name);

    // The value's text between the quotes, as the reader takes it.
    private static TextSpan? ValueSpan(XmlAttributeSyntax? attribute) =>
        attribute?.ValueNode is { } value
            ? new TextSpan(value.StartQuoteToken.SpanStart + value.StartQuoteToken.Width, attribute.Value?.Length ?? 0)
            : null;

    // The item looked for, by the names each form writes.
    private sealed record Wanted(string Type, string AttributeName, string GodotName);

    // One place that sets the item: an x:ThemeType's attribute, else an x:Prop.
    private sealed record Setting(bool Grouped, TextSpan Span);
}
