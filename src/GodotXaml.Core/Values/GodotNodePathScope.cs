namespace GodotXaml.Core.Values;

/// <summary>
/// Whether a NodePath can lead out of the scene file that holds it, judged from its text alone. The walk follows
/// Node::get_node_or_null (scene/main/node.cpp, 4.7.2 :1904-1964, 4.8 :1922-1982), which goes through a path's names one
/// by one and does not simplify it first, so <c>A/..</c> visits <c>A</c>.
/// </summary>
public static class GodotNodePathScope
{
    /// <summary>
    /// Whether a path leaves the scene of the node it starts from: it is absolute, or its walk goes above the root at any
    /// step. <c>.</c> stays, a name goes down one, <c>..</c> goes up one, and <c>%Name</c> counts as a child of the root,
    /// the shallowest place a unique node can have. Subnames do not count.
    /// </summary>
    /// <param name="path">The path's text as written.</param>
    /// <param name="depth">The depth of the node the path starts from; the root's is 0.</param>
    /// <returns>True when the path leaves; false for one that stays and for a text Godot parses to the empty path.</returns>
    public static bool Leaves(string path, int depth) => ClimbOf(path) > depth;

    /// <summary>
    /// The least depth a node must have for a path that starts from it to stay in its scene. The walk's steps are
    /// <see cref="Leaves"/>'s.
    /// </summary>
    /// <param name="path">The path's text as written.</param>
    /// <returns>
    /// 0 for a path that never climbs above its start and for a text Godot parses to the empty path; <see cref="int.MaxValue"/>
    /// for one that leaves from any depth: an absolute path, or one that climbs above the root after a <c>%Name</c>.
    /// </returns>
    public static int ClimbOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string printed = GodotNodePathText.Normalize(path);
        if (printed.StartsWith('/'))
        {
            return int.MaxValue;
        }

        // Steps from the start until a unique name, then the depth itself, which no start changes.
        int at = 0;
        bool fromRoot = false;
        int climb = 0;
        foreach (string name in NamesOf(printed))
        {
            fromRoot |= name.StartsWith('%');
            at = After(at, name);
            if (fromRoot && at < 0)
            {
                return int.MaxValue;
            }

            climb = Math.Max(climb, -at);
        }

        return climb;
    }

    private static int After(int at, string name) =>
        name switch
        {
            "." => at,
            ".." => at - 1,
            ['%', ..] => 1,
            _ => at + 1,
        };

    /// <summary>
    /// Whether a path can name a node by the name: a path reads an empty name as nothing, <c>.</c> and <c>..</c> as steps, a
    /// leading <c>%</c> as a unique name, <c>/</c> as the end of a name and <c>:</c> as the start of the subnames. A scene
    /// file may give a node such a name, and a path that holds it then leads elsewhere.
    /// </summary>
    /// <param name="name">The node's name.</param>
    /// <returns>False for an empty name, <c>.</c>, <c>..</c>, one that starts with <c>%</c> and one that holds <c>/</c> or <c>:</c>.</returns>
    public static bool IsName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name is not ("" or "." or "..") && !name.StartsWith('%') && name.IndexOfAny(['/', ':']) < 0;
    }

    // The names of a path Godot printed, without its subnames.
    private static string[] NamesOf(string printed) => printed.Split(':')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
}
