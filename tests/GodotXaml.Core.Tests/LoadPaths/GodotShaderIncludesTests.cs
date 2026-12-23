using System.Collections.Immutable;
using GodotXaml.Core.LoadPaths;

namespace GodotXaml.Core.Tests.LoadPaths;

// Every path a shader code string could hand Godot's ResourceLoader: the include path as the preprocessor's tokenizer
// reads it, over code points, for each double quote left after comment stripping, in 4.7.2 and in 4.8
// (servers/rendering/shader_preprocessor.cpp:84-129, 84-125).
public sealed class GodotShaderIncludesTests
{
    [Theory]
    [InlineData("#include \"res://p/x.gd", new[] { "res://p/x.gd" })]
    [InlineData("#include \"res://p/x.gd\"", new[] { "res://p/x.gd" })]
    [InlineData("#include \"res://p/x.gd\"\n", new[] { "res://p/x.gd", "\n" })]
    [InlineData("#include \"res://p/x\\\n.gd\"", new[] { "res://p/x.gd" })]
    [InlineData("#include \"res://p/x\\\nZ\\\n.gd\"", new[] { "res://p/x.gd", "res://p/xZ.gd" })]
    [InlineData("#include \"res://p/x\\\n😀\\\n.gd\"", new[] { "res://p/x.gd", "res://p/x😀.gd" })]
    [InlineData("#include \"res://p/x\\\nZ \\\n.gd\"", new[] { "res://p/x.gd", "res://p/xZ .gd" })]
    [InlineData("// #include \"a.gd\"\n", new string[] { })]
    [InlineData("shader_type canvas_item;", new string[] { })]
    [InlineData("", new string[] { })]
    public void ListsEachQuotedPathAsBothVersionsReadIt(string code, string[] expected)
    {
        Assert.True(GodotShaderIncludes.TryCandidates(code, out ImmutableArray<string> candidates));
        Assert.Equal(expected, candidates);
    }

    [Theory]
    [InlineData("\"\n#include \"p/x/**/.gd\"", "p/x.gd")]
    [InlineData("#include \"res:\\\\p\\x.gd\"", "res:\\\\p\\x.gd")]
    [InlineData("#include /* why */ \"a.gdshaderinc\" // note", "a.gdshaderinc")]
    public void IncludesAPathAmongTheOtherCandidates(string code, string path)
    {
        Assert.True(GodotShaderIncludes.TryCandidates(code, out ImmutableArray<string> candidates));
        Assert.Contains(path, candidates);
    }

    // Built inside the test body because InlineData's data arrives with lone surrogates replaced by U+FFFD.
    [Fact]
    public void KeepsALoneHighSurrogateInAPathAsItIs()
    {
        string code = "#include \"res://p/\uD800x.gd\"";
        string[] expected = ["res://p/\uD800x.gd"];
        Assert.True(GodotShaderIncludes.TryCandidates(code, out ImmutableArray<string> candidates));
        Assert.Equal(expected, candidates);
    }

    // The comment between the two lone surrogates is removed after conversion, so they stay two code points; 4.7.2
    // drops Z between the two continuations and 4.8 keeps it.
    [Fact]
    public void KeepsTwoLoneSurrogatesSeparateWhenACommentBetweenThemIsRemoved()
    {
        string code = "\"\n#include \"p/x\\\n\uD83D/**/\uDE00\\\nZ\\\n.gd\"";
        string[] expected = ["\n#include ", "p/x\uD83D\uDE00.gd", "p/x\uD83D\uDE00Z.gd"];
        Assert.True(GodotShaderIncludes.TryCandidates(code, out ImmutableArray<string> candidates));
        Assert.Equal(expected, candidates);
    }

    [Fact]
    public void RefusesCodeWhoseContinuationsPassTheReadLimit()
    {
        string code = "\"" + Repeat("aa\\\n\"\\\n", 3_000);
        Assert.False(GodotShaderIncludes.TryCandidates(code, out ImmutableArray<string> candidates));
        Assert.Empty(candidates);
    }

    [Fact]
    public void AcceptsCodeWhoseContinuationsStayWithinTheReadLimit() =>
        Assert.True(GodotShaderIncludes.TryCandidates("\"" + Repeat("aa\\\n\"\\\n", 100), out _));

    [Fact]
    public void RefusesCodeWhoseRepeatedContinuationsPassTheReadLimit()
    {
        string code = Repeat("\"\\\n", 6_000);
        Assert.False(GodotShaderIncludes.TryCandidates(code, out ImmutableArray<string> candidates));
        Assert.Empty(candidates);
    }

    private static string Repeat(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));
}
