using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Cli;

/// <summary>A path in the two forms a run needs: as the output prints it, and as the disk is asked for it.</summary>
/// <param name="Printed">The path the output prints: as typed, or derived from a typed one.</param>
/// <param name="Full">The full path, which every disk access and every comparison of two files uses.</param>
internal sealed record FilePath(string Printed, string Full)
{
    /// <summary>A path the output prints in full.</summary>
    /// <param name="full">The full path.</param>
    /// <returns>The path.</returns>
    internal static FilePath OfFull(string full) => new(full, full);

    /// <summary>A typed path, resolved against the run's working directory and printed as typed.</summary>
    /// <param name="path">The path as typed.</param>
    /// <param name="workingDirectory">The full path a relative one is resolved against.</param>
    /// <returns>The path.</returns>
    /// <exception cref="ArgumentException">The path is empty.</exception>
    internal static FilePath Resolve(string path, string workingDirectory) =>
        // The two-argument GetFullPath answers the working directory itself for an empty path.
        IsEmpty(path)
            ? throw new ArgumentException("The path is empty.", nameof(path))
            : new FilePath(path, Path.GetFullPath(path, workingDirectory));

    /// <summary>A typed project root as a full path with no trailing separator.</summary>
    /// <param name="path">The path as typed.</param>
    /// <param name="workingDirectory">The full path a relative one is resolved against.</param>
    /// <returns>The root's full path.</returns>
    internal static string ResolveRoot(string path, string workingDirectory) =>
        Path.TrimEndingDirectorySeparator(Resolve(path, workingDirectory).Full);

    /// <summary>Whether a typed path names nothing: no text, or on Windows only spaces.</summary>
    /// <param name="path">The path as typed.</param>
    /// <returns>Whether it is empty.</returns>
    internal static bool IsEmpty(string path) => (OperatingSystem.IsWindows() ? path.Trim(' ') : path).Length == 0;

    /// <summary>An entry directly in this folder, printed under the folder as this path prints it.</summary>
    /// <param name="full">The entry's full path.</param>
    /// <returns>The entry's path.</returns>
    internal FilePath Child(string full)
    {
        string name = Path.GetFileName(full);
        // "X:" is the drive's current folder and "X:\" its root, so a separator would name another file.
        bool isBareDrive = OperatingSystem.IsWindows() && Printed.EndsWith(':');
        return new FilePath(isBareDrive ? Printed + name : Path.Join(Printed, name), full);
    }

    /// <summary>The path with another extension.</summary>
    /// <param name="extension">The extension, with its leading dot.</param>
    /// <returns>The path.</returns>
    internal FilePath WithExtension(string extension) => new(Path.ChangeExtension(Printed, extension), Path.ChangeExtension(Full, extension));

    /// <summary>The path with a text added at its end.</summary>
    /// <param name="suffix">The text.</param>
    /// <returns>The path.</returns>
    internal FilePath WithSuffix(string suffix) => new(Printed + suffix, Full + suffix);
}

/// <summary>A file a command works on: where it is, and what its extension tells the command.</summary>
/// <typeparam name="T">What the command reads from the extension.</typeparam>
/// <param name="Location">The given path, or the path the enumeration found under it.</param>
/// <param name="Kind">What the extension maps to.</param>
internal sealed record InputFile<T>(FilePath Location, T Kind)
{
    /// <summary>The path the output prints.</summary>
    internal string Path => Location.Printed;

    /// <summary>The full path, which disk access and identity use.</summary>
    internal string FullPath => Location.Full;
}

/// <summary>The extensions a command accepts, matched case-insensitively, and the refusal printed for any other file.</summary>
/// <typeparam name="T">What each extension maps to.</typeparam>
internal sealed class AcceptedFiles<T>
    where T : notnull
{
    private readonly FrozenDictionary<string, T> byExtension;

    /// <summary>Creates the set.</summary>
    /// <param name="extensions">Each accepted extension, with its leading dot, and what it maps to.</param>
    /// <param name="refusal">The text after <c>{path}: </c> for a file given by name with another extension.</param>
    internal AcceptedFiles(IEnumerable<KeyValuePair<string, T>> extensions, string refusal)
    {
        byExtension = extensions.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        Refusal = refusal;
    }

    /// <summary>The text after <c>{path}: </c> for a file given by name with another extension.</summary>
    internal string Refusal { get; }

    /// <summary>What a path's extension maps to.</summary>
    /// <param name="path">The path.</param>
    /// <param name="kind">What it maps to, when accepted.</param>
    /// <returns>Whether the extension is accepted.</returns>
    internal bool TryGetKind(string path, [MaybeNullWhen(false)] out T kind) => byExtension.TryGetValue(Path.GetExtension(path), out kind);
}

/// <summary>Turns a command's paths into the files it works on: files as given, folders searched recursively.</summary>
internal static class InputFiles
{
    /// <summary>The <c>.xscn</c> and <c>.xres</c> extensions and the kind of document each holds.</summary>
    internal static readonly KeyValuePair<string, XscnDocumentKind>[] XscnExtensions =
    [
        new(".xscn", XscnDocumentKind.Scene),
        new(".xres", XscnDocumentKind.Resource),
    ];

    /// <summary>Collects the files of every given path, in command-line order, each file once.</summary>
    /// <typeparam name="T">What each accepted extension maps to.</typeparam>
    /// <param name="givenPaths">The paths as written on the command line.</param>
    /// <param name="accepted">The extensions the command works on.</param>
    /// <param name="error">Where a path that cannot be used is reported.</param>
    /// <param name="enumerate">The files directly in a folder.</param>
    /// <param name="workingDirectory">The full path of the folder a relative path is resolved against.</param>
    /// <returns>Every file to work on, or null when a path cannot be used.</returns>
    internal static List<InputFile<T>>? Collect<T>(
        string[] givenPaths,
        AcceptedFiles<T> accepted,
        TextWriter error,
        Func<string, IEnumerable<string>> enumerate,
        string workingDirectory
    )
        where T : notnull
    {
        var search = new Search<T>(accepted, error, enumerate, workingDirectory);
        List<InputFile<T>> files = [];
        foreach (string given in givenPaths)
        {
            if (!Add(given, search, files))
            {
                return null;
            }
        }
        return Distinct(files);
    }

    /// <summary>Reads every file's text before any of them is worked on, so a failure part way through leaves no half-done run.</summary>
    /// <typeparam name="T">What each file's extension maps to.</typeparam>
    /// <param name="files">The files.</param>
    /// <param name="error">Where a file that cannot be read is reported.</param>
    /// <returns>Each file with its text, or null when one cannot be read or is not UTF-8 text.</returns>
    internal static List<(InputFile<T> File, string Text)>? ReadAll<T>(List<InputFile<T>> files, TextWriter error)
    {
        List<(InputFile<T> File, string Text)> read = [];
        foreach (InputFile<T> file in files)
        {
            string? text = SourceText.Read(file.Location, error);
            if (text is null)
            {
                return null;
            }
            read.Add((file, text));
        }
        return read;
    }

    /// <summary>Writes a file as UTF-8 without a byte order mark, reporting why it could not be written.</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">The text.</param>
    /// <param name="error">Where a failure is reported.</param>
    /// <returns>Whether the file was written.</returns>
    internal static bool TryWrite(FilePath path, string text, TextWriter error) =>
        TryWrite(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text), error);

    /// <summary>Writes a file's bytes, reporting why it could not be written.</summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">The bytes.</param>
    /// <param name="error">Where a failure is reported.</param>
    /// <returns>Whether the file was written.</returns>
    internal static bool TryWrite(FilePath path, byte[] bytes, TextWriter error)
    {
        // The bytes go to a temporary file beside the target first, so a failure never leaves the target half written.
        // A symlink is written through to its final target, so the link stays a link. A hard link is split by the move:
        // .NET has no portable way to detect one.
        FilePath? temporary = null;
        bool moved = false;
        try
        {
            // ResolveLinkTarget throws for a path that does not exist yet, so it is asked only of a link.
            var info = new FileInfo(path.Full);
            string? linked = info.LinkTarget is null ? null : info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            FilePath target = linked is null ? path : FilePath.OfFull(linked);
            temporary = target.WithSuffix($".godot-xaml-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(temporary.Full, bytes);
            File.Move(temporary.Full, target.Full, overwrite: true);
            moved = true;
        }
        catch (IOException)
        {
            error.WriteLine($"{path.Printed}: cannot be written.");
        }
        catch (UnauthorizedAccessException)
        {
            error.WriteLine($"{path.Printed}: access denied.");
        }
        finally
        {
            if (!moved && temporary is not null && File.Exists(temporary.Full))
            {
                TryDelete(temporary, error);
            }
        }
        return moved;
    }

    /// <summary>Writes a file in the staging folder, which already keeps a failed write off the target, with no temporary file of its own.</summary>
    /// <param name="path">The path the output prints.</param>
    /// <param name="text">The text, written as UTF-8 without a byte order mark.</param>
    /// <param name="error">Where a failure is reported.</param>
    /// <returns>Whether the file was written.</returns>
    internal static bool TryWriteStaged(string path, string text, TextWriter error)
    {
        try
        {
            File.WriteAllBytes(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text));
            return true;
        }
        catch (IOException)
        {
            error.WriteLine($"{path}: cannot be written.");
        }
        catch (UnauthorizedAccessException)
        {
            error.WriteLine($"{path}: access denied.");
        }
        return false;
    }

    /// <summary>Deletes a file, reporting why it could not be deleted.</summary>
    /// <param name="path">The file.</param>
    /// <param name="error">Where a failure is reported.</param>
    /// <returns>Whether the file is gone.</returns>
    internal static bool TryDelete(FilePath path, TextWriter error)
    {
        try
        {
            File.Delete(path.Full);
            return true;
        }
        catch (IOException)
        {
            error.WriteLine($"{path.Printed}: cannot be deleted.");
        }
        catch (UnauthorizedAccessException)
        {
            error.WriteLine($"{path.Printed}: access denied.");
        }
        return false;
    }

    /// <summary>How two full paths are compared: ignoring case on Windows' case-insensitive file system, else exactly.</summary>
    internal static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // The first spelling of a path wins.
    private static List<InputFile<T>> Distinct<T>(List<InputFile<T>> files)
    {
        var seen = new HashSet<string>(PathComparer);
        List<InputFile<T>> distinct = [];
        foreach (InputFile<T> file in files)
        {
            if (seen.Add(file.FullPath))
            {
                distinct.Add(file);
            }
        }
        return distinct;
    }

    private static bool Add<T>(string given, Search<T> search, List<InputFile<T>> files)
        where T : notnull
    {
        FilePath? path = FilePath.IsEmpty(given) ? null : FilePath.Resolve(given, search.WorkingDirectory);
        if (path is not null && Directory.Exists(path.Full))
        {
            return TryAddFolder(path, search, files);
        }
        if (path is null || !File.Exists(path.Full))
        {
            search.Error.WriteLine($"{given}: no such file or folder.");
            return false;
        }
        if (!search.Accepted.TryGetKind(given, out T? kind))
        {
            search.Error.WriteLine($"{given}: {search.Accepted.Refusal}");
            return false;
        }
        files.Add(new InputFile<T>(path, kind));
        return true;
    }

    private static bool TryAddFolder<T>(FilePath folder, Search<T> search, List<InputFile<T>> files)
        where T : notnull
    {
        List<FilePath> found = [];
        if (!Walk(folder, found, search.Error, search.Enumerate))
        {
            return false;
        }
        files.AddRange(Ordered(folder, found, search.Accepted));
        return true;
    }

    // One folder at a time, so a failure names the folder it concerns rather than the one the walk started from.
    private static bool Walk(FilePath folder, List<FilePath> found, TextWriter error, Func<string, IEnumerable<string>> enumerate)
    {
        try
        {
            found.AddRange(enumerate(folder.Full).Select(folder.Child));
            foreach (string subfolder in Directory.EnumerateDirectories(folder.Full))
            {
                if (!Walk(folder.Child(subfolder), found, error, enumerate))
                {
                    return false;
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            error.WriteLine($"{folder.Printed}: access denied.");
            return false;
        }
        catch (IOException)
        {
            error.WriteLine($"{folder.Printed}: cannot be read.");
            return false;
        }
        return true;
    }

    // The order is the same on every OS: the path under the folder, with '/' as the separator, compared ordinal.
    private static IEnumerable<InputFile<T>> Ordered<T>(FilePath folder, List<FilePath> found, AcceptedFiles<T> accepted)
        where T : notnull
    {
        List<InputFile<T>> candidates = [];
        foreach (FilePath path in found)
        {
            if (accepted.TryGetKind(path.Printed, out T? kind))
            {
                candidates.Add(new InputFile<T>(path, kind));
            }
        }
        return candidates.OrderBy(candidate => RelativeKey(folder.Full, candidate.FullPath), StringComparer.Ordinal);
    }

    private static string RelativeKey(string folder, string path) => Path.GetRelativePath(folder, path).Replace('\\', '/');

    // What a run looks for and how: the extensions, where a problem goes, the files directly in a folder, and the folder a
    // relative path is resolved against.
    private sealed record Search<T>(AcceptedFiles<T> Accepted, TextWriter Error, Func<string, IEnumerable<string>> Enumerate, string WorkingDirectory)
        where T : notnull;
}
