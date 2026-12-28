using System.CommandLine;
using System.CommandLine.Invocation;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Cli;

/// <summary>What sets apart one command that rewrites <c>.xscn</c> and <c>.xres</c> files.</summary>
/// <param name="Name">The command's name.</param>
/// <param name="Description">Its help.</param>
/// <param name="CheckDescription">The help of its <c>--check</c>.</param>
/// <param name="Accepted">The files it works on, and the refusal of any other.</param>
/// <param name="Run">Works on the files, read already.</param>
internal sealed record RewriteCommand(
    string Name,
    string Description,
    string CheckDescription,
    AcceptedFiles<XscnDocumentKind> Accepted,
    RewriteRun Run
);

/// <summary>A rewriting command's work on its files.</summary>
/// <param name="read">Each file with its text.</param>
/// <param name="choice">The metadata choice.</param>
/// <param name="checkOnly">Whether <c>--check</c> was given.</param>
/// <param name="invocation">The writers.</param>
/// <returns>The exit code.</returns>
internal delegate int RewriteRun(
    List<(InputFile<XscnDocumentKind> File, string Text)> read,
    MetadataChoice choice,
    bool checkOnly,
    InvocationConfiguration invocation
);

/// <summary>The <c>format</c> command: rewrites each file in the canonical layout, or with <c>--check</c> names each that would change.</summary>
internal static class FormatCommand
{
    private static readonly AcceptedFiles<XscnDocumentKind> Accepted = new(InputFiles.XscnExtensions, "only .xscn and .xres files can be formatted.");

    /// <summary>The command, its paths argument and its options.</summary>
    /// <param name="enumerate">The files directly in a folder.</param>
    /// <param name="workingDirectory">The full path of the folder a relative path, <c>--metadata</c>'s included, is resolved against.</param>
    /// <param name="versions">The Godot versions this run carries, and how it loads one's metadata.</param>
    /// <returns>The command.</returns>
    internal static Command Create(Func<string, IEnumerable<string>> enumerate, string workingDirectory, MetadataVersions versions) =>
        Create(
            new RewriteCommand(
                "format",
                "Rewrites .xscn and .xres files in place in the canonical layout.",
                "Changes nothing; names each file that would change, and exits 1 when any would.",
                Accepted,
                Format
            ),
            enumerate,
            workingDirectory,
            versions
        );

    /// <summary>A command that rewrites <c>.xscn</c> and <c>.xres</c> files: its paths, <c>--metadata</c> and <c>--check</c>.</summary>
    /// <param name="rewrite">What sets the command apart.</param>
    /// <param name="enumerate">The files directly in a folder.</param>
    /// <param name="workingDirectory">The full path of the folder a relative path, <c>--metadata</c>'s included, is resolved against.</param>
    /// <param name="versions">The Godot versions this run carries, and how it loads one's metadata.</param>
    /// <returns>The command.</returns>
    internal static Command Create(
        RewriteCommand rewrite,
        Func<string, IEnumerable<string>> enumerate,
        string workingDirectory,
        MetadataVersions versions
    )
    {
        Argument<string[]> paths = CheckCommand.PathsArgument("A .xscn or .xres file, or a folder searched recursively for both.");
        Option<string> metadata = CheckCommand.MetadataOption();
        Option<bool> check = new("--check") { Description = rewrite.CheckDescription };
        var command = new Command(rewrite.Name, rewrite.Description);
        command.Arguments.Add(paths);
        command.Options.Add(metadata);
        command.Options.Add(check);
        command.SetAction(parseResult =>
        {
            InvocationConfiguration invocation = parseResult.InvocationConfiguration;
            List<InputFile<XscnDocumentKind>>? files = InputFiles.Collect(
                parseResult.GetValue(paths) ?? [],
                rewrite.Accepted,
                invocation.Error,
                enumerate,
                workingDirectory
            );
            if (files is null)
            {
                return 2;
            }
            var choice = MetadataChoice.For(parseResult.GetValue(metadata), versions, workingDirectory, invocation.Error, invocation.Output);
            if (choice is null)
            {
                return 2;
            }
            List<(InputFile<XscnDocumentKind> File, string Text)>? read = InputFiles.ReadAll(files, invocation.Error);
            return read is null ? 2 : rewrite.Run(read, choice, parseResult.GetValue(check), invocation);
        });
        return command;
    }

    private static int Format(
        List<(InputFile<XscnDocumentKind> File, string Text)> read,
        MetadataChoice choice,
        bool checkOnly,
        InvocationConfiguration invocation
    )
    {
        List<FileOutcome> outcomes = [];
        foreach ((InputFile<XscnDocumentKind> file, string text) in read)
        {
            FileOutcome outcome = FormatOne(file, text, choice, checkOnly, invocation);
            if (outcome == FileOutcome.WriteFailed)
            {
                return 2;
            }
            outcomes.Add(outcome);
        }
        return Summarize(outcomes, checkOnly, invocation.Output);
    }

    // Exit 1 when a file had an error, or under --check when any would change.
    private static int Summarize(List<FileOutcome> outcomes, bool checkOnly, TextWriter output)
    {
        int changed = outcomes.Count(outcome => outcome == FileOutcome.Changed);
        string verb = checkOnly ? "would change" : "changed";
        output.WriteLine($"{changed} of {outcomes.Count} file(s) {verb}");
        bool failed = outcomes.Contains(FileOutcome.Error) || (checkOnly && changed > 0);
        return failed ? 1 : 0;
    }

    // Warnings are printed and do not stop the rewrite; an error leaves the file as it is.
    private static FileOutcome FormatOne(
        InputFile<XscnDocumentKind> file,
        string text,
        MetadataChoice choice,
        bool checkOnly,
        InvocationConfiguration invocation
    )
    {
        string? canonical = CanonicalOf(file, text, choice, invocation.Output);
        if (canonical is null)
        {
            return FileOutcome.Error;
        }
        if (string.Equals(canonical, text, StringComparison.Ordinal))
        {
            return FileOutcome.Unchanged;
        }
        if (checkOnly)
        {
            invocation.Output.WriteLine($"{file.Path}: not canonical");
            return FileOutcome.Changed;
        }
        if (!InputFiles.TryWrite(file.Location, canonical, invocation.Error))
        {
            return FileOutcome.WriteFailed;
        }
        invocation.Output.WriteLine($"formatted {file.Path}");
        return FileOutcome.Changed;
    }

    // The file's canonical text, or null when it has an error, the choice refuses to write it, or the writer refuses it;
    // every problem is printed.
    private static string? CanonicalOf(InputFile<XscnDocumentKind> file, string text, MetadataChoice choice, TextWriter output) =>
        Parsed(file, text, choice, output) is { } parsed ? Written(file.Path, parsed.Document, parsed.Metadata, output) : null;

    /// <summary>A file's document and the metadata it was read with, every problem printed.</summary>
    /// <param name="file">The file.</param>
    /// <param name="text">Its text.</param>
    /// <param name="choice">The metadata choice.</param>
    /// <param name="output">Where problems are printed.</param>
    /// <returns>The two, or null when the file has an error or the choice refuses to write it.</returns>
    internal static (XscnDocument Document, GodotMetadata Metadata)? Parsed(
        InputFile<XscnDocumentKind> file,
        string text,
        MetadataChoice choice,
        TextWriter output
    )
    {
        GodotMetadata metadata = choice.Of(file.Location, text).Metadata;
        XscnParseResult result = XscnParser.Parse(text, file.Kind, metadata);
        LineMap map = new(text);
        foreach (XscnDiagnostic diagnostic in result.Diagnostics)
        {
            output.WriteLine(CheckCommand.Format(file.Path, map, diagnostic));
        }
        return result.HasErrors || !choice.CanWrite(file.Location, text) ? null : (result.Document, metadata);
    }

    /// <summary>A document's canonical text.</summary>
    /// <param name="path">The path the output prints.</param>
    /// <param name="document">The document.</param>
    /// <param name="metadata">The metadata it is written with.</param>
    /// <param name="output">Where a refusal is printed.</param>
    /// <returns>The text, or null when the writer refuses the document.</returns>
    internal static string? Written(string path, XscnDocument document, GodotMetadata metadata, TextWriter output)
    {
        try
        {
            return XscnWriter.Write(document, metadata);
        }
        catch (Exception exception) when (WriterRefusal.Is(exception))
        {
            output.WriteLine(CheckCommand.CoreRefusal(path, exception));
            return null;
        }
    }

    private enum FileOutcome
    {
        Unchanged,
        Changed,
        Error,
        WriteFailed,
    }
}
