using GodotXaml.Core.LoadPaths;

namespace GodotXaml.Core.Tests.LoadPaths;

// The macros of shader code expanded as ShaderPreprocessor::expand_macros, expand_macros_once and concatenate_macro_body do
// (servers/rendering/shader_preprocessor.cpp), and the ones refused since they grow without a useful end.
public sealed class GodotShaderMacrosTests
{
    private const string Doubling = "#define A(x) A(x x)\n";

    // Read from Godot's functions: each replacement stands between two spaces, a pass replaces the first use of each name in
    // the names' order, a later parameter is replaced inside an earlier argument, and a use Godot refuses stays.
    [Theory]
    [InlineData("#define PI2 (PI*2.0)", "x = PI2;", "x =  (PI*2.0) ;")]
    [InlineData("#define PI2 (PI*2.0)", "x = PI22 + _PI2;", "x = PI22 + _PI2;")]
    [InlineData("#define SQ(x) ((x)*(x))", "SQ(SQ(v));", " (( ((v)*(v)) )*( ((v)*(v)) )) ;")]
    [InlineData("#define B 1\n#define A B", "A B", "  1    1 ")]
    [InlineData("#define M(a,b) a b", "M(b, c)", " c c ")]
    [InlineData("#define J(a, b) a \t## b", "J(x, y)", " xy ")]
    [InlineData("#define J(a, b) a ### b", "J(x, y)", " x ### y ")]
    [InlineData("#define A(p) [p]", "A(x, y", " [x]  y")]
    [InlineData("#define A(p) [p]", "A + (x) y", " [x]  y")]
    [InlineData("#define A(p) [p]", "A(x, y)", "A(x, y)")]
    [InlineData("#define A(p) [p]", "A()", "A()")]
    [InlineData("#define A(p) [p]", "A", "A")]
    [InlineData("#define A(p) [p]", "A(f(x, y))", " [f(x, y)] ")]
    [InlineData("#define LONG(x) \\\n  (x + \\\n1)", "LONG(2)", " (2 + 1) ")]
    [InlineData("  #define N 1", "N", " 1 ")]
    [InlineData("x #define N 1", "N", "N")]
    [InlineData("# define N 1", "N", "N")]
    [InlineData("#define 1N 1", "1N", "1N")]
    [InlineData("#define N ##1", "N", "N")]
    [InlineData("#define N(a", "N(1)", "N(1)")]
    [InlineData("#define N(a,", "N(1)", "N(1)")]
    [InlineData("#define N(", "N(1)", "N(1)")]
    [InlineData("#define", "N", "N")]
    [InlineData("#", "N", "N")]
    [InlineData("// #define N 1\n/*\n#define N 2\n*/", "N", "N")]
    [InlineData("/* a */ #define N 1 // one", "N", " 1 ")]
    [InlineData("x \\\n#define N 1", "N", " 1 ")]
    public void ExpandsALineAsGodotDoes(string code, string line, string expected) => Assert.Equal(expected, GodotShaderMacros.Expand([code], line));

    // Each of the 51 passes puts two spaces round the name.
    [Fact]
    public void StopsAMacroThatNamesItselfAfterGodotsPasses() =>
        Assert.Equal(new string(' ', 51) + "A" + new string(' ', 51), GodotShaderMacros.Expand(["#define A A"], "A"));

    public static TheoryData<string, string[]> Runaways =>
        new()
        {
            { "a macro that doubles itself", [Doubling + "A(y);"] },
            { "a chain of forty", [Chain(40) + "F0(y);"] },
            { "a chain whose use is in another text", [Chain(40), "F0(y);"] },
            { "forty independent ones nested in a line", [Lines(40, i => $"#define D{i}(x) x x") + Nested(40)] },
            { "two that name each other", ["#define A(x) B(x x)\n#define B(x) A(x x)\nA(y);"] },
            { "a name that is built", ["#define J(a, b) a ## b\n#define AB(x) J(A, B)(x x)\nAB(y);"] },
            { "a doubling body over two lines", ["#define A(x) A(x \\\n x)\nA(y);"] },
            { "a define in a branch Godot skips", ["#if 0\n" + Doubling + "#endif\nA(y);"] },
            {
                "a condition",
                [
                    "#define B(x) x x\n#if "
                        + Nested(40).Replace(";", "", StringComparison.Ordinal)
                        + "\n#endif\n"
                        + Lines(40, i => $"#define D{i}(x) x x"),
                ]
            },
            { "a doubling body beside one that ends", ["#if 1\n#define A(x) A(y)\n#else\n" + Doubling + "#endif\nA(y);"] },
            { "an argument that names the next parameter", ["#define A(x, y) A(x, y)\nA(y y, y y);"] },
        };

    [Theory]
    [MemberData(nameof(Runaways))]
    public void FindsARunawayMacro(string what, string[] codes) => Assert.True(new GodotShaderMacros().FindRunaway(codes) is not null, what);

    public static TheoryData<string, string[]> Harmless =>
        new()
        {
            { "nothing", [] },
            { "code with no define", ["shader_type canvas_item;\nvoid fragment() {}\n", ""] },
            { "a square of a square", ["#define SQ(x) ((x)*(x))\nfloat a = SQ(SQ(SQ(v)));"] },
            { "a nested maximum", ["#define MAX(a,b) ((a)>(b)?(a):(b))\nfloat a = MAX(MAX(a, b), MAX(c, MAX(d, e)));"] },
            { "thirty helpers on a line each", [Lines(30, i => $"#define H{i}(x) ((x)*(x))") + Lines(30, i => $"a = H{i}(v);")] },
            { "a constant", ["#define PI2 (PI*2.0)\nfloat a = PI2;"] },
            { "a macro that names itself", ["#define A A\nA;"] },
            { "an include guard", ["#ifndef G\n#define G\n#endif\n"] },
            { "a constant defined again", ["#define N 1\n#undef N\n#define N 2\n#define SQ(x) ((x)*(x))\nSQ(N);"] },
            { "a define in a comment", ["// #define A(x) A(x x)\n/*\n#define A(x) A(x x)\n*/\nA(y);"] },
            { "one helper with two bodies", ["#ifdef HQ\n#define SQ(x) ((x)*(x))\n#else\n#define SQ(x) (x*x)\n#endif\nSQ(SQ(a));"] },
            { "one helper in two texts", ["#define SQ(x) ((x)*(x))\nSQ(a);", "#define SQ(x) ((x)*(x))\nSQ(b);"] },
            { "a long line of ordinary code", ["#define SQ(x) ((x)*(x))\n" + new string('+', 100_000) + "SQ(a);"] },
        };

    [Theory]
    [MemberData(nameof(Harmless))]
    public void KeepsAMacroThatEnds(string what, string[] codes) => Assert.True(new GodotShaderMacros().FindRunaway(codes) is null, what);

    [Fact]
    public void NamesTheTextWithTheLineThatGrows() =>
        Assert.Equal(2, new GodotShaderMacros().FindRunaway(["int a;", Lines(40, i => $"#define D{i}(x) x x"), Nested(40)]));

    // Which body Godot uses hangs on conditions that are not read, so the line grows by each.
    [Theory]
    [InlineData("#define A(x) x\n#define A(x) x x", " y y y ")]
    [InlineData("#define A(x) x x\n#define A(x) x x", " y y ")]
    [InlineData("#define A(x) (x)\n#define A(x, y) x x y y y", "A(y)")]
    [InlineData("#define A(x) x x\n#define A(x, y) x y", " y y ")]
    [InlineData("#define A(x) x\n#define A(y) (y)", " (y) ")]
    public void ExpandsANameWithSeveralBodies(string code, string expected) => Assert.Equal(expected, GodotShaderMacros.Expand([code], "A(y)"));

    [Fact]
    public void SharesItsWorkBetweenSetsOfTexts()
    {
        string[] codes = ["#define SQ(x) ((x)*(x))\nSQ(a);"];
        var macros = new GodotShaderMacros(maxGrowth: 1000, maxWork: 100);
        Assert.Null(macros.FindRunaway(codes));
        Assert.Equal(0, macros.FindRunaway(codes));
    }

    // " ((a)*(a)) ;" is 6 characters longer than "SQ(a);", and the define's own body does not grow.
    [Theory]
    [InlineData(6, false)]
    [InlineData(5, true)]
    public void RefusesALineThatGrowsPastTheLimit(int limit, bool refused) =>
        Assert.Equal(refused, new GodotShaderMacros(limit, maxWork: 1000).FindRunaway(["#define SQ(x) ((x)*(x))\nSQ(a);"]) is not null);

    // The define's body is searched (9), the line (6), then the new line in this pass and the next (12 each), one more for each
    // search, and the filled body (9) and the new line (12) are copied.
    [Theory]
    [InlineData(64, false)]
    [InlineData(63, true)]
    public void RefusesMoreWorkThanTheLimit(long limit, bool refused) =>
        Assert.Equal(refused, new GodotShaderMacros(maxGrowth: 1000, limit).FindRunaway(["#define SQ(x) ((x)*(x))\nSQ(a);"]) is not null);

    // With no parameter written twice, no second parameter and no ##, a line grows by the bodies alone and is not expanded.
    [Fact]
    public void ExpandsNothingWhenNoDefineCanMultiply() =>
        Assert.Null(new GodotShaderMacros(maxGrowth: 0, maxWork: 0).FindRunaway(["#define A(x) A(x)\n#define N 1\nA(N);"]));

    private static string Lines(int count, Func<int, string> line) => string.Concat(Enumerable.Range(0, count).Select(i => line(i) + "\n"));

    private static string Chain(int count) => Lines(count, i => $"#define F{i}(x) F{i + 1}(x x)");

    private static string Nested(int count) => Enumerable.Range(0, count).Aggregate("y", (inner, i) => $"D{i}({inner})") + ";";
}
