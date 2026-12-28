using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GodotXaml.Addon;
using GodotXaml.Core.Tscn;

namespace GodotXaml.AddonChecks;

// The checks of what a scripts-off preview refuses since Godot would hang or crash on it. Each judges a document through the
// preview's own judge and lets Godot build none of them, so a missing refusal is a failed check and no hang.
public partial class Checks
{
    private const string HangConnections = "nodes/fragment/connections";
    private const string HangFile = OutFolder + "hang.tres";

    // C355: a visual shader whose connections form a ring is refused in every home, and every other set of them is kept.
    private static string APreviewRefusesARingInAVisualShader()
    {
        (string What, string Quads)[] refused =
        [
            ("a node wired to itself", "2, 0, 2, 0"),
            ("two nodes", "2, 0, 3, 0, 3, 0, 2, 0"),
            ("three nodes", "2, 0, 3, 0, 3, 0, 4, 0, 4, 0, 2, 0"),
            ("three nodes with a tail to the output", "2, 0, 3, 0, 3, 0, 4, 0, 4, 0, 2, 0, 4, 0, 0, 0"),
            ("a ring beside the output's chain", "2, 0, 0, 0, 5, 0, 6, 0, 6, 0, 5, 0"),
        ];
        (string What, string Quads)[] kept =
        [
            ("a node to the output", "2, 0, 0, 0"),
            ("a chain", "2, 0, 3, 0, 3, 0, 0, 0"),
            ("a diamond", "2, 0, 3, 0, 2, 0, 4, 0, 3, 0, 5, 0, 4, 0, 5, 1, 5, 0, 0, 0"),
            ("two ports of one pair", "2, 0, 3, 0, 2, 0, 3, 1"),
            ("a connection written twice", "2, 0, 3, 0, 2, 0, 3, 0"),
            ("no connection", ""),
            ("a size Godot ignores", "2, 0, 3, 0, 3, 0, 2, 0, 1"),
            ("a long chain", string.Join(", ", Enumerable.Range(2, 50_000).Select(i => $"{i}, 0, {i + 1}, 0"))),
        ];
        return Failures([
            .. refused.Select(row => StrTextFailure(row.What, HangShader(HangQuads(row.Quads)), HangRing("sub-resource R", HangConnections))),
            .. kept.Select(row => StrTextFailure(row.What, HangShader(HangQuads(row.Quads)))),
            StrTextFailure(
                "a ring over two writes",
                HangShader(HangQuads("2, 0, 3, 0") + HangQuads("3, 0, 2, 0")),
                HangRing("sub-resource R", HangConnections)
            ),
            StrTextFailure(
                "a ring only when two functions are one",
                HangShader(HangQuads("2, 0, 3, 0") + HangQuads("3, 0, 2, 0", "nodes/vertex/connections"))
            ),
            StrTextFailure(
                "an array that is not packed",
                HangShader(HangConnections + " = [2, 0, 3, 0]\n"),
                $"{BuiltPreviewPath}: sub-resource R has a value in {HangConnections} that is not a packed int array; {AllowScriptsHint}"
            ),
            HangOtherHomesFailure(),
            HangGroupFailure(),
        ]);
    }

    // The ring in a file the document references and in a resource a built-in scene uses.
    private static string HangOtherHomesFailure()
    {
        string ring = HangQuads("2, 0, 2, 0");
        string bundled =
            "[gd_scene format=3]\n\n"
            + VisSub("VisualShader", "V", ring)
            + VisSub(
                "PackedScene",
                "B",
                "_bundled = " + Bundled("\"Root\", \"Node\", \"metadata/r\"", "SubResource(\"V\")", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0") + "\n"
            )
            + VisHolder.Replace("\"V\"", "\"B\"", StringComparison.Ordinal);
        return Failures(
            WithOutFile(
                HangFile,
                "[gd_resource type=\"VisualShader\" format=3]\n\n[resource]\n" + ring,
                () =>
                    StrDocumentFailure(
                        "a referenced file",
                        ReferencedDocument(HangFile, "VisualShader"),
                        HangFile,
                        HangRing("the resource", HangConnections, HangFile)
                    )
            ),
            StrTextFailure("a built-in scene's shader", bundled, HangRing("sub-resource V", HangConnections))
        );
    }

    // The one graph of a VisualShaderGroup, which Godot 4.7 does not have.
    private static string HangGroupFailure()
    {
        const string connections = "nodes/connections";
        return !FourEightRuns()
            ? ""
            : Failures(
                StrTextFailure(
                    "a group's ring",
                    ReachSubResource("VisualShaderGroup", HangQuads("2, 0, 3, 0, 3, 0, 2, 0", connections)),
                    HangRing("sub-resource R", connections)
                ),
                StrTextFailure("a group's chain", ReachSubResource("VisualShaderGroup", HangQuads("2, 0, 3, 0", connections)))
            );
    }

    // C356: a mode Godot reads outside its list, and before 4.8 a drawing its SVG reader can crash on, is refused.
    private static string APreviewRefusesAModeOrADrawingThatCrashesGodot()
    {
        (string Property, string Value)[] refused =
        [
            ("modes/blend", "-1"),
            ("modes/blend", "4294967295"),
            ("modes/blend", "2147483648"),
            ("modes/blend", "-1.0"),
            ("modes/blend", "\"-1\""),
            ("modes/cull", "-1"),
            ("modes/depth_test", "-2"),
            ("modes/nothing", "-1"),
            ("stencil_modes/compare", "-1"),
        ];
        (string Property, string Value)[] kept =
        [
            ("modes/blend", "0"),
            ("modes/blend", "5"),
            ("modes/blend", "99"),
            ("modes/blend", "2147483647"),
            ("stencil_modes/compare", "3"),
        ];
        return Failures([
            .. refused.Select(row =>
                StrTextFailure(
                    $"{row.Property} = {row.Value}",
                    HangShader($"{row.Property} = {row.Value}\n"),
                    $"{BuiltPreviewPath}: sub-resource R has a value in {row.Property} that Godot reads outside its list; {AllowScriptsHint}"
                )
            ),
            .. kept.Select(row => StrTextFailure($"{row.Property} = {row.Value}", HangShader($"{row.Property} = {row.Value}\n"))),
            HangDrawingFailure(),
        ]);
    }

    // A drawing that holds src in a resource and in a .image file: refused before 4.8 and kept from it on.
    private static string HangDrawingFailure()
    {
        const string crash = "has a drawing that holds the text src, on which Godot 4.7 can crash";
        string[] drawings = ["<svg><style>@font-face{src:url(a)}</style></svg>", "<svg><rect style=\"src:x\"/></svg>"];
        bool crashes = !FourEightRuns();
        return Failures([
            .. drawings.Select(text =>
                OpenedFailure("DPITexture", StrLine("_source", text), crashes ? [$"{OpenedPlace} {crash}; {AllowScriptsHint}"] : [])
            ),
            OpenedFailure("DPITexture", StrLine("_source", "<svg><rect id=\"SRC\"/></svg>")),
            WithNetworkImage(() =>
                Failures([.. drawings.Select(text => NetworkImageFailure("a drawing file", NetworkImageBytes("svg", text), crashes ? crash : null))])
            ),
        ]);
    }

    // C357: a macro that grows without a useful end is refused wherever its code stands, judged with the texts it meets alone.
    private static string APreviewRefusesARunawayMacro()
    {
        string bundled =
            VisSub("Shader", "R", StrLine("code", HangDoubling))
            + VisSub(
                "PackedScene",
                "B",
                "_bundled = " + Bundled("\"Root\", \"Node\", \"metadata/r\"", "SubResource(\"R\")", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0") + "\n"
            )
            + VisHolder.Replace("\"V\"", "\"B\"", StringComparison.Ordinal);
        string[] refused =
        [
            HangDoubling,
            HangLines(40, i => $"#define F{i}(x) F{i + 1}(x x)") + "F0(y);\n",
            HangDefines + HangUse,
            "#define A(x) B(x x)\n#define B(x) A(x x)\nA(y);\n",
            "#define J(a, b) a ## b\n#define AB(x) J(A, B)(x x)\nAB(y);\n",
            "#define A(x) A(x \\\n x)\nA(y);\n",
            "#define A(x, y) A(x, y)\nA(y y, y y);\n",
        ];
        string[] kept =
        [
            "#define SQ(x) ((x)*(x))\nfloat a = SQ(SQ(SQ(v)));\n",
            "#define MAX(a,b) ((a)>(b)?(a):(b))\nfloat a = MAX(MAX(a, b), MAX(c, d));\n",
            HangLines(30, i => $"#define H{i}(x) ((x)*(x))") + HangLines(30, i => $"a = H{i}(v);"),
            "#define PI2 (PI*2.0)\nfloat a = PI2;\n",
            "#define A A\nA;\n",
            "#ifndef G\n#define G\n#endif\n",
            "#define N 1\n#undef N\n#define N 2\nfloat a = N;\n",
            "#ifdef HQ\n#define SQ(x) ((x)*(x))\n#else\n#define SQ(x) (x*x)\n#endif\nfloat a = SQ(SQ(v));\n",
            "// #define A(x) A(x x)\n/*\n#define A(x) A(x x)\n*/\nA(y);\n",
        ];
        return Failures([
            .. refused.Select(code => StrTextFailure(Escaped(code), HangCode(code), HangMacro($"{BuiltPreviewPath}: sub-resource R"))),
            .. kept.Select(code => StrTextFailure(Escaped(code), HangCode(code))),
            StrTextFailure("a shader a built-in scene uses", "[gd_scene format=3]\n\n" + bundled, HangMacro($"{BuiltPreviewPath}: sub-resource R")),
            StrTextFailure(
                "code that includes its own document, which is not saved",
                HangCode("#include \"" + BuiltPreviewPath + "\"\n" + HangDoubling),
                HangMacro($"{BuiltPreviewPath}: sub-resource R")
            ),
            StrTextFailure("a global expression", VisGlobalDocument(HangDoubling), HangMacro($"{BuiltPreviewPath}: sub-resource N2")),
            StrTextFailure(
                "two global expressions",
                VisTwoDocument(VisGlobal, HangDefines, HangUse),
                HangMacro($"{BuiltPreviewPath}: sub-resource N3")
            ),
            HangMacroFilesFailure(),
        ]);
    }

    // The defines of a file count with what includes it, and with no other file of the preview.
    private static string HangMacroFilesFailure()
    {
        const string include = OutFolder + "hang.gdshaderinc";
        const string first = OutFolder + "hang_a.gdshader";
        const string second = OutFolder + "hang_b.gdshader";
        const string including = "#include \"" + include + "\"\n";
        const string square = "#define SQ(x) ((x)*(x))\nfloat a = SQ(SQ(v));\n";
        return Failures(
            HangFilesFailure("defines in an include", [(include, HangDefines), (first, including + HangUse)], [first], first),
            HangFilesFailure("the use in an include", [(include, HangUse), (first, HangDefines + including)], [first], include),
            HangFilesFailure(
                "an include only its second user makes grow",
                [
                    (include, "#define G(x) H(x)\n"),
                    (first, "#define H(x) x\n" + including + "G(y);\n"),
                    (second, "#define H(x) G(x x)\n" + including),
                ],
                [first, second],
                second
            ),
            HangFilesFailure("two files that never meet", [(first, HangDefines), (second, HangUse)], [first, second], refused: null),
            HangFilesFailure(
                "two files with a helper of one name",
                [(first, square), (second, square.Replace("((x)*(x))", "(x*x)", StringComparison.Ordinal))],
                [first, second],
                refused: null
            ),
            ShaWithFiles(
                [(include, HangDefines)],
                () =>
                    StrTextFailure(
                        "inline code with the defines in a file",
                        HangCode(including + HangUse),
                        HangMacro($"{BuiltPreviewPath}: sub-resource R")
                    )
            )
        );
    }

    // The strip of a scene that references the shaders refuses the file, or nothing.
    private static string HangFilesFailure(string what, (string Path, string Text)[] files, string[] shaders, string? refused) =>
        ShaWithFiles(
            files,
            () =>
            {
                TscnDocument document = ReferencedDocument(shaders[0], "Shader");
                TscnExtResource reference = document.ExtResources[0];
                return StrDocumentFailure(
                    what,
                    document with
                    {
                        ExtResources = [reference, .. shaders.Skip(1).Select((path, i) => reference with { Path = path, Id = $"{i + 2}_ref" })],
                    },
                    refused ?? "",
                    refused is null ? [] : [HangMacro(refused)]
                );
            }
        );

    private const string HangDoubling = "#define A(x) A(x x)\nA(y);\n";

    // Forty macros that each write their argument twice and name no other, and a line that nests them.
    private static string HangDefines => HangLines(40, i => $"#define D{i}(x) x x");

    private static string HangUse => Enumerable.Range(0, 40).Aggregate("y", (inner, i) => $"D{i}({inner})") + ";\n";

    private static string HangLines(int count, Func<int, string> line) => string.Concat(Enumerable.Range(0, count).Select(i => line(i) + "\n"));

    private static string HangCode(string code) => ReachSubResource("Shader", StrLine("code", code));

    private static string HangMacro(string named) => $"{named} has a macro that grows past what the preview checks; {AllowScriptsHint}";

    private static string HangShader(string lines) => ReachSubResource("VisualShader", lines);

    private static string HangQuads(string quads, string property = HangConnections) => $"{property} = PackedInt32Array({quads})\n";

    private static string HangRing(string place, string property, string location = BuiltPreviewPath) =>
        $"{location}: {place} has a ring in {property}, which Godot follows without end; {AllowScriptsHint}";
}
