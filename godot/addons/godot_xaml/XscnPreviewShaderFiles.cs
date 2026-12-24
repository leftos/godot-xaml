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
/// read it, and one whose text cannot be told for certain is refused. One instance serves one preview, whose files share its
/// limits. Main thread only: it calls Godot.
/// </summary>
internal sealed class XscnPreviewShaderFiles
{
    // The most shader files, and the most bytes of them in all, one preview reads: a hostile document can name a chain of
    // includes of any length, and the editor waits while it is judged.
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
    internal readonly record struct Contents(long? Length, ImmutableArray<string> Includes, string? Refusal);

    /// <summary>Reads a shader file.</summary>
    /// <param name="path">The file Godot opens, a remap's target when there is one.</param>
    /// <param name="named">How a message names the file.</param>
    /// <returns>What it holds.</returns>
    internal Contents Read(string path, string named)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return new Contents(null, [], FileAccess.FileExists(path) ? NotTextRefusal(named) : null);
        }

        // The length comes first, so a file past the limit is never read into memory.
        ulong length = file.GetLength();
        if (filesRead == MaxFiles || length > (ulong)(MaxBytes - bytesRead))
        {
            return new Contents((long)length, [], TooLongRefusal(named));
        }

        filesRead++;
        bytesRead += (long)length;
        byte[] bytes = file.GetBuffer((long)length);
        return (ulong)bytes.Length == length && Decoded(bytes) is { } text
            ? ContentsOf(text, (long)length, named)
            : new Contents((long)length, [], NotTextRefusal(named));
    }

    private static Contents ContentsOf(string text, long length, string named) =>
        GodotShaderIncludes.TryCandidates(text, out ImmutableArray<string> includes) && !includes.Any(XscnPreviewStrings.IsCostly)
            ? new Contents(length, includes, Refusal: null)
            : new Contents(length, [], TooLongRefusal(named));

    // The text Godot decodes from the bytes (String::append_utf8, core/string/ustring.cpp): one leading byte order mark is
    // dropped. Null when they hold a 0 byte, at which Godot ends the text without a word, or are not valid UTF-8.
    private static string? Decoded(byte[] bytes)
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
