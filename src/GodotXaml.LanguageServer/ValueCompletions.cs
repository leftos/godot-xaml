using System.Globalization;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Xscn;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer;

/// <summary>The candidates of a value and the text they replace.</summary>
/// <param name="Replace">The span each candidate replaces.</param>
/// <param name="Candidates">The candidates.</param>
internal sealed record ValueCandidates(TextSpan Replace, IEnumerable<CompletionCandidate> Candidates);

/// <summary>
/// The values a property attribute or theme override item takes, by its type on the element's class: an enum's members
/// over the whole value; a flags member over the space- or comma-separated word at the cursor, less the members the other
/// parts hold; <c>True</c> and <c>False</c> for a bool; and, for a resource property or a theme override whose hint takes
/// a resource, a <c>{Key}</c> for each root <c>x:Resources</c> entry whose class the hint takes (an entry of unknown class
/// included); for a color or a whole number in a Theme, a <c>{Type.item}</c> for each item it may name. A <c>res://</c>
/// path in any attribute takes the entries of its folder. An <c>x:Connect</c>'s
/// <c>Signal</c> takes the signals of the node it sits in. Otherwise an unknown class or attribute, an <c>x:</c>
/// attribute, a signal and every other type get none.
/// </summary>
/// <param name="scope">The document.</param>
/// <param name="context">The value's context.</param>
/// <param name="offset">The cursor's offset.</param>
internal sealed class ValueCompletions(CompletionScope scope, XscnCursorContext context, int offset)
{
    /// <summary>The candidates.</summary>
    /// <returns>The candidates and their range, or null where the value takes none.</returns>
    public ValueCandidates? Candidates()
    {
        if (context.Typed.StartsWith(PathCompletions.Scheme, StringComparison.Ordinal))
        {
            return Paths();
        }

        // A typed slash asks for a path's next folder only: in any other value it is text.
        if (scope.SlashTyped)
        {
            return null;
        }

        if (IsConnectSignal())
        {
            return Signals();
        }

        // A slot that takes a theme item's name offers nothing of its own.
        return (IsThemeType() ? ThemeTypeValues() : PropertyValues()) ?? ThemeNames();
    }

    // The items the value may name, less those that would make a ring.
    private ValueCandidates? ThemeNames()
    {
        if (scope.SpaceTyped || ThemeNameRules.At(scope.Metadata, scope.Text, scope.Parse.Document, context) is not { } slot)
        {
            return null;
        }

        CompletionItemKind kind = slot.IsColor ? CompletionItemKind.Color : CompletionItemKind.Value;
        List<CompletionCandidate> names = [.. slot.Items.Values.Where(item => !slot.MakesRing(item)).Select(item => ThemeName(item, kind))];
        return names.Count == 0 ? null : Values(names);
    }

    private static CompletionCandidate ThemeName(ThemeNameItem item, CompletionItemKind kind)
    {
        string label = "{" + item.Name + "}";
        return new CompletionCandidate(label, kind, item.Value, Escaped(label));
    }

    // The attribute's name is read first: the format's prefix needs the document's parse.
    private bool IsConnectSignal() =>
        context is { AttributeName: "Signal", ElementName: "Connect", ElementPrefix: { } prefix } && prefix == scope.FormatPrefix;

    // The signals of the node the connection sits in; a parent whose class the document does not say, such as a scene's
    // instance, has none.
    private ValueCandidates? Signals()
    {
        if (scope.SpaceTyped || context.Ancestors is not [.., { Class: { } cls } parent])
        {
            return null;
        }

        bool isNode = scope.ShapeOf(parent) == ElementShape.ClassElement && scope.Metadata.Inherits(cls, "Node");
        return isNode ? Values(scope.Metadata.SignalsOf(cls).Select(s => Signal(s.CSharpName!))) : null;
    }

    private static CompletionCandidate Signal(string name) => new(name, CompletionItemKind.Event, "signal", name);

    private bool IsThemeType() =>
        context is { ElementName: ThemeTypeRules.Element, ElementPrefix: { } prefix, AttributeName: not null } && prefix == scope.FormatPrefix;

    // Name and Base take the classes with theme items, Base also the Theme's other types; an item's value takes what the
    // same theme override's does, and {x:Null} for a resource.
    private ValueCandidates? ThemeTypeValues()
    {
        if (scope.SpaceTyped || ThemeTypeRules.At(scope.Text, context.Replace.Start, context.ElementPrefix!) is not { } at)
        {
            return null;
        }

        return context.AttributeName switch
        {
            "Name" => Values(ThemeClasses()),
            "Base" => Values(ThemeClasses().Concat(OtherTypes(at))),
            var name => ThemeItemValues(at, name!),
        };
    }

    private IEnumerable<CompletionCandidate> ThemeClasses() =>
        ThemeTypeRules.Classes(scope.Metadata).Select(c => new CompletionCandidate(c.Name, CompletionItemKind.Class, null, c.Name));

    private static IEnumerable<CompletionCandidate> OtherTypes(ThemeTypeAt at) =>
        at
            .Others.Select(t => t.Name)
            .Where(name => !string.IsNullOrEmpty(name) && name != at.Type.Name)
            .Select(name => new CompletionCandidate(name!, CompletionItemKind.Reference, null, Escaped(name!)));

    private ValueCandidates? ThemeItemValues(ThemeTypeAt at, string attributeName)
    {
        if (ThemeTypeRules.FindItem(scope.Metadata, at, attributeName) is not { } item || item.Info.Type != "Object")
        {
            return null;
        }

        return Values(Keys(item.Info.HintString).Append(new CompletionCandidate("{x:Null}", CompletionItemKind.Value, null, "{x:Null}")));
    }

    // A typed space asks for nothing here: in a path it is text.
    private ValueCandidates? Paths() => !scope.SpaceTyped && Value() is { } value ? new PathCompletions(scope).Entries(value, offset) : null;

    private ValueCandidates? PropertyValues()
    {
        if (NameRules.PropertyOf(scope.Metadata, context) is { } property)
        {
            XscnValueType type = scope.Names.TypeOf(property);
            if ((type.Names ?? type.Declared?.Names) is { } names)
            {
                return Members(names);
            }

            return NonEnumValues(type, property.ClassName);
        }

        return NameRules.ThemeItemOf(scope.Metadata, context) is { } item ? NonEnumValues(XscnValueText.TypeOf(item), item.HintString) : null;
    }

    // A typed space asks for nothing here: a bool and a resource's keys are not a flags value's parts.
    private ValueCandidates? NonEnumValues(XscnValueType type, string hint)
    {
        if (scope.SpaceTyped)
        {
            return null;
        }

        if (type.VariantType == "bool")
        {
            return Values([Bool("True"), Bool("False")]);
        }

        return type.VariantType == "Object" && NameRules.HoldsResource(scope.Metadata, hint) ? Values(Keys(hint)) : null;
    }

    // The candidates over the value, or none where the value starts on an earlier line.
    private ValueCandidates? Values(IEnumerable<CompletionCandidate> candidates) =>
        Value() is { } value ? new ValueCandidates(value, candidates) : null;

    private ValueCandidates? Members(XscnEnumNames names)
    {
        if (names.Names.Length == 0)
        {
            return null;
        }

        if (names.IsFlags)
        {
            return Flags(names);
        }

        // A typed space separates a flags value's parts only: in an enum value it is text.
        return scope.SpaceTyped ? null : Values(names.Names.Select(m => Member(m, m.Name)));
    }

    private static CompletionCandidate Member(XscnEnumName member, string insert) =>
        new(member.Name, CompletionItemKind.EnumMember, member.Value.ToString(CultureInfo.InvariantCulture), insert);

    private static CompletionCandidate Bool(string label) => new(label, CompletionItemKind.Value, null, label);

    // The value's text on the cursor's line, since an edit's range is one line: a value that starts on an earlier line
    // gets none, since replacing its part on this line would leave that earlier text in place. A value that closes on a
    // later line, with its closing quote followed by whitespace, a tag's '>', "/>" or the end of the text, really spans
    // lines and gets none too; an unterminated value runs on to a later attribute's quote with its range stopping at the
    // cursor's line end.
    private TextSpan? Value()
    {
        string text = scope.Text;
        int lineStart = offset > 0 ? text.LastIndexOfAny(['\r', '\n'], offset - 1) + 1 : 0;
        if (context.Replace.Start < lineStart)
        {
            return null;
        }

        int lineEnd = text.IndexOfAny(['\r', '\n'], offset) is int newline and >= 0 ? newline : text.Length;
        if (context.Replace.End > lineEnd && SpansLines(text, context.Replace.End, text[context.Replace.Start - 1]))
        {
            return null;
        }

        int end = Math.Min(context.Replace.End, lineEnd);
        return new TextSpan(context.Replace.Start, end - context.Replace.Start);
    }

    // Whether the closing quote at `quote`, of the value's own kind, ends a value that passes the cursor's line: what
    // follows it is whitespace, a tag's '>', "/>" or the end of the text. Any other character, a lone '/' included,
    // makes the quote a later attribute's opening quote, so the value is unterminated and its range stops at the line
    // end.
    private static bool SpansLines(string text, int quote, char closing)
    {
        if (quote >= text.Length || text[quote] != closing)
        {
            return false;
        }

        if (quote + 1 == text.Length)
        {
            return true;
        }

        char next = text[quote + 1];
        if (next == '/')
        {
            return quote + 2 < text.Length && text[quote + 2] == '>';
        }

        return char.IsWhiteSpace(next) || next == '>';
    }

    // The word at the cursor is replaced when the cursor is in it or at its end, else the cursor inserts beside a part,
    // with the comma the value needs between them; the names the value holds outside the replaced text are not offered
    // again.
    private ValueCandidates? Flags(XscnEnumNames names)
    {
        if (Value() is not { } value)
        {
            return null;
        }

        TextSpan part = PartAt(value);
        if (part.Length > 0 && part.Start <= offset && offset <= part.End)
        {
            return new ValueCandidates(part, Unwritten(names, Written(value, part)).Select(m => Member(m, m.Name)));
        }

        string prefix = PartPrecedes(value) ? ", " : "";
        string suffix = SeparatorAfter(value);
        TextSpan replace = new(offset, 0);
        HashSet<string> written = Written(value, replace);
        return new ValueCandidates(replace, Unwritten(names, written).Select(n => Member(n, prefix + n.Name + suffix)));
    }

    // The names the value holds outside the replaced text, split on the commas and whitespace between them.
    private HashSet<string> Written(TextSpan value, TextSpan replace)
    {
        string text = scope.Text;
        string outside = $"{text[value.Start..replace.Start]},{text[replace.End..value.End]}";
        return [.. outside.Split(',', StringSplitOptions.RemoveEmptyEntries).SelectMany(Words)];
    }

    // A comma-free run's words, split at every character the part test calls whitespace.
    private static string[] Words(string run) => run.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    // The members the value does not hold yet; a zero-valued member is offered only while no member is written.
    private static IEnumerable<XscnEnumName> Unwritten(XscnEnumNames names, HashSet<string> written) =>
        names.Names.Where(n => !written.Contains(n.Name) && (written.Count == 0 || n.Value != 0));

    // Whether a part precedes the cursor in the value with a comma nowhere between them, since an insert after it takes
    // the comma the value needs.
    private bool PartPrecedes(TextSpan value)
    {
        if (offset <= value.Start)
        {
            return false;
        }

        string text = scope.Text;
        int comma = text.LastIndexOf(',', offset - 1, offset - value.Start);
        return text[Math.Max(comma + 1, value.Start)..offset].TrimEnd().Length > 0;
    }

    // The separator an insert at the cursor needs before a part that follows it in the value; empty when none does.
    private string SeparatorAfter(TextSpan value)
    {
        string text = scope.Text;
        if (offset >= value.End)
        {
            return "";
        }

        int comma = text.IndexOf(',', offset, value.End - offset);
        string after = text[offset..(comma >= 0 ? comma : value.End)];
        if (after.TrimStart().Length == 0)
        {
            return "";
        }

        return char.IsWhiteSpace(text[offset]) ? "," : ", ";
    }

    // The word of a value the cursor is in or at the end of: a run of characters that are neither a comma nor whitespace.
    // A cursor outside every word gets an empty span, which inserts instead of replacing.
    private TextSpan PartAt(TextSpan value)
    {
        string text = scope.Text;
        int at = Math.Clamp(offset, value.Start, value.End);

        // A cursor at a word's end belongs to that word, as a cursor on one of its characters does.
        if (!IsWordText(text, value, at) && at > value.Start && IsWordText(text, value, at - 1))
        {
            at--;
        }

        if (!IsWordText(text, value, at))
        {
            return new TextSpan(at, 0);
        }

        int start = WordStart(text, value, at);
        int end = WordEnd(text, value, at);
        return new TextSpan(start, end - start);
    }

    // The first index of the word holding `at`.
    private static int WordStart(string text, TextSpan value, int at)
    {
        int start = at;
        while (IsWordText(text, value, start - 1))
        {
            start--;
        }
        return start;
    }

    // The index after the word holding `at`.
    private static int WordEnd(string text, TextSpan value, int at)
    {
        int end = at + 1;
        while (IsWordText(text, value, end))
        {
            end++;
        }
        return end;
    }

    private static bool IsWordText(string text, TextSpan value, int index) =>
        index >= value.Start && index < value.End && text[index] != ',' && !char.IsWhiteSpace(text[index]);

    // The root's x:Resources entries whose class the hint takes, or whose class is unknown, as {Key} references; the entry
    // the cursor is in is left out, since an entry cannot refer to itself.
    private IEnumerable<CompletionCandidate> Keys(string hint)
    {
        foreach (XscnResource entry in scope.Parse.Document.Resources.Where(r => r.Span.Start >= offset || offset >= r.Span.End))
        {
            string? detail = entry.Type switch
            {
                XscnClassType known when NameRules.Takes(scope.Metadata, hint, known.Class) => known.Class.CSharpName,
                XscnUnknownType unknown => unknown.Name,
                _ => null,
            };
            if (entry.Key is { } key && detail is not null)
            {
                string label = "{" + key + "}";
                yield return new CompletionCandidate(label, CompletionItemKind.Reference, detail, Escaped(label));
            }
        }
    }

    /// <summary>A text as an attribute's value writes it: a key or a file name may hold characters an attribute escapes.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The escaped text, for either quote.</returns>
    public static string Escaped(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal)
            .Replace("\t", "&#9;", StringComparison.Ordinal)
            .Replace("\n", "&#10;", StringComparison.Ordinal)
            .Replace("\r", "&#13;", StringComparison.Ordinal);
}
