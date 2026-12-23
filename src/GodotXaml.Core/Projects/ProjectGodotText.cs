namespace GodotXaml.Core.Projects;

/// <summary>Reads single assignments from the text of a <c>project.godot</c> by Godot's own line and string rules.</summary>
internal static class ProjectGodotText
{
    /// <summary>Finds the value Godot keeps for one key of one section.</summary>
    /// <param name="text">The text of a <c>project.godot</c>.</param>
    /// <param name="section">The section's name, without its brackets.</param>
    /// <param name="key">The key as the file writes it under that section.</param>
    /// <returns>
    /// The text after the <c>=</c> of the section's last assignment of the key, its line's comment cut and trimmed, or null
    /// when the section never assigns it.
    /// </returns>
    internal static string? LastAssignment(string text, string section, string key)
    {
        bool inSection = false;
        bool inString = false;
        string? assignment = null;
        foreach (string rawLine in text.Split('\n'))
        {
            if (inString)
            {
                inString = Scan(rawLine, inString: true).InString;
                continue;
            }
            string line = rawLine.Trim();
            if (SectionOf(line) is { } header)
            {
                inSection = string.Equals(header, section, StringComparison.Ordinal);
            }
            else if (inSection && ValueOf(line, key) is { } value)
            {
                // The last assignment wins (project_settings.cpp:342-343), so the loop goes on to the end of the text.
                assignment = value;
            }
            inString = Scan(rawLine, inString: false).InString;
        }
        return assignment;
    }

    // The section a header line names: the text between `[` and the first `]`, trimmed, so `[application] ; note` and
    // `[ application ]` both name application (variant_parser.cpp:1758-1808). Null for a line that is no header.
    private static string? SectionOf(string line)
    {
        if (!line.StartsWith('['))
        {
            return null;
        }
        int end = line.IndexOf(']');
        return end < 0 ? null : line[1..end].Trim();
    }

    // The value a line assigns to the key: the text after `=`, cut at its `;` comment and trimmed
    // (variant_parser.cpp:497-503, :1910). Null for a line that assigns another key, a longer one whose text starts the
    // same included.
    private static string? ValueOf(string line, string key)
    {
        if (!line.StartsWith(key, StringComparison.Ordinal))
        {
            return null;
        }
        string rest = line[key.Length..].TrimStart();
        if (!rest.StartsWith('='))
        {
            return null;
        }
        string text = rest[1..];
        return text[..Scan(text, inString: false).End].Trim();
    }

    // Where a line's text ends, at its comment or its own end, and whether a quoted string is still open there, given
    // whether one was open at its start: Godot writes a String value's newlines as real ones
    // (variant_parser.cpp:2032-2034), so the lines after an unfinished quote are its text, never a header or a key. A
    // backslash escapes the next character, so `\"` stays inside the string and `\\` is an escaped backslash; a `;`
    // outside a string starts a comment (variant_parser.cpp:1910).
    private static (int End, bool InString) Scan(string line, bool inString)
    {
        for (int index = 0; index < line.Length; index++)
        {
            char character = line[index];
            if (!inString && character == ';')
            {
                return (index, false);
            }
            if (inString && character == '\\')
            {
                index++;
            }
            else if (character == '"')
            {
                inString = !inString;
            }
        }
        return (line.Length, inString);
    }
}
