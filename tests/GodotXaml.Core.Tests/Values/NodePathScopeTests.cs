using GodotXaml.Core.Values;

namespace GodotXaml.Core.Tests.Values;

// Whether a path leaves its scene, by the walk of Node::get_node_or_null (scene/main/node.cpp, 4.7.2 :1904-1964, 4.8
// :1922-1982), and which names it can find a node by.
public sealed class NodePathScopeTests
{
    [Theory]
    [InlineData("/root/X", 3, true)]
    [InlineData("/", 0, true)]
    [InlineData("..", 0, true)]
    [InlineData("..", 1, false)]
    [InlineData("../..", 2, false)]
    [InlineData("../../..", 2, true)]
    [InlineData("A/../../X", 0, true)]
    [InlineData("A/..", 0, false)]
    [InlineData(".", 0, false)]
    [InlineData("./..", 0, true)]
    [InlineData("%Unique", 0, false)]
    [InlineData("%Unique/..", 0, false)]
    [InlineData("%Unique/../..", 5, true)]
    [InlineData("../%Unique", 1, false)]
    [InlineData("../%Unique", 0, true)]
    [InlineData(":prop", 0, false)]
    [InlineData("..:prop", 0, true)]
    [InlineData("..:prop", 1, false)]
    [InlineData("A//..//..", 0, true)]
    [InlineData("", 0, false)]
    [InlineData("A:b::c", 0, false)]
    [InlineData("../..:b::c", 0, false)]
    public void JudgesWhetherAPathLeaves(string path, int depth, bool leaves) => Assert.Equal(leaves, GodotNodePathScope.Leaves(path, depth));

    // The least depth a path needs to stay in its scene.
    [Theory]
    [InlineData("..", 1)]
    [InlineData("../..", 2)]
    [InlineData("A/..", 0)]
    [InlineData("A/../../X", 1)]
    [InlineData("./..", 1)]
    [InlineData("X", 0)]
    [InlineData("%U/..", 0)]
    [InlineData("%U/../..", int.MaxValue)]
    [InlineData("../%U", 1)]
    [InlineData("../../%U/..", 2)]
    [InlineData("/root", int.MaxValue)]
    [InlineData("", 0)]
    [InlineData("..:p", 1)]
    [InlineData("../..:b::c", 0)]
    public void MeasuresHowFarAPathClimbs(string path, int climb) => Assert.Equal(climb, GodotNodePathScope.ClimbOf(path));

    // Whether a path can name a node by the name.
    [Theory]
    [InlineData("", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("%A", false)]
    [InlineData("A/B", false)]
    [InlineData("A:B", false)]
    [InlineData("/", false)]
    [InlineData("A", true)]
    [InlineData("A B", true)]
    [InlineData("@A@2", true)]
    [InlineData("A%", true)]
    [InlineData("...", true)]
    [InlineData("é", true)]
    public void SaysWhetherAPathCanNameANode(string name, bool isName) => Assert.Equal(isName, GodotNodePathScope.IsName(name));
}
