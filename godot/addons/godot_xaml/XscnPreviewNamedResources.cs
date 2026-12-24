using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;
using FileAccess = Godot.FileAccess;

namespace GodotXaml.Addon;

internal static partial class XscnPreviewStrings
{
    // Judges the text resources a preview's texts and shader files name, which Godot loads as they are on disk: no stripped copy
    // stands in for one, so it is accepted only when the strip would change nothing of it and everything it names is accepted
    // too. Godot parses a .tres itself, so its bytes must be the ones Godot writes: any other text could mean one thing to
    // Godot's parser and another to this tool's.
    private sealed class NamedResources(Verdicts verdicts, XscnPreviewShaderFiles files)
    {
        // The most text resources inside each other, which bounds how deep the judge calls itself.
        private const int MaxNested = 32;

        // The paths being judged: one met again leads back to itself.
        private readonly HashSet<string> open = new(StringComparer.Ordinal);

        private readonly Stack<Load> loads = new();

        // What each path's file is by itself, which the strip and the references both ask.
        private readonly Dictionary<string, PreviewReferenceKind> kinds = new(StringComparer.Ordinal);

        // The work of loading the resource being judged, and the most text resources inside each other below it.
        private sealed class Load
        {
            internal long Cost { get; private set; }

            internal int Nested { get; set; }

            // The files it references whose work is in the cost.
            internal HashSet<string> Files { get; } = new(StringComparer.Ordinal);

            // Past the limit the sum no longer grows, so it cannot overflow.
            internal void Add(long cost) => Cost = cost > Verdicts.MaxCost - Cost ? Verdicts.MaxCost + 1 : checked(Cost + cost);
        }

        /// <summary>Adds the work of a text to the resource being judged.</summary>
        /// <param name="cost">The work.</param>
        /// <returns>False, with nothing added, when none is.</returns>
        internal bool TryCharge(long cost)
        {
            if (!loads.TryPeek(out Load? load))
            {
                return false;
            }

            load.Add(cost);
            return true;
        }

        /// <summary>Notes a path the resource being judged, if one is, leads to.</summary>
        /// <param name="verdict">The path's verdict.</param>
        internal void Met(Verdict verdict)
        {
            if (loads.TryPeek(out Load? load))
            {
                load.Nested = Math.Max(load.Nested, verdict.Nested);
            }
        }

        /// <summary>Judges a text resource loaded by its own path.</summary>
        /// <param name="path">The path Godot is asked for and the file it opens.</param>
        /// <returns>The verdict.</returns>
        internal Verdict Of(string path)
        {
            if (!IsReadAsAResource(path) || FileAccess.FileExists(path + ".import") || FileAccess.FileExists(path + ".remap"))
            {
                return Refused(Verdicts.UnjudgedRefusal(path));
            }

            if (open.Contains(path))
            {
                return Refused(
                    $"{path} is a text resource that leads back to itself, straight or through the files it names; "
                        + XscnPreviewInstances.AllowScriptsHint
                );
            }

            return loads.Count == MaxNested ? Refused(TooLongRefusal(path)) : Loaded(path);
        }

        private static Verdict Refused(string refusal) => new(refusal, Cost: 0);

        // Whether Godot's text resource loader or the addon's own takes the file by its extension.
        private static bool IsReadAsAResource(string path) =>
            XscnLoading.IsResource(path) || path.GetExtension().Equals("tres", StringComparison.OrdinalIgnoreCase);

        private Verdict Loaded(string path)
        {
            var load = new Load();
            loads.Push(load);
            open.Add(path);
            try
            {
                if (Refusal(path, load) is { } refusal)
                {
                    return Refused(refusal);
                }
            }
            finally
            {
                open.Remove(path);
                loads.Pop();
            }

            // A path judged before is not judged again below this one, so what it leads through is counted here.
            return load.Cost > Verdicts.MaxCost || load.Nested >= MaxNested
                ? Refused(TooLongRefusal(path))
                : new Verdict(Refusal: null, load.Cost) { Nested = load.Nested + 1 };
        }

        private string? Refusal(string path, Load load)
        {
            XscnPreviewShaderFiles.Source source = files.ReadBytes(path);
            if (source.TooLong)
            {
                return TooLongRefusal(path);
            }

            if (source is not { Length: { } length, Bytes: { } bytes })
            {
                return Verdicts.UnjudgedRefusal(path);
            }

            load.Add(checked(length + Verdicts.FileCost));
            (TscnDocument? document, string? refusal) = XscnLoading.IsResource(path) ? FromXres(path) : FromTres(path, bytes);
            return document is null ? refusal : DocumentRefusal(document, path, load);
        }

        private static (TscnDocument? Document, string? Refusal) FromTres(string path, byte[] bytes)
        {
            if (bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) || XscnPreviewShaderFiles.Decoded(bytes) is not { } text)
            {
                return (null, NotWrittenRefusal(path));
            }

            try
            {
                TscnDocument document = TscnReader.Read(text);
                return IsAsWritten(text, document) ? (document, null) : (null, NotWrittenRefusal(path));
            }
            catch (TscnParseException exception)
            {
                return (null, UnreadableRefusal(path, exception.Message));
            }
        }

        // Whether the text is what Godot writes for the document, but for the load_steps Godot 4.0 to 4.5 put before the format.
        private static bool IsAsWritten(string text, TscnDocument document)
        {
            const string steps = " load_steps=";
            string written = TscnWriter.Write(document);
            string scriptClass = document.Header.ScriptClass is { } name ? $" script_class=\"{name}\"" : "";
            string start = $"[gd_resource type=\"{document.Header.Type}\"{scriptClass}";
            if (!text.StartsWith(start + steps, StringComparison.Ordinal))
            {
                return text == written;
            }

            int digits = start.Length + steps.Length;
            int end = digits;
            while (end < text.Length && char.IsAsciiDigit(text[end]))
            {
                end++;
            }

            return end > digits && start + text[end..] == written;
        }

        // The document as the addon's loader gives it to Godot, which then reads what TscnWriter writes of it.
        private static (TscnDocument? Document, string? Refusal) FromXres(string path)
        {
            string text = FileAccess.GetFileAsString(path);
            XscnParseResult parsed = XscnParser.Parse(text, XscnDocumentKind.Resource, XscnMetadata.For(XscnMarker.Read(text), path));
            if (parsed.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == XscnSeverity.Error) is { } parseError)
            {
                return (null, UnreadableRefusal(path, $"{parseError.Code}: {parseError.Message}"));
            }

            ConversionResult<TscnDocument> result = XscnLoading.ToTscn(parsed.Document, path);
            return result.Issues.FirstOrDefault(issue => issue.Severity == ConversionSeverity.Error) is { } issue
                ? (null, UnreadableRefusal(path, $"{issue.Code}: {issue.Message}"))
                : (result.Document, null);
        }

        // The first reason the document cannot be loaded unstripped.
        private string? DocumentRefusal(TscnDocument document, string path, Load load)
        {
            if (ClassRefusal(document, path) is { } ofClass)
            {
                return ofClass;
            }

            if (WrittenPathRefusal(document, path) is { } ofPath)
            {
                return ofPath;
            }

            TscnDocument localized = document with
            {
                ExtResources = [.. document.ExtResources.Select(ext => ext with { Path = XscnLoading.Localized(path, ext.Path) })],
            };
            if (XscnPreviewInstances.WholeRefusals(localized, path, verdicts) is [{ } whole, ..])
            {
                return whole;
            }

            // The strip reports each path a Resource() value may load.
            HashSet<string> values = new(StringComparer.Ordinal);
            TscnDocument stripped = XscnPreviewScene.WithoutScripts(localized, KindOf, (resolved, _) => values.Add(resolved));
            return TscnWriter.Write(stripped) != TscnWriter.Write(localized)
                ? StrippedRefusal(path)
                : localized
                    .ExtResources.Select(ext => ExtRefusal(ext, path, load))
                    .Concat(values.Select(value => PathRefusal(value, path, load)))
                    .FirstOrDefault(refusal => refusal is not null);
        }

        // Why the ext_resource paths refuse the document as they are written. Godot reads those of a .tres before it resolves them:
        // it drops a byte order mark at the start of one (String::append_utf8, core/string/ustring.cpp), and for a uid nothing
        // registers looks in the file of the path as it stands (ResourceLoader::get_resource_uid). So each must be the path it
        // resolves to. The addon's loader resolves those of a .xres before Godot reads them.
        private static string? WrittenPathRefusal(TscnDocument document, string path)
        {
            // Before Godot is asked to make a resource path of any of them.
            if (document.ExtResources.Any(ext => IsTooLong(ext.Path)))
            {
                return XscnPreviewInstances.LongPathRefusal(path);
            }

            return XscnLoading.IsResource(path) || document.ExtResources.All(ext => IsWhole(ext.Path, path)) ? null : NotWholeRefusal(path);
        }

        // Localized leaves a path with a scheme as it is, so one that Godot would still simplify is told apart too.
        private static bool IsWhole(string written, string path) =>
            XscnLoading.Localized(path, written) == written && written.SimplifyPath() == written;

        // Why the document's classes alone refuse it.
        private static string? ClassRefusal(TscnDocument document, string path)
        {
            if (document is not { Kind: TscnKind.Resource, Header.Type: { } type })
            {
                return StrippedRefusal(path);
            }

            return XscnPreviewScene.IsScriptClass(type) ? Verdicts.ScriptRefusal(path)
                : document.SubResources.Select(sub => sub.Type).Prepend(type).Any(MayHoldCode) ? StrippedRefusal(path)
                : null;
        }

        // Whether the class is a script's or a scene's, or one nothing here knows, which may be either.
        private static bool MayHoldCode(string type) =>
            XscnPreviewReferences.Inherits(type, "Script") != false || XscnPreviewReferences.Inherits(type, "PackedScene") != false;

        // What the file of a path is by itself. A network path is not asked about, since that opens it, and is left to
        // PathRefusal; one past the number a preview may ask about counts as unknown.
        private PreviewReferenceKind KindOf(string resolved)
        {
            if (!kinds.TryGetValue(resolved, out PreviewReferenceKind kind))
            {
                kind =
                    IsRemotePath(resolved) ? PreviewReferenceKind.Kept
                    : verdicts.TryCount(resolved) ? XscnPreviewReferences.ClassificationInPlace(resolved).Kind
                    : PreviewReferenceKind.UnknownExtension;
                kinds.Add(resolved, kind);
            }

            return kind;
        }

        // Why the file an ext_resource loads is refused, by its path, then by the class the reference declares.
        private string? ExtRefusal(TscnExtResource ext, string path, Load load)
        {
            string resolved = XscnPreviewReferences.ResolvedPath(ext);
            if (PathRefusal(resolved, path, load) is { } refusal)
            {
                return refusal;
            }

            PreviewReferenceKind kind = XscnPreviewReferences.Classify(ext, KindOf);
            string? why = kind switch
            {
                PreviewReferenceKind.Kept or PreviewReferenceKind.TextResource => null,
                PreviewReferenceKind.UnknownClass => XscnPreviewInstances.UnknownClassRefusal(resolved, ext.Type),
                _ => XscnPreviewInstances.Refusal(new PreviewClassification(kind), resolved)
                    ?? $"{resolved} cannot be shown to hold no script; {XscnPreviewInstances.AllowScriptsHint}",
            };
            return why is null ? null : ReferenceRefusal(path, why);
        }

        // Why a path the resource loads is refused, judged as a path a text names is; each file's work counts once.
        private string? PathRefusal(string resolved, string path, Load load)
        {
            foreach (Ask ask in PathAsks(resolved))
            {
                if (ask.Refusal is { } unasked)
                {
                    return ReferenceRefusal(path, unasked);
                }

                if (!verdicts.TryCount(ask.Path))
                {
                    return TooLongRefusal(path);
                }

                Verdict verdict = verdicts.Of(ask.Path);
                if (verdict.Refusal is { } why)
                {
                    return ReferenceRefusal(path, why);
                }

                if (load.Files.Add(ask.Path))
                {
                    load.Add(verdict.Cost);
                }
            }

            return null;
        }

        private static string ReferenceRefusal(string path, string why) => $"{path} names a file the preview cannot accept: {why}";

        private static string NotWrittenRefusal(string path) =>
            $"{path} is a text resource that is not written as Godot writes one, so the preview cannot check it; save it in Godot, or "
            + XscnPreviewInstances.AllowScriptsHint;

        private static string NotWholeRefusal(string path) =>
            $"{path} is a text resource with a path that is not a whole res:// path, which Godot reads differently from this tool; save it in "
            + $"Godot, or {XscnPreviewInstances.AllowScriptsHint}";

        private static string StrippedRefusal(string path) =>
            $"{path} is a text resource that holds a script or something else the preview would strip; {XscnPreviewInstances.AllowScriptsHint}";

        private static string TooLongRefusal(string path) => $"{path} is a text resource too long to check; {XscnPreviewInstances.AllowScriptsHint}";

        private static string UnreadableRefusal(string path, string why) => $"{path} is a text resource that cannot be read: {why}";
    }
}
