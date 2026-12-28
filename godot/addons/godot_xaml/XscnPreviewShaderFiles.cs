using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Godot;
using GodotXaml.Core.LoadPaths;
using FileAccess = Godot.FileAccess;

namespace GodotXaml.Addon;

/// <summary>
/// Reads the shader files a preview would load, for the paths their text includes. A file is read as Godot's shader loaders
/// read it, and one whose text cannot be told for certain is refused. The text resources a string names are read through it
/// too. One instance serves one preview, whose files share its limits. Main thread only: it calls Godot.
/// </summary>
internal sealed class XscnPreviewShaderFiles
{
    // The most files, and the most bytes of them in all, one preview reads: a hostile document can name a chain of includes of
    // any length, and the editor waits while it is judged.
    private const int MaxFiles = 256;
    private const long MaxBytes = 16_777_216;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private int filesRead;
    private long bytesRead;

    /// <summary>What a shader file holds.</summary>
    /// <param name="Length">Its bytes, null when there is no such file.</param>
    /// <param name="Includes">
    /// The paths its text could make Godot load, as the text has them, whatever its conditions and macros say.
    /// </param>
    /// <param name="Refusal">Why the file is refused, null when it is not.</param>
    internal readonly record struct Contents(long? Length, ImmutableArray<string> Includes, string? Refusal)
    {
        /// <summary>Its text, empty when it is refused or there is no such file.</summary>
        internal string Text { get; init; } = "";
    }

    /// <summary>A file's bytes, within the limits of the preview.</summary>
    /// <param name="Length">Their number, null when the file cannot be opened.</param>
    /// <param name="Bytes">The bytes, null when there are none to give.</param>
    /// <param name="TooLong">Whether the file is past a limit, and so was not read.</param>
    internal readonly record struct Source(long? Length, byte[]? Bytes, bool TooLong);

    /// <summary>Reads a shader file.</summary>
    /// <param name="path">The file Godot opens, a remap's target when there is one.</param>
    /// <param name="named">How a message names the file.</param>
    /// <returns>What it holds.</returns>
    internal Contents Read(string path, string named)
    {
        Source source = ReadBytes(path);
        if (source.Length is not { } length)
        {
            return new Contents(null, [], FileAccess.FileExists(path) ? NotTextRefusal(named) : null);
        }

        return source.TooLong ? new Contents(length, [], TooLongRefusal(named))
            : source.Bytes is { } bytes && Decoded(bytes) is { } text ? ContentsOf(text, length, named)
            : new Contents(length, [], NotTextRefusal(named));
    }

    /// <summary>Reads a file and counts it against the limits all files of the preview share.</summary>
    /// <param name="path">The file Godot opens.</param>
    /// <returns>Its bytes, or why there are none.</returns>
    internal Source ReadBytes(string path)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return new Source(null, null, TooLong: false);
        }

        // The length comes first, so a file past the limit is never read into memory.
        ulong length = file.GetLength();
        if (filesRead == MaxFiles || length > (ulong)(MaxBytes - bytesRead))
        {
            return new Source((long)length, null, TooLong: true);
        }

        filesRead++;
        bytesRead += (long)length;
        byte[] bytes = file.GetBuffer((long)length);
        return new Source((long)length, (ulong)bytes.Length == length ? bytes : null, TooLong: false);
    }

    private static Contents ContentsOf(string text, long length, string named) =>
        GodotShaderIncludes.TryCandidates(text, out ImmutableArray<string> includes) && !includes.Any(XscnPreviewStrings.IsCostly)
            ? new Contents(length, includes, Refusal: null) { Text = text }
            : new Contents(length, [], TooLongRefusal(named));

    /// <summary>
    /// The text Godot decodes from the bytes (String::append_utf8, core/string/ustring.cpp): one leading byte order mark is
    /// dropped.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The text, or null when they hold a 0 byte, at which Godot ends the text without a word, or are not valid UTF-8.</returns>
    internal static string? Decoded(byte[] bytes)
    {
        if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            return null;
        }

        int start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        try
        {
            return StrictUtf8.GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>The refusal of a shader file that is past a limit of the preview.</summary>
    /// <param name="named">How the message names the file.</param>
    /// <returns>The message.</returns>
    internal static string TooLongRefusal(string named) => $"{named} is a shader file too long to check; {XscnPreviewInstances.AllowScriptsHint}";

    private static string NotTextRefusal(string named) =>
        $"{named} is a shader file that is not plain UTF-8 text, which the preview cannot check; {XscnPreviewInstances.AllowScriptsHint}";
}
