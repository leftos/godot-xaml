using System.Collections.Immutable;

namespace GodotXaml.Core.LoadPaths;

/// <summary>
/// The paths BBCode text could ask Godot's ResourceLoader for: the text after every <c>]</c> up to the next <c>[</c>,
/// and every tag value after an <c>=</c> up to a space or <c>]</c> outside quotes, unquoted as Godot unquotes it
/// (4.7.2 scene/gui/rich_text_label.cpp:5540, 5463-5497, 5590, 6239-6244; 4.8 scene/gui/rich_text_label.cpp:5691,
/// 5614-5648, 5741, 6394-6399; core/string/ustring.cpp:5609-5615 in 4.7.2, :5624-5630 in 4.8). An empty one is a path like
/// any other: Godot asks for it, as <c>res://</c>.
/// </summary>
public static class GodotBbcodePaths
{
    /// <summary>
    /// Every path a RichTextLabel's BBCode text could load, after <c>\r\n</c> is replaced with <c>\n</c>: every text
    /// following a <c>]</c> up to the next <c>[</c>, then every tag value following an <c>=</c> up to the first space
    /// or <c>]</c> outside quotes, with one enclosing pair of quotes removed.
    /// </summary>
    /// <param name="text">The BBCode text, which may be incomplete.</param>
    /// <param name="candidates">
    /// The distinct candidate paths, in the order first found, the empty one among them when nothing follows a ']' or an '=';
    /// none when the text has neither character.
    /// </param>
    /// <returns>
    /// True for every text whose candidates hold at most 16,777,216 UTF-16 units in all. False, with an empty array
    /// and the candidates built so far thrown away, for a text whose candidates would hold more; the caller must then
    /// treat the text as unsafe.
    /// </returns>
    public static bool TryCandidates(string text, out ImmutableArray<string> candidates)
    {
        // 4.7.2 scene/gui/rich_text_label.cpp:5540, 4.8 :5691: append_text normalises "\r\n" to "\n" before parsing tags.
        string normalized = (text ?? string.Empty).Replace("\r\n", "\n");
        ImmutableArray<string>.Builder found = ImmutableArray.CreateBuilder<string>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        int units = 0;
        if (!AddAfterCloseBrackets(normalized, found, seen, ref units) || !AddAfterEquals(normalized, found, seen, ref units))
        {
            candidates = [];
            return false;
        }

        candidates = found.ToImmutable();
        return true;
    }

    // 4.7.2 scene/gui/rich_text_label.cpp:6239-6244, 4.8 :6394-6399: the [img] path is the text after the tag's closing
    // ']' up to the next '[' or the end of the text.
    private static bool AddAfterCloseBrackets(string text, ImmutableArray<string>.Builder found, HashSet<string> seen, ref int units)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != ']')
            {
                continue;
            }

            int start = i + 1;
            int end = text.IndexOf('[', start);
            string candidate = end < 0 ? text[start..] : text[start..end];
            if (!Add(found, seen, candidate, ref units))
            {
                return false;
            }
        }

        return true;
    }

    // 4.7.2 scene/gui/rich_text_label.cpp:5590, 4.8 :5741 (Expr.substr(value_pos + 1).unquote()) and 4.7.2 :5463-5497,
    // 4.8 :5614-5648 (_find_unquoted): each '=' starts a value with its quote state fresh, ending at the first space
    // or ']' outside quotes or at the end.
    private static bool AddAfterEquals(string text, ImmutableArray<string>.Builder found, HashSet<string> seen, ref int units)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '=' && !Add(found, seen, Unquote(ValueAt(text, i + 1)), ref units))
            {
                return false;
            }
        }

        return true;
    }

    // One scan of the value, ending at the first ' ' or ']' outside quotes, so the work is the value's own length.
    private static string ValueAt(string text, int start)
    {
        bool inSingleQuote = false;
        bool inDoubleQuote = false;
        int end = start;
        while (end < text.Length && !EndsValue(text[end], ref inSingleQuote, ref inDoubleQuote))
        {
            end++;
        }

        return text[start..end];
    }

    // _find_unquoted (4.7.2 scene/gui/rich_text_label.cpp:5463-5497, 4.8 :5614-5648): the value ends at the first space
    // or ']' outside quotes, and both quote kinds are known, each ending only at its own kind.
    private static bool EndsValue(char c, ref bool inSingleQuote, ref bool inDoubleQuote)
    {
        if (inDoubleQuote)
        {
            inDoubleQuote = c != '"';
            return false;
        }

        if (inSingleQuote)
        {
            inSingleQuote = c != '\'';
            return false;
        }

        if (StartsQuote(c, ref inSingleQuote, ref inDoubleQuote))
        {
            return false;
        }

        return c == ' ' || c == ']';
    }

    private static bool StartsQuote(char c, ref bool inSingleQuote, ref bool inDoubleQuote)
    {
        if (c == '"')
        {
            inDoubleQuote = true;
            return true;
        }

        if (c == '\'')
        {
            inSingleQuote = true;
            return true;
        }

        return false;
    }

    // String::unquote (4.7.2 core/string/ustring.cpp:5609-5615, 4.8 :5624-5630) with String::is_quoted (4.7.2
    // :3343-3345, 4.8 :3346-3348) and is_enclosed_in (4.7.2 :3331-3333, 4.8 :3334-3336): only text that both begins
    // and ends with the same quote character loses its outer pair, and a lone quote character gives nothing.
    private static string Unquote(string text)
    {
        if (IsEnclosedIn(text, '"') || IsEnclosedIn(text, '\''))
        {
            int inner = text.Length - 2;
            return inner <= 0 ? string.Empty : text[1..^1];
        }

        return text;
    }

    private static bool IsEnclosedIn(string text, char quote) => text.Length > 0 && text[0] == quote && text[^1] == quote;

    // Adds a distinct candidate. The limit is checked after the candidate is built, so at most one text's length goes
    // past it, and the check runs before the candidate is added or counted.
    private static bool Add(ImmutableArray<string>.Builder found, HashSet<string> seen, string candidate, ref int units)
    {
        if (!seen.Add(candidate))
        {
            return true;
        }

        if (units + candidate.Length > LoadPathLimits.MaxUnits)
        {
            return false;
        }

        units += candidate.Length;
        found.Add(candidate);
        return true;
    }
}
