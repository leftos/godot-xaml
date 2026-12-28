using System.CommandLine;
using System.CommandLine.Invocation;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Cli;

/// <summary>
/// The <c>snap-colors</c> command: moves colors within rounding of a hex color onto it, or with <c>--check</c> lists those
/// it would move.
/// </summary>
internal static class SnapColorsCommand
{
    private static readonly AcceptedFiles<XscnDocumentKind> Accepted = new(
        InputFiles.XscnExtensions,
        "only .xscn and .xres files can have their colors moved."
    );

    private static readonly XscnValueType ColorType = new("Color", null);

    /// <summary>The command, its paths argument and its options.</summary>
    /// <param name="enumerate">The files directly in a folder.</param>
    /// <param name="workingDirectory">The full path of the folder a relative path, <c>--metadata</c>'s included, is resolved against.</param>
    /// <param name="versions">The Godot versions this run carries, and how it loads one's metadata.</param>
    /// <returns>The command.</returns>
    internal static Command Create(Func<string, IEnumerable<string>> enumerate, string workingDirectory, MetadataVersions versions) =>
        FormatCommand.Create(
            new RewriteCommand(
                "snap-colors",
                "Moves colors that are within rounding of a hex color onto it, once, so they are written as hex.",
                "Changes nothing; lists the colors that would move and exits 1 when there are any.",
                Accepted,
                Snap
            ),
            enumerate,
            workingDirectory,
            versions
        );

    private static int Snap(
        List<(InputFile<XscnDocumentKind> File, string Text)> read,
        MetadataChoice choice,
        bool checkOnly,
        InvocationConfiguration invocation
    )
    {
        List<ColorSnapResult> judged = [];
        foreach ((InputFile<XscnDocumentKind> file, string text) in read)
        {
            if (SnapOne(file, text, choice, invocation.Output) is not { } snapped)
            {
                continue;
            }
            if (!checkOnly && snapped.Text is { } rewritten && !InputFiles.TryWrite(file.Location, rewritten, invocation.Error))
            {
                return 2;
            }
            Report(file.Path, text, snapped.Result, invocation.Output);
            judged.Add(snapped.Result);
        }
        return Summarize(judged, read.Count - judged.Count, checkOnly, invocation.Output);
    }

    // Exit 1 when a file had an error, or under --check when a color would move.
    private static int Summarize(List<ColorSnapResult> judged, int errors, bool checkOnly, TextWriter output)
    {
        int moved = judged.Sum(result => result.Moved.Length);
        int movedFiles = judged.Count(result => !result.Moved.IsEmpty);
        int left = judged.Sum(result => result.Left.Length);
        string verb = checkOnly ? "would move" : "moved";
        output.WriteLine($"{moved} color(s) {verb} in {movedFiles} file(s), {left} left");
        return errors > 0 || (checkOnly && moved > 0) ? 1 : 0;
    }

    // The file's colors and, when one moved, its new text; null when it has an error or is refused, every problem printed.
    private static (ColorSnapResult Result, string? Text)? SnapOne(
        InputFile<XscnDocumentKind> file,
        string text,
        MetadataChoice choice,
        TextWriter output
    )
    {
        if (FormatCommand.Parsed(file, text, choice, output) is not { } parsed)
        {
            return null;
        }
        ColorSnapResult result = ColorSnap.Of(parsed.Document);
        if (result.Moved.IsEmpty)
        {
            return (result, null);
        }
        string? written = FormatCommand.Written(file.Path, result.Document, parsed.Metadata, output);
        return written is null ? null : (result, written);
    }

    private static void Report(string path, string text, ColorSnapResult result, TextWriter output)
    {
        LineMap map = new(text);
        foreach (ColorSnapEntry entry in result.Entries)
        {
            LinePosition position = map.OneBased(entry.Span.Start);
            string change = entry.New is { } color
                ? $"{TextOf(entry.Old)} -> {TextOf(color)}"
                : $"{TextOf(entry.Old)} left, no hex color is that close";
            output.WriteLine($"{path}({position.Line},{position.Column}): {entry.Property}: {change}");
        }
    }

    // The color as an attribute holds it: hex when it is exact, else its four numbers.
    private static string TextOf(GodotReal color) =>
        XscnValueText.Write(new XscnScalar(color), ColorType) switch
        {
            XscnAttributeText attribute => attribute.Text,
            XscnNeedsProp prop => prop.GodotText,
            var written => throw new InvalidOperationException($"A color was written as a {written.GetType().Name}."),
        };
}
