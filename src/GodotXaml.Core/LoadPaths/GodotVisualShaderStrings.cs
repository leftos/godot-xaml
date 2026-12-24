using System.Buffers;
using System.Collections.Immutable;

namespace GodotXaml.Core.LoadPaths;

/// <summary>
/// The strings a VisualShader turns into shader code: port and parameter names, enum names, and expression code.
/// Godot joins the strings of a shader, then replaces names, then strips comments, so a comment in one string can be
/// closed or opened by another and hides nothing for certain; each string is judged as written and what cannot be
/// answered for certain is unsafe.
/// </summary>
public static class GodotVisualShaderStrings
{
    private const string IncludePrefix = "#include \"";
    private static readonly SearchValues<char> EnumNameForbidden = SearchValues.Create("\"\\#*\n\r");

    /// <summary>True when text is an ASCII identifier: <c>[A-Za-z_][A-Za-z0-9_]*</c>.</summary>
    /// <param name="text">The name, which may be incomplete.</param>
    /// <returns>True when every character is an ASCII letter, digit or underscore and the first is not a digit.</returns>
    public static bool IsName(string text)
    {
        string name = text ?? string.Empty;
        if (name.Length == 0 || !IsNameStart(name[0]))
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            if (!IsNamePart(name[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True when text is an enum name: the empty string or one with no double quote, backslash, <c>#</c>, <c>*</c> or
    /// newline. Godot writes the double quotes round an enum name itself, and in 4.8 a comment opened in a group's
    /// global expression can close at a <c>*/</c> inside the name and swallow the opening quote.
    /// </summary>
    /// <param name="text">The name, which may be incomplete.</param>
    /// <returns>True when the name holds no character that could leave its place in the generated code.</returns>
    public static bool IsEnumName(string text) => (text ?? string.Empty).AsSpan().IndexOfAny(EnumNameForbidden) < 0;

    /// <summary>True when text is a plain string: one holding no double quote.</summary>
    /// <param name="text">The string, which may be incomplete.</param>
    /// <returns>True when the string holds no double quote.</returns>
    public static bool IsPlain(string text) => (text ?? string.Empty).IndexOf('"') < 0;

    /// <summary>
    /// True when text is a list of ports as Godot writes one: <c>id,type,name</c> items each ended by <c>;</c>, the id and
    /// the type decimal numbers and the name an ASCII identifier (<see cref="IsName"/>). The empty string is a list of no
    /// port.
    /// </summary>
    /// <param name="text">The list, which may be incomplete.</param>
    /// <returns>True when every item has that form.</returns>
    public static bool IsPortList(string text)
    {
        string list = text ?? string.Empty;
        return list.Length == 0 || (list[^1] == ';' && Array.TrueForAll(list[..^1].Split(';'), IsPort));
    }

    /// <summary>
    /// True when a VisualShaderNodeGlobalExpression's code can be answered for: it has no ports, and every line
    /// holding a double quote is spaces or tabs, then <c>#include "</c>, then a path with no backslash, <c>#</c>,
    /// <c>*</c> or NUL, then <c>"</c>, then anything without a double quote. Comments are not stripped, since Godot
    /// joins the strings of a shader, then replaces names, then strips comments, so a comment in one string can be
    /// closed or opened by another and hides nothing for certain.
    /// </summary>
    /// <param name="code">The expression code, which may be incomplete.</param>
    /// <param name="hasPorts">
    /// True when the node has an input or output port, connected or not. Godot writes a connected node's text a second
    /// time with its port names replaced, inside paths too (<c>VisualShaderNodeExpression::generate_code</c>), so no
    /// text can be answered for.
    /// </param>
    /// <param name="includes">The distinct include paths in the order first found; empty when the code is refused.</param>
    /// <returns>True when the code can be answered for, false when it must be treated as unsafe.</returns>
    public static bool TryGlobalExpression(string code, bool hasPorts, out ImmutableArray<string> includes)
    {
        includes = [];
        if (hasPorts)
        {
            return false;
        }

        return TryCollectIncludes(code ?? string.Empty, out includes);
    }

    private static bool IsPort(string item) => item.Split(',') is [var id, var type, var name] && IsNumber(id) && IsNumber(type) && IsName(name);

    private static bool IsNumber(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    // Every line holding a double quote must be an include line. A line with none needs no check: an #include with no
    // quote takes the next quoted text of the joined code, which is a listed path or an enum list Godot refuses.
    // Nothing is stripped: an open comment or a trailing '/' can only hide an include line, and every such line is
    // listed.
    private static bool TryCollectIncludes(string code, out ImmutableArray<string> includes)
    {
        includes = [];
        ImmutableArray<string>.Builder found = ImmutableArray.CreateBuilder<string>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string line in code.Split('\n'))
        {
            if (line.IndexOf('"') < 0)
            {
                continue;
            }

            if (!TryParseIncludeLine(line, out string path))
            {
                return false;
            }

            if (seen.Add(path))
            {
                found.Add(path);
            }
        }

        includes = found.ToImmutable();
        return true;
    }

    private static bool TryParseIncludeLine(string line, out string path)
    {
        path = string.Empty;
        ReadOnlySpan<char> rest = line.AsSpan(SkipBlanks(line));
        if (!rest.StartsWith(IncludePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        rest = rest[IncludePrefix.Length..];
        int close = rest.IndexOf('"');
        if (close <= 0)
        {
            return false;
        }

        ReadOnlySpan<char> pathText = rest[..close];
        if (pathText.IndexOfAny("\\#*\0") >= 0 || rest[(close + 1)..].IndexOf('"') >= 0)
        {
            return false;
        }

        path = pathText.ToString();
        return true;
    }

    private static int SkipBlanks(string text)
    {
        int index = 0;
        while (index < text.Length && IsBlank(text[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsBlank(char c) => c == ' ' || c == '\t';

    private static bool IsNameStart(char c) => c == '_' || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsNamePart(char c) => IsNameStart(c) || (c >= '0' && c <= '9');
}
