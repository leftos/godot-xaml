using System;
using System.Collections.Generic;
using System.Linq;
using GodotXaml.Core.LoadPaths;

namespace GodotXaml.Addon;

/// <summary>
/// Collects the shader texts of one preview and judges their macros, which Godot expands with no bound on a line's length. A
/// text is judged with everything it includes at any depth, since they share their defines, so the answer for a file depends
/// on what includes it, and nothing is judged before the preview's last text is known. A document's strings count as one text:
/// a visual shader's code is made from several of them.
/// </summary>
internal sealed class XscnPreviewMacros
{
    private readonly GodotShaderMacros macros = new();

    // The texts by the path that names their document, or by which a shader file is asked for.
    private readonly Dictionary<string, Source> sources = new(StringComparer.Ordinal);

    private sealed class Source
    {
        // Each distinct text, with how a message names what holds it.
        internal List<(string Named, string Text)> Texts { get; } = [];

        internal HashSet<string> Known { get; } = new(StringComparer.Ordinal);

        internal HashSet<string> Includes { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>Adds a text that may be shader code.</summary>
    /// <param name="path">The path of the document that holds it, or the one the shader file is asked for by.</param>
    /// <param name="named">How a message names what holds it.</param>
    /// <param name="text">The text.</param>
    internal void Add(string path, string named, string text)
    {
        Source source = SourceOf(path);
        if (source.Known.Add(text))
        {
            source.Texts.Add((named, text));
        }
    }

    /// <summary>Adds a path that a text of the document or file includes.</summary>
    /// <param name="path">The document's or file's path, as <see cref="Add"/> takes it.</param>
    /// <param name="included">The resolved path.</param>
    internal void AddInclude(string path, string included) => SourceOf(path).Includes.Add(included);

    /// <summary>Why the texts cannot be previewed, by the first macro that grows too long.</summary>
    /// <returns>The path of the document or file and the message, or null when every macro ends in time.</returns>
    internal (string Path, string Message)? Refusal()
    {
        // What another text includes is judged with that text, whose defines are all of its own and more. A document can name
        // its own path while no file is there, so what is in no other text's reach comes last.
        HashSet<string> included = new(sources.Values.SelectMany(source => source.Includes), StringComparer.Ordinal);
        HashSet<string> judged = new(StringComparer.Ordinal);
        foreach (string root in sources.Keys.OrderBy(included.Contains))
        {
            if (judged.Contains(root))
            {
                continue;
            }

            (string Path, string Named, string Text)[] texts = [.. Reached(root)];
            judged.UnionWith(texts.Select(held => held.Path));
            if (macros.FindRunaway([.. texts.Select(held => held.Text)]) is { } found)
            {
                (string path, string named, _) = texts[found];
                return (path, $"{named} has a macro that grows past what the preview checks; {XscnPreviewInstances.AllowScriptsHint}");
            }
        }

        return null;
    }

    private Source SourceOf(string path)
    {
        if (!sources.TryGetValue(path, out Source? source))
        {
            source = new Source();
            sources.Add(path, source);
        }

        return source;
    }

    // The texts at the path, then those of everything they include, each path once.
    private IEnumerable<(string Path, string Named, string Text)> Reached(string root)
    {
        HashSet<string> met = new([root], StringComparer.Ordinal);
        var waiting = new Queue<string>([root]);
        while (waiting.TryDequeue(out string? path))
        {
            if (!sources.TryGetValue(path, out Source? source))
            {
                continue;
            }

            foreach ((string named, string text) in source.Texts)
            {
                yield return (path, named, text);
            }

            foreach (string include in source.Includes.Where(met.Add))
            {
                waiting.Enqueue(include);
            }
        }
    }
}
