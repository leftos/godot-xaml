using System.Collections.Immutable;
using System.Text;

namespace GodotXaml.Core.LoadPaths;

/// <summary>
/// The paths shader code could ask Godot's ResourceLoader for: the text the preprocessor's tokenizer reads after each
/// double quote left by comment stripping, in 4.7.2 and in 4.8 (servers/rendering/shader_preprocessor.cpp:84-129,
/// 84-125, 238-315, 234-311). The text is read as code points, as Godot's char32_t strings hold it, from before
/// comment stripping.
/// </summary>
public static class GodotShaderIncludes
{
    /// <summary>
    /// Every path this shader code string could load: for every double quote left after comment stripping, the text
    /// the tokenizer reads from the character after it up to the closing quote or the terminator, under 4.7.2 and
    /// under 4.8, each candidate keeping the characters as Godot has them before simplifying the path. It lists only
    /// this text's paths: the text of an included file is for the caller to list in turn.
    /// </summary>
    /// <param name="code">The shader code, which may be incomplete.</param>
    /// <param name="candidates">
    /// The distinct candidate paths, in the order first found; empty when the code quotes no path.
    /// </param>
    /// <returns>
    /// True for every text whose tokenizer runs read at most 16,777,216 code points in all. False, with an empty array
    /// once the runs read more; the caller must then treat the code as unsafe.
    /// </returns>
    public static bool TryCandidates(string code, out ImmutableArray<string> candidates)
    {
        int[] stripped = CommentRemover.Strip(ToCodePoints(code ?? string.Empty));
        int[] terminated = [.. stripped, 0];
        ReadBudget budget = new();
        ImmutableArray<string>.Builder found = ImmutableArray.CreateBuilder<string>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (int i = 0; i < stripped.Length; i++)
        {
            if (stripped[i] != '"')
            {
                continue;
            }

            if (!Tokenizer.TryReadAfterQuote472(terminated, i + 1, budget, out string? candidate472))
            {
                candidates = [];
                return false;
            }

            if (!Tokenizer.TryReadAfterQuote480(terminated, i + 1, budget, out string? candidate480))
            {
                candidates = [];
                return false;
            }

            Add(found, seen, candidate472);
            Add(found, seen, candidate480);
        }

        candidates = found.ToImmutable();
        return true;
    }

    /// <summary>The code as the preprocessor reads it, its comments taken out and the newlines in them kept.</summary>
    /// <param name="code">The shader code.</param>
    /// <returns>The code without comments.</returns>
    internal static string WithoutComments(string code)
    {
        // The comment marks are single units, so UTF-16 units give the same text as code points.
        int[] stripped = CommentRemover.Strip([.. code.Select(c => (int)c)]);
        return string.Create(
            stripped.Length,
            stripped,
            (text, units) =>
            {
                for (int i = 0; i < text.Length; i++)
                {
                    text[i] = (char)units[i];
                }
            }
        );
    }

    // Godot's strings hold one char32_t per character from the start: a surrogate pair is one code point, and a lone
    // surrogate counts as the one unit it is and is kept as it is.
    private static int[] ToCodePoints(string text)
    {
        List<int> codePoints = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                codePoints.Add(char.ConvertToUtf32(c, text[i + 1]));
                i++;
            }
            else
            {
                codePoints.Add(c);
            }
        }

        return [.. codePoints];
    }

    private static void Add(ImmutableArray<string>.Builder found, HashSet<string> seen, string? candidate)
    {
        if (!string.IsNullOrEmpty(candidate) && seen.Add(candidate))
        {
            found.Add(candidate);
        }
    }

    // Counts the code points the tokenizer runs read, both versions added up, and reports when they pass the limit.
    private sealed class ReadBudget
    {
        private int used;

        public bool TryRead()
        {
            used++;
            return used <= LoadPathLimits.MaxUnits;
        }
    }

    // shader_preprocessor.cpp:238-315 (4.7.2), 234-311 (4.8): CommentRemover::peek, advance and strip over code points.
    // The line counter and add_generated are not ported, and CURSOR is an ordinary character here.
    private sealed class CommentRemover
    {
        private readonly int[] code;
        private readonly List<int> stripped = new();
        private int index;
        private int stringsOpen;

        private CommentRemover(int[] code) => this.code = code;

        public static int[] Strip(int[] code)
        {
            CommentRemover remover = new(code);
            remover.Run();
            return [.. remover.stripped];
        }

        private void Run()
        {
            while (index < code.Length)
            {
                int c = code[index++];
                if (c == '"')
                {
                    stringsOpen = stringsOpen <= 0 ? stringsOpen + 1 : stringsOpen - 1;
                    stripped.Add(c);
                }
                else if (c == '/' && stringsOpen == 0)
                {
                    Slash();
                }
                else if (c == '*' && stringsOpen == 0)
                {
                    Star();
                }
                else
                {
                    stripped.Add(c);
                }
            }
        }

        private void Slash()
        {
            int p = Peek();
            if (p == '/')
            {
                Advance('\n');
            }
            else if (p == '*')
            {
                index++;
                BlockComment();
            }
            else
            {
                stripped.Add('/');
            }
        }

        private void BlockComment()
        {
            while (Advance('*'))
            {
                if (Peek() == '/')
                {
                    index++;
                    break;
                }
            }
        }

        private void Star()
        {
            if (Peek() != '/')
            {
                stripped.Add('*');
            }
        }

        // CommentRemover::advance: consumes through p_what, keeping each newline it passes.
        private bool Advance(char pWhat)
        {
            while (index < code.Length)
            {
                int c = code[index++];
                if (c == '\n')
                {
                    stripped.Add('\n');
                }

                if (c == pWhat)
                {
                    return true;
                }
            }

            return false;
        }

        // CommentRemover::peek.
        private int Peek() => index < code.Length ? code[index] : 0;
    }

    // shader_preprocessor.cpp:84-129 (4.7.2), 84-125 (4.8): Tokenizer::consume_line_continuations and advance, over code
    // points, each code point read counted against the read budget. The candidate is the token run without its last
    // character, the closing quote or the appended terminator; a run the end cuts off gives none.
    private static class Tokenizer
    {
        // 4.7.2 shader_preprocessor.cpp:108-129: Tokenizer::advance; consume_line_continuations at :84-106.
        public static bool TryReadAfterQuote472(int[] code, int start, ReadBudget budget, out string? candidate)
        {
            candidate = null;
            List<int> tokens = new();
            int index = start;
            while (index < code.Length)
            {
                int c = code[index++];
                if (!budget.TryRead())
                {
                    return false;
                }

                if (c == '\\')
                {
                    if (!TryConsumeLineContinuations472(code, ref index, -1, budget, out int skips))
                    {
                        return false;
                    }

                    if (skips > 0)
                    {
                        continue;
                    }
                }

                tokens.Add(c);
                if (c == '"' || c == 0)
                {
                    candidate = ToUtf16(tokens, tokens.Count - 1);
                    return true;
                }
            }

            return true;
        }

        // 4.7.2 shader_preprocessor.cpp:84-106: after a continuation index is set two past the backslash and the loop
        // then steps i once more, so of two continuations one code point apart the code point between them is dropped.
        private static bool TryConsumeLineContinuations472(int[] code, ref int index, int pOffset, ReadBudget budget, out int skips)
        {
            skips = 0;
            for (int i = index + pOffset; i < code.Length; i++)
            {
                int c = code[i];
                if (!budget.TryRead())
                {
                    return false;
                }

                if (c == '\\')
                {
                    if (EndsWithContinuation(code, i))
                    {
                        skips++;
                        i = i + 2;
                        index = i;
                    }
                    else
                    {
                        break;
                    }
                }
                else if (!IsWhitespace(c))
                {
                    break;
                }
            }

            return true;
        }

        // 4.8 shader_preprocessor.cpp:104-125: Tokenizer::advance; consume_line_continuations at :84-102.
        public static bool TryReadAfterQuote480(int[] code, int start, ReadBudget budget, out string? candidate)
        {
            candidate = null;
            List<int> tokens = new();
            int index = start;
            while (index < code.Length)
            {
                int c = code[index];
                if (!budget.TryRead())
                {
                    return false;
                }

                if (c == '\\')
                {
                    if (!TryConsumeLineContinuations480(code, ref index, budget, out int skips))
                    {
                        return false;
                    }

                    if (skips > 0)
                    {
                        continue;
                    }
                }

                index++;
                tokens.Add(c);
                if (c == '"' || c == 0)
                {
                    candidate = ToUtf16(tokens, tokens.Count - 1);
                    return true;
                }
            }

            return true;
        }

        // 4.8 shader_preprocessor.cpp:84-102: the rewritten continuation step, which keeps every code point between
        // two continuations.
        private static bool TryConsumeLineContinuations480(int[] code, ref int index, ReadBudget budget, out int skips)
        {
            skips = 0;
            for (; index < code.Length; index++)
            {
                int c = code[index];
                if (!budget.TryRead())
                {
                    return false;
                }

                if (c != '\\')
                {
                    break;
                }

                if (EndsWithContinuation(code, index))
                {
                    skips++;
                    index++;
                }
                else
                {
                    break;
                }
            }

            return true;
        }

        private static bool EndsWithContinuation(int[] code, int backslash) => backslash + 1 < code.Length && code[backslash + 1] == '\n';

        // The code points back as UTF-16 text: a code point beyond the BMP as its surrogate pair, and a lone surrogate
        // as the unit it is.
        private static string ToUtf16(List<int> codePoints, int count)
        {
            StringBuilder text = new();
            for (int i = 0; i < count; i++)
            {
                int c = codePoints[i];
                if (c > 0xFFFF)
                {
                    text.Append(char.ConvertFromUtf32(c));
                }
                else
                {
                    text.Append((char)c);
                }
            }

            return text.ToString();
        }

        // core/string/char_utils.h:135-137, reached through core/string/ustring.h:33: the engine's is_whitespace over
        // the code points the tokenizer reads.
        private static bool IsWhitespace(int c) => IsSimpleWhitespace(c) || IsWideWhitespace(c) || IsRangeWhitespace(c);

        private static bool IsSimpleWhitespace(int c) =>
            c == ' ' || c == '\u00a0' || c == '\u1680' || c == '\u2028' || c == '\u2029' || c == '\u0085';

        private static bool IsWideWhitespace(int c) => (c >= '\u2000' && c <= '\u200b') || c == '\u202f' || c == '\u205f' || c == '\u3000';

        private static bool IsRangeWhitespace(int c) => c >= '\u0009' && c <= '\u000d';
    }
}
