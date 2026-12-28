using System.Collections.Immutable;
using System.Text;

namespace GodotXaml.Core.LoadPaths;

/// <summary>
/// Finds shader macros that grow without a useful end. Godot expands a line's macros in up to 51 passes with no bound on the
/// line's length (ShaderPreprocessor::expand_macros, servers/rendering/shader_preprocessor.cpp, the same in 4.7.2 and 4.8), so
/// a macro that writes its argument twice can double the line at each step until the memory is gone. This runs the same
/// expansion with limits.
/// </summary>
/// <remarks>
/// The defines of the texts it is given count together, since an include shares its defines with the file that includes it.
/// Conditions and <c>#undef</c> are not read, so a define in a branch Godot skips counts too. Continued lines are joined as 4.8
/// joins them, for both versions: 4.7.2 drops a character that stands alone between two continuations. One instance serves one
/// preview, whose texts share its limits.
/// </remarks>
public sealed class GodotShaderMacros
{
    private const int MaxGrowth = 65_536;
    private const long MaxWork = 16_000_000;

    // expand_macros stops after the pass that takes its count past 50.
    private const int MaxPasses = 51;

    // The code point the shader editor puts where its cursor is, which get_identifier leaves out of a name.
    private const char Cursor = '\uFFFF';

    private readonly int maxGrowth;
    private readonly long maxWork;

    // Each text read once, however many sets of texts hold it.
    private readonly Dictionary<string, Parsed> read = new(ReferenceEqualityComparer.Instance);

    private long work;

    /// <summary>Makes a finder that has expanded nothing yet.</summary>
    public GodotShaderMacros()
        : this(MaxGrowth, MaxWork) { }

    /// <summary>Makes a finder with other limits.</summary>
    /// <param name="maxGrowth">The most characters a line may grow by.</param>
    /// <param name="maxWork">The most characters the expansion may copy and search.</param>
    internal GodotShaderMacros(int maxGrowth, long maxWork)
    {
        this.maxGrowth = maxGrowth;
        this.maxWork = maxWork;
    }

    /// <summary>
    /// The first of the texts with a macro that grows past what is checked: a line that grows by more than 65,536 characters,
    /// or a line at which the expansion of all texts this instance was given has copied and searched more than 16,000,000.
    /// </summary>
    /// <param name="codes">A shader text and every text it includes at any depth, before comment stripping.</param>
    /// <returns>The text's place in the list, or null when every macro ends in time.</returns>
    public int? FindRunaway(IReadOnlyList<string> codes)
    {
        if (!codes.Any(code => code.Contains('#') && Read(code).Multiplies))
        {
            return null;
        }

        var expander = new Expander(Chosen(codes.SelectMany(code => Read(code).Defines)), this);
        for (int i = 0; i < codes.Count; i++)
        {
            if (Read(codes[i]).Lines.Any(line => expander.Expand(line) is null))
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>A line as Godot expands it with the defines of the texts.</summary>
    /// <param name="codes">The texts that hold the defines.</param>
    /// <param name="line">The line.</param>
    /// <returns>The expanded line, or null when it grows past the limits.</returns>
    internal static string? Expand(IReadOnlyList<string> codes, string line)
    {
        var macros = new GodotShaderMacros();
        return new Expander(Chosen(codes.SelectMany(code => macros.Read(code).Defines)), macros).Expand(line);
    }

    private Parsed Read(string code)
    {
        if (!read.TryGetValue(code, out Parsed? parsed))
        {
            parsed = new Reader(code).Read();
            read.Add(code, parsed);
        }

        return parsed;
    }

    private bool IsSpent => work > maxWork;

    private bool TrySpend(long characters)
    {
        work += characters;
        return !IsSpent;
    }

    // What the preprocessor makes of a text: its defines and the lines it expands macros in.
    private sealed record Parsed(List<Define> Defines, List<string> Lines)
    {
        internal bool Multiplies { get; } = Defines.Any(CanMultiply);
    }

    // A #define, its parameters empty for one that takes none.
    private sealed record Define(string Name, ImmutableArray<string> Parameters, string Body)
    {
        // How many times the body writes a parameter it has written before.
        internal int Repeats { get; } = RepeatsOf(Parameters, Body);

        private static int RepeatsOf(ImmutableArray<string> parameters, string body)
        {
            HashSet<string> names = new(parameters, StringComparer.Ordinal);
            string[] uses = names.Count == 0 ? [] : [.. Words(body).Where(names.Contains)];
            return uses.Length - uses.Distinct(StringComparer.Ordinal).Count();
        }
    }

    // Whether the define can make a line grow by more than its own body at a time: it writes a parameter twice, it can build
    // a name, or an argument that names a later parameter is itself replaced as that one is filled in.
    private static bool CanMultiply(Define define) =>
        define.Repeats > 0 || define.Parameters.Length > 1 || define.Body.Contains("##", StringComparison.Ordinal);

    private static Dictionary<string, Define> Chosen(IEnumerable<Define> defines) =>
        defines
            .GroupBy(define => define.Name, StringComparer.Ordinal)
            .ToDictionary(same => same.Key, same => Joined([.. same]), StringComparer.Ordinal);

    // One define for all of a name, since which one Godot uses hangs on conditions that are not read: with the same parameters,
    // every body once, so the line grows by each. Godot replaces the first use of a name in a line, so the body that repeats
    // its parameters most stands first. With other parameters, that body alone.
    private static Define Joined(Define[] same)
    {
        Define[] ordered = [.. same.OrderByDescending(define => define.Repeats).ThenByDescending(define => define.Body.Length)];
        Define first = ordered[0];
        return ordered.All(define => define.Parameters.SequenceEqual(first.Parameters, StringComparer.Ordinal))
            ? first with
            {
                Body = string.Join(' ', ordered.Select(define => define.Body).Distinct(StringComparer.Ordinal)),
            }
            : first;
    }

    private static IEnumerable<string> Words(string text)
    {
        for (int start = NextWord(text, 0, out int end); start >= 0; start = NextWord(text, end, out end))
        {
            yield return text[start..end];
        }
    }

    // The start and the end of the first whole word at or after a place no word runs over, -1 with none. find_match accepts a
    // name only where it is a whole word, so a name is found where a word equals it.
    private static int NextWord(string text, int from, out int end)
    {
        int start = from;
        while (start < text.Length && !IsWordCharacter(text[start]))
        {
            start++;
        }

        end = start;
        while (end < text.Length && IsWordCharacter(text[end]))
        {
            end++;
        }

        return start < text.Length ? start : -1;
    }

    // ShaderPreprocessor::is_char_word.
    private static bool IsWordCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    // String::strip_edges, which takes off every character up to the space.
    private static string StripEdges(string text)
    {
        int start = 0;
        int end = text.Length;
        while (start < end && text[start] <= ' ')
        {
            start++;
        }

        while (end > start && text[end - 1] <= ' ')
        {
            end--;
        }

        return text[start..end];
    }

    // Reads one text: its defines, and each line macros are expanded in, a define's body and a condition among them. A
    // directive starts a line, after nothing but spaces and tabs.
    private sealed class Reader(string source)
    {
        private readonly string code = GodotShaderIncludes.WithoutComments(source);
        private readonly List<Define> defines = [];
        private readonly List<string> lines = [];
        private int index;

        internal Parsed Read()
        {
            while (index < code.Length)
            {
                int start = index;
                SkipSpaces();
                if (Peek() == '#')
                {
                    index++;
                    Directive();
                }
                else
                {
                    lines.Add(code[start..LineEnd()]);
                }

                // A directive that ended with its line has read the newline.
                if (index == start || code[index - 1] != '\n')
                {
                    index = LineEnd() + 1;
                }
            }

            return new Parsed(defines, lines);
        }

        private int LineEnd()
        {
            int end = code.IndexOf('\n', index);
            return end < 0 ? code.Length : end;
        }

        private void Directive()
        {
            switch (Identifier(started: true))
            {
                case "define":
                    ReadDefine();
                    break;
                case "if" or "elif":
                    lines.Add(Rest());
                    break;
            }
        }

        // ShaderPreprocessor::process_define; one Godot refuses defines nothing.
        private void ReadDefine()
        {
            string name = Identifier(started: false);
            List<string> parameters = [];
            if (name.Length == 0 || !TryParameters(parameters))
            {
                return;
            }

            string body = Rest();
            if (!body.StartsWith("##", StringComparison.Ordinal) && !body.EndsWith("##", StringComparison.Ordinal))
            {
                defines.Add(new Define(name, [.. parameters], body));
                lines.Add(body);
            }
        }

        private bool TryParameters(List<string> parameters)
        {
            if (Peek() != '(')
            {
                return true;
            }

            char next;
            do
            {
                index++;
                string parameter = Identifier(started: false);
                if (parameter.Length == 0)
                {
                    return false;
                }

                parameters.Add(parameter);
                SkipSpaces();
                next = Peek();
            } while (next == ',');

            index += next == ')' ? 1 : 0;
            return next == ')';
        }

        // Tokenizer::get_identifier: the text up to a space or a separator, empty when it is no identifier.
        private string Identifier(bool started)
        {
            StringBuilder text = new();
            for (; index < code.Length; index++)
            {
                char c = code[index];
                if (IsContinuation())
                {
                    index++;
                    continue;
                }

                if (IsSeparator(c) || (started && IsSpace(c)))
                {
                    break;
                }

                started |= !IsSpace(c);
                if (started && c != Cursor)
                {
                    text.Append(c);
                }
            }

            return IdentifierOf(text.ToString());
        }

        private static bool IsSeparator(char c) => c is '\n' or '(' or ')' or ',' or ';';

        // is_whitespace (core/string/char_utils.h), which has one character more than .NET's.
        private static bool IsSpace(char c) => char.IsWhiteSpace(c) || c == '\u200b';

        // The text when String::is_valid_ascii_identifier says yes, else empty.
        private static string IdentifierOf(string text) => text.Length > 0 && !char.IsAsciiDigit(text[0]) && text.All(IsWordCharacter) ? text : "";

        // The rest of the line and of those that continue it, with the newline read.
        private string Rest()
        {
            StringBuilder text = new();
            while (index < code.Length && code[index] != '\n')
            {
                if (IsContinuation())
                {
                    index += 2;
                }
                else
                {
                    text.Append(code[index++]);
                }
            }

            index = Math.Min(index + 1, code.Length);
            return StripEdges(text.ToString());
        }

        private bool IsContinuation() => code[index] == '\\' && index + 1 < code.Length && code[index + 1] == '\n';

        private void SkipSpaces()
        {
            while (Peek() is ' ' or '\t')
            {
                index++;
            }
        }

        private char Peek() => index < code.Length ? code[index] : '\0';
    }

    // Expands lines as ShaderPreprocessor::expand_macros does. Every text it makes or searches for the next name counts as work,
    // and one more for each, so that empty lines count.
    private sealed class Expander(Dictionary<string, Define> defines, GodotShaderMacros owner)
    {
        // The line expanded, or null past a limit. Each pass goes through the names in the order of their code points and
        // replaces the first use of each.
        internal string? Expand(string line)
        {
            string text = line;
            long longest = (long)line.Length + owner.maxGrowth;
            bool expanded = true;
            for (int pass = 0; expanded && pass < MaxPasses; pass++)
            {
                expanded = false;
                string? name = null;
                while (owner.TrySpend(text.Length + 1) && (name = NextName(text, name)) is not null)
                {
                    if (!TryReplace(text, defines[name], longest, out string? replaced))
                    {
                        return null;
                    }

                    expanded |= replaced is not null;
                    text = replaced ?? text;
                }

                if (owner.IsSpent)
                {
                    return null;
                }
            }

            return text;
        }

        // The first name after the given one that the text uses, so names it does not use cost nothing.
        private string? NextName(string text, string? after)
        {
            string? next = null;
            foreach (string word in Words(text))
            {
                if (
                    (after is null || string.CompareOrdinal(word, after) > 0)
                    && (next is null || string.CompareOrdinal(word, next) < 0)
                    && defines.ContainsKey(word)
                )
                {
                    next = word;
                }
            }

            return next;
        }

        // ShaderPreprocessor::expand_macros_once: false past a limit, and a null text when Godot refuses the use as it stands.
        private bool TryReplace(string text, Define define, long longest, out string? replaced)
        {
            replaced = null;
            int start = IndexOfWord(text, define.Name);
            int end = start + define.Name.Length;
            List<string> arguments = [];
            if (define.Parameters.Length > 0 && (!TryArguments(text, ref end, arguments) || arguments.Count != define.Parameters.Length))
            {
                return true;
            }

            string? body = Filled(define, arguments, longest);
            if (body is null || !TryConcatenate(ref body))
            {
                return false;
            }

            replaced = $"{text.AsSpan(0, start)} {body} {text.AsSpan(end)}";
            return replaced.Length <= longest && owner.TrySpend(replaced.Length);
        }

        private static int IndexOfWord(string text, string name)
        {
            int start = NextWord(text, 0, out int end);
            while (!text.AsSpan(start, end - start).SequenceEqual(name))
            {
                start = NextWord(text, end, out end);
            }

            return start;
        }

        // The arguments after a name that ends at the place, which then moves past the last one's end. Godot looks for the first
        // bracket anywhere after the name, and takes the arguments before a missing last bracket.
        private static bool TryArguments(string text, ref int end, List<string> arguments)
        {
            int open = 0;
            int start = end;
            int stop = -1;
            for (int i = end; i < text.Length; i++)
            {
                char c = text[i];
                open += DepthOf(c);
                if (c == '(' && open == 1)
                {
                    start = i + 1;
                }
                else if (EndsArgument(c, open))
                {
                    stop = i;
                    string argument = StripEdges(text[start..stop]);
                    if (argument.Length == 0)
                    {
                        return false;
                    }

                    arguments.Add(argument);
                    start = stop + 1;
                    if (c == ')')
                    {
                        break;
                    }
                }
            }

            end = stop + 1;
            return true;
        }

        private static int DepthOf(char c) =>
            c switch
            {
                '(' => 1,
                ')' => -1,
                _ => 0,
            };

        private static bool EndsArgument(char c, int open) => (c == ')' && open == 0) || (c == ',' && open == 1);

        // The body with each parameter in turn replaced by its argument, in the arguments put in before it too; null past a
        // limit.
        private string? Filled(Define define, List<string> arguments, long longest)
        {
            string body = define.Body;
            for (int i = 0; i < arguments.Count; i++)
            {
                StringBuilder filled = new();
                int copied = 0;
                for (int start = NextWord(body, 0, out int end); start >= 0; start = NextWord(body, end, out end))
                {
                    if (!body.AsSpan(start, end - start).SequenceEqual(define.Parameters[i]))
                    {
                        continue;
                    }

                    filled.Append(body, copied, start - copied).Append(arguments[i]);
                    copied = end;
                    if (filled.Length > longest)
                    {
                        return null;
                    }
                }

                body = filled.Append(body, copied, body.Length - copied).ToString();
                if (!owner.TrySpend(body.Length))
                {
                    return null;
                }
            }

            return body;
        }

        // ShaderPreprocessor::concatenate_macro_body: each ## goes with the spaces round it, and a run of more # stays.
        private bool TryConcatenate(ref string body)
        {
            int start = body.IndexOf("##", StringComparison.Ordinal);
            while (start >= 0)
            {
                int end = RunEnd(body, start + 2, "#");
                if (end > start + 2)
                {
                    start = body.IndexOf("##", end, StringComparison.Ordinal);
                    continue;
                }

                end = RunEnd(body, end, " \t");

                while (start > 0 && body[start - 1] is (' ' or '\t'))
                {
                    start--;
                }

                body = string.Concat(body.AsSpan(0, start), body.AsSpan(end));
                if (!owner.TrySpend(body.Length))
                {
                    return false;
                }

                start = body.IndexOf("##", start, StringComparison.Ordinal);
            }

            return true;
        }

        // Where a run of the characters that starts at the place ends.
        private static int RunEnd(string text, int start, string characters)
        {
            while (start < text.Length && characters.Contains(text[start]))
            {
                start++;
            }

            return start;
        }
    }
}
