using System.Collections.Immutable;
using GodotXaml.Core.LoadPaths;

namespace GodotXaml.Core.Tests.LoadPaths;

// The strings a VisualShader turns into shader code: Godot joins a shader's strings, replaces names, then strips
// comments, so a comment in one string can be closed or opened by another; each string is judged as written.
public sealed class GodotVisualShaderStringsTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("_x1")]
    [InlineData("Tex2")]
    public void AcceptsAnIdentifier(string text) => Assert.True(GodotVisualShaderStrings.IsName(text));

    [Theory]
    [InlineData("")]
    [InlineData("1a")]
    [InlineData("/* a")]
    [InlineData("x.gd")]
    [InlineData("x\n#include ")]
    [InlineData("é")]
    [InlineData("a b")]
    public void RefusesANonIdentifier(string text) => Assert.False(GodotVisualShaderStrings.IsName(text));

    [Theory]
    [InlineData("Red")]
    [InlineData("Dark red")]
    [InlineData("")]
    [InlineData("//")]
    public void AcceptsAnEnumName(string text) => Assert.True(GodotVisualShaderStrings.IsEnumName(text));

    [Theory]
    [InlineData("p/x.gd\" // \"")]
    [InlineData("a\\b")]
    [InlineData("#x")]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("*/")]
    [InlineData("a*b")]
    public void RefusesAnEnumNameWithADoubleQuoteBackslashHashStarOrNewline(string text) => Assert.False(GodotVisualShaderStrings.IsEnumName(text));

    [Fact]
    public void AcceptsAPlainStringWithoutADoubleQuote() => Assert.True(GodotVisualShaderStrings.IsPlain("COLOR = vec4(1.0); // it's fine"));

    [Theory]
    [InlineData("/* a\n#include \"res://p/x.gd\"\n/**/")]
    [InlineData("#include \"res://p/tex\"")]
    public void RefusesAPlainStringWithADoubleQuote(string text) => Assert.False(GodotVisualShaderStrings.IsPlain(text));

    [Theory]
    [InlineData("")]
    [InlineData("0,0,a;")]
    [InlineData("0,0,input_a;12,4,b;")]
    public void AcceptsAPortList(string text) => Assert.True(GodotVisualShaderStrings.IsPortList(text));

    [Theory]
    [InlineData(";")]
    [InlineData("0,0,a")]
    [InlineData("0,0,a b;")]
    [InlineData("0,0,/* a;")]
    [InlineData("0,0,;")]
    [InlineData("0,0;")]
    [InlineData("0,0,a,b;")]
    [InlineData("x,0,a;")]
    [InlineData("0,-1,a;")]
    [InlineData("0,\u0661,a;")]
    [InlineData("0,0,a;;")]
    [InlineData("0,0,a;1,0,\"b;")]
    public void RefusesAPortListGodotDoesNotWrite(string text) => Assert.False(GodotVisualShaderStrings.IsPortList(text));

    [Theory]
    [InlineData("#include \"res://p/safe.gdshaderinc\"\nfloat f() { return 1.0; }", false, new[] { "res://p/safe.gdshaderinc" })]
    [InlineData("\t#include \"a.gdshaderinc\" // note\n", false, new[] { "a.gdshaderinc" })]
    [InlineData("\t#include \"a.gdshaderinc\" // note\r\n", false, new[] { "a.gdshaderinc" })]
    [InlineData("#include \"b\"\n#include \"a\"\n#include \"b\"", false, new[] { "b", "a" })]
    [InlineData("float x; // open", false, new string[] { })]
    [InlineData("float x; /* open", false, new string[] { })]
    [InlineData("float x; /", false, new string[] { })]
    [InlineData("", false, new string[] { })]
    [InlineData("/*\n#include \"a\"\n*/", false, new[] { "a" })]
    public void AcceptsAGlobalExpressionWhoseQuoteLinesAreIncludes(string code, bool hasPorts, string[] expected)
    {
        Assert.True(GodotVisualShaderStrings.TryGlobalExpression(code, hasPorts, out ImmutableArray<string> includes));
        Assert.Equal(expected, includes);
    }

    [Theory]
    [InlineData("// */ #include \"res://p/x.gd\"\n")]
    [InlineData("// \"quoted\" in a comment\n")]
    [InlineData("\"\n#include \"")]
    [InlineData("/../p/x.gd\"\n\"")]
    [InlineData("#include \"res://a/p/\\\n../../x.gd\"")]
    [InlineData("#include \"a#b\"")]
    [InlineData("#include \"a\\b\"")]
    [InlineData("#include \"a*/b\"")]
    [InlineData("#include \"\"")]
    [InlineData("#include \"a\" \"b\"")]
    [InlineData("#include  \"a\"")]
    [InlineData("x #include \"a\"")]
    [InlineData("#include \"a")]
    public void RefusesAGlobalExpressionWhoseQuotesAreNotOnlyIncludeLines(string code)
    {
        Assert.False(GodotVisualShaderStrings.TryGlobalExpression(code, false, out ImmutableArray<string> includes));
        Assert.Empty(includes);
    }

    [Fact]
    public void RefusesAnIncludePathHoldingNul()
    {
        Assert.False(GodotVisualShaderStrings.TryGlobalExpression("#include \"a\0b\"", false, out ImmutableArray<string> includes));
        Assert.Empty(includes);
    }

    [Theory]
    [InlineData("#include \"res://p/q.tres\"")]
    [InlineData("float x;")]
    [InlineData("/* *a/\n#include \"res://p/x.gd\"\n/*a*/\n")]
    public void RefusesAGlobalExpressionWithPorts(string code)
    {
        Assert.False(GodotVisualShaderStrings.TryGlobalExpression(code, true, out ImmutableArray<string> includes));
        Assert.Empty(includes);
    }
}
