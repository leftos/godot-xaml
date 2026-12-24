using System;
using System.IO;
using System.Linq;
using GodotXaml.Addon;
using GodotXaml.Core.Xscn;

namespace GodotXaml.AddonChecks;

// The checks of the strings a VisualShader's code is made of: with scripts off each is judged by the rule for it, since
// Godot joins them before it reads the includes (XscnPreviewVisualShaders).
public partial class Checks
{
    private const string VisGlobal = "VisualShaderNodeGlobalExpression";
    private const string VisExpression = "VisualShaderNodeExpression";
    private const string VisIncludeSafe = "#include \"" + StrShaderInclude + "\"\n";
    private const string VisIncludeEvil = StrInclude + "\n";
    private const string VisQuote = "it holds a double quote";
    private const string VisNotName = "it is not a plain name";
    private const string VisNotPorts = "it is not a list of ports as Godot writes one";
    private const string VisNotEnum = "an enum name in it holds a double quote, a backslash, #, * or a line break";
    private const string VisNotText = "it is not text";
    private const string VisHolds = "it holds text or a resource inside a list or dictionary";
    private const string VisTwice = "a global expression with a port has its text written twice";
    private const string VisOutside = "a double quote stands outside a plain #include line";
    private const string VisWhole = "a group's #include must be a whole path";

    // C302: a visual shader as Godot writes one is kept, a global expression that includes a clean file among them.
    private static string APreviewKeepsAVisualShaderGodotWrites()
    {
        string scenes = Path.Combine(VisFixtures, "scenes");
        string converted = File.ReadAllText(Path.Combine(VisFixtures, "converted", "visual_shader_nodes.xres"));
        string[] files = Directory.GetFiles(scenes, "visual_shader_*.tres");
        return Failures([
            files.Length > 0 ? "" : $"{scenes} holds no visual shader",
            .. files.Select(file => StrTextFailure(Path.GetFileName(file), File.ReadAllText(file))),
            StrDocumentFailure(
                "an .xres, whose properties are in another order",
                XscnLoading.ToTscn(XscnParser.Parse(converted, XscnDocumentKind.Resource, XscnMetadata.Value).Document, PreviewPath).Document,
                BuiltPreviewPath
            ),
            StrSafePreview("a whole preview", VisWholePreview),
            StrTextFailure("a global expression with a clean include", VisGlobalDocument(VisIncludeSafe)),
            StrTextFailure(
                "code with an enum hint",
                ReachSubResource("VisualShader", StrLine("code", "shader_type canvas_item;\nuniform int x : hint_enum(\"a\", \"b\");\n"))
            ),
        ]);
    }

    // C303: an include in a global expression is judged in both its homes, a comment or a later write hiding none.
    private static string APreviewJudgesTheIncludesOfAGlobalExpression()
    {
        const string held = OutFolder + "visual_shader.tres";
        const string clean = "float f() { return 1.0; }";
        string twoWrites = VisDocument(
            VisSub(VisGlobal, "N2", StrLine("expression", clean)),
            VisNodeLines("nodes/fragment/2/", VisIncludeEvil) + StrLine("nodes/fragment/2/expression", clean)
        );
        string referenced =
            "[gd_resource type=\"VisualShader\" format=3]\n\n"
            + VisSub(VisGlobal, "N2", StrLine("expression", VisIncludeEvil))
            + "[resource]\n"
            + VisNodeLines("nodes/fragment/2/", VisIncludeEvil);
        return Failures(
            StrTextFailure("an include of a script", VisGlobalDocument(VisIncludeEvil), VisBothHomes(VisIncludeFailure)),
            StrTextFailure("an include after an open comment", VisGlobalDocument("/*\n" + VisIncludeEvil), VisBothHomes(VisIncludeFailure)),
            StrTextFailure("two writes, the last one clean", twoWrites, VisIncludeFailure("sub-resource V", "nodes/fragment/2/expression")),
            StrTextFailure(
                "a visual shader's own code",
                ReachSubResource("VisualShader", StrLine("code", VisIncludeEvil)),
                VisIncludeFailure("sub-resource R", "code")
            ),
            WithOutFile(
                held,
                referenced,
                () =>
                    StrDocumentFailure(
                        "a referenced visual shader",
                        ReferencedDocument(held, "VisualShader"),
                        held,
                        VisIncludeFailure("sub-resource N2", "expression", held),
                        VisIncludeFailure("the resource", "nodes/fragment/2/expression", held)
                    )
            )
        );
    }

    // C304: a global expression that has a port, a quote outside an include line, or a home the document does not show is
    // refused, whatever it includes.
    private static string APreviewRefusesAGlobalExpressionItCannotAnswerFor()
    {
        const string held = OutFolder + "global_expression.tres";
        string own = $"[gd_resource type=\"{VisGlobal}\" format=3]\n\n[resource]\n" + StrLine("expression", VisIncludeSafe);
        string external =
            $"[gd_scene format=3]\n\n[ext_resource type=\"{VisGlobal}\" path=\"{held}\" id=\"1_n\"]\n\n"
            + VisSub("VisualShader", "V", "nodes/fragment/2/node = ExtResource(\"1_n\")\n" + StrLine("nodes/fragment/2/expression", VisIncludeSafe))
            + VisHolder;
        string sharedId =
            "[gd_scene format=3]\n\n"
            + VisSub(VisExpression, "N2", StrLine("expression", ""))
            + VisSub(VisGlobal, "N2", StrLine("expression", VisIncludeSafe))
            + VisSub("VisualShader", "V", VisNodeLines("nodes/fragment/2/", VisIncludeSafe))
            + VisHolder;
        return Failures(
            StrTextFailure("an include and a port", VisGlobalDocument(VisIncludeSafe, "0,0,q;"), VisBothHomes(VisJoined(VisTwice))),
            StrTextFailure("a port and no quote", VisGlobalDocument("float x;", "0,0,q;"), VisBothHomes(VisJoined(VisTwice))),
            StrTextFailure("a quote in a comment", VisGlobalDocument("// \"a\"\n"), VisBothHomes(VisJoined(VisOutside))),
            WithOutFile(
                held,
                own.Replace(StrLine("expression", VisIncludeSafe), "", StringComparison.Ordinal),
                () => StrTextFailure("a node in another file", external, VisNameFailure("sub-resource V", "nodes/fragment/2/expression"))
            ),
            WithOutFile(
                held,
                own,
                () =>
                    StrDocumentFailure(
                        "a global expression that is its own file",
                        ReferencedDocument(held, "Resource"),
                        held,
                        VisFailure("the resource", "expression", VisQuote, held)
                    )
            ),
            StrTextFailure(
                "a global expression no shader names",
                ReachSubResource(VisGlobal, StrLine("expression", VisIncludeSafe)),
                VisFailure("sub-resource R", "expression", VisQuote)
            ),
            StrTextFailure(
                "an id two sub-resources have",
                sharedId,
                VisFailure("sub-resource N2", "expression", VisQuote),
                VisNameFailure("sub-resource V", "nodes/fragment/2/input_ports"),
                VisNameFailure("sub-resource V", "nodes/fragment/2/output_ports"),
                VisNameFailure("sub-resource V", "nodes/fragment/2/expression")
            )
        );
    }

    // C305: a property name Godot does not write in a visual shader is refused, since two spellings can reach one node.
    private static string APreviewRefusesAVisualShaderNameGodotDoesNotWrite()
    {
        string[] refused =
        [
            "nodes/fragment/02/output_ports",
            "nodes/fragment/2x/output_ports",
            "nodes/fragment/4294967298/output_ports",
            "nodes/bogus/2/expression",
            "nodes/fragment/2/expression/x",
            "nodes/fragment/+2/node",
            "varyings/a b",
            "preview_params/a b",
        ];
        return Failures([
            .. refused.Select(name =>
                StrTextFailure(name, ReachSubResource("VisualShader", $"\"{name}\" = \"0,0\"\n"), VisNameFailure("sub-resource R", name))
            ),
            StrTextFailure("a varying", ReachSubResource("VisualShader", "varyings/v0 = \"0,0\"\n")),
        ]);
    }

    // C306: each value of a visual shader's node is judged by what Godot makes of it.
    private static string APreviewJudgesTheValuesOfAVisualShadersNodes()
    {
        const string parameter = "VisualShaderNodeIntParameter";
        const string text = "[gd_scene format=3]\n\n[sub_resource type=\"Resource\" id=\"n\"]\n";
        (string What, string Type, string Property, string Value, string Refusal)[] rows =
        [
            ("a name with a space", parameter, "parameter_name", "&\"a b\"", VisNotName),
            ("a name with a quote", parameter, "parameter_name", "&\"a\\\"b\"", VisNotName),
            ("an empty name", parameter, "parameter_name", "&\"\"", ""),
            ("a name not chosen", parameter, "parameter_name", "&\"[None]\"", ""),
            ("a name", parameter, "parameter_name", "&\"albedo\"", ""),
            ("enum names", parameter, "enum_names", "PackedStringArray(\"a\", \"b c\")", ""),
            ("an enum name with a hash", parameter, "enum_names", "PackedStringArray(\"a\", \"#b\")", VisNotEnum),
            ("enum names in an array", parameter, "enum_names", "[\"a\"]", VisNotText),
            ("metadata with text", parameter, "metadata/x", "[\"a\"]", VisHolds),
            ("metadata with numbers", parameter, "metadata/x", "[1, 2]", ""),
            ("input values", parameter, "default_input_values", "[0, 0.0, 1, Vector3(0, 0, 0)]", ""),
            ("a quoted word", "VisualShaderNodeComment", "description", "\"a \\\"b\\\" c\"", VisQuote),
        ];
        const string ports = "nodes/fragment/2/input_ports";
        (string What, string Value, string Refusal)[] portRows =
        [
            ("ports", "\"0,0,a;\"", ""),
            ("a port name with a space", "\"0,0,a b;\"", VisNotPorts),
            ("a port with no name", "\"0,0;\"", VisNotPorts),
            ("a port with no number", "\"x,0,a;\"", VisNotPorts),
            ("ports that are a resource", "SubResource(\"N2\")", VisNotText),
        ];
        return Failures([
            .. portRows.Select(row =>
                StrTextFailure(
                    row.What,
                    VisDocument(VisSub(VisExpression, "N2", ""), $"{VisNodeTwo}{ports} = {row.Value}\n"),
                    row.Refusal.Length == 0 ? [] : [VisFailure("sub-resource V", ports, row.Refusal)]
                )
            ),
            .. rows.Select(row =>
                StrTextFailure(
                    row.What,
                    ReachSubResource(row.Type, $"{row.Property} = {row.Value}\n"),
                    row.Refusal.Length == 0 ? [] : [VisFailure("sub-resource R", row.Property, row.Refusal)]
                )
            ),
            StrTextFailure(
                "an expression that is a resource",
                text
                    + StrLine("resource_name", "// */ " + VisIncludeEvil)
                    + "\n"
                    + VisSub(VisExpression, "E", "expression = SubResource(\"n\")\n")
                    + VisHolder.Replace("\"V\"", "\"E\"", StringComparison.Ordinal),
                VisFailure("sub-resource E", "expression", VisNotText)
            ),
        ]);
    }

    // C307: a path or a directive split over strings that are each harmless is refused by the strings.
    private static string APreviewRefusesAnIncludeSplitOverStrings()
    {
        const string climb = "nodes/fragment/3/expression";
        const string first = "nodes/fragment/2/expression";
        const string continued = "#include \"res://checks/cases/\\\n../../preview_str_evil.gd\"";
        string parameter = VisSub("VisualShaderNodeTexture2DParameter", "P", "parameter_name = &\"x.gd\"\n");
        string enumerated = "parameter_name = &\"x\\n#include \"\nenum_names = PackedStringArray(\"p/x.gd\\\" // \\\"\")\n";
        return Failures(
            StrTextFailure(
                "two expressions",
                VisTwoDocument(VisExpression, "#include \"" + CasesPath, "preview_str_evil.gd\""),
                VisFailure("sub-resource N2", "expression", VisQuote),
                VisFailure("sub-resource N3", "expression", VisQuote),
                VisFailure("sub-resource V", first, VisQuote),
                VisFailure("sub-resource V", climb, VisQuote)
            ),
            StrTextFailure(
                "two global expressions",
                VisTwoDocument(VisGlobal, "\n#include \"", "/../checks/cases/preview_str_evil.gd\"\n"),
                VisFailure("sub-resource N2", "expression", VisOutside),
                VisFailure("sub-resource N3", "expression", VisOutside),
                VisFailure("sub-resource V", first, VisOutside),
                VisFailure("sub-resource V", climb, VisOutside)
            ),
            StrTextFailure("a line continuation", VisGlobalDocument(continued), VisBothHomes(VisJoined(VisOutside))),
            StrTextFailure(
                "a port named as a comment",
                VisNodeDocument(VisExpression, "/* a\n" + VisIncludeEvil + "/**/", "0,0,/* a;"),
                VisFailure("sub-resource N2", "expression", VisQuote),
                VisFailure("sub-resource V", "nodes/fragment/2/output_ports", VisNotPorts),
                VisFailure("sub-resource V", first, VisQuote)
            ),
            StrTextFailure(
                "a texture named as a file",
                VisNodeDocument(VisExpression, "#include \"res://p/tex\"", "")
                    .Replace("[gd_scene format=3]\n\n", "[gd_scene format=3]\n\n" + parameter, StringComparison.Ordinal),
                VisFailure("sub-resource P", "parameter_name", VisNotName),
                VisFailure("sub-resource N2", "expression", VisQuote),
                VisFailure("sub-resource V", first, VisQuote)
            ),
            StrTextFailure(
                "an enum name that is a path",
                ReachSubResource("VisualShaderNodeIntParameter", enumerated),
                VisFailure("sub-resource R", "parameter_name", VisNotName),
                VisFailure("sub-resource R", "enum_names", VisNotEnum)
            )
        );
    }

    // C308: a VisualShaderGroup, which Godot 4.7 does not have, is judged as a shader is, and its includes are whole paths.
    private static string APreviewJudgesAVisualShaderGroup()
    {
        if (!FourEightRuns())
        {
            return "";
        }

        const string relative = "#include \"preview_str_safe.gdshaderinc\"\n";
        const string climbing = "#include \"a b/x:/../c.gdshaderinc\"\n";
        string enumerated = VisSub("VisualShaderNodeIntParameter", "P", "parameter_name = &\"p\"\nenum_names = PackedStringArray(\"*/\", \"//\")\n");
        return Failures(
            StrTextFailure("a whole path", VisGroupDocument(VisIncludeSafe)),
            StrTextFailure("a relative path", VisGroupDocument(relative), VisGroupHomes(VisJoined(VisWhole))),
            StrTextFailure("a path that simplifies to a relative one", VisGroupDocument(climbing), VisGroupHomes(VisJoined(VisWhole))),
            StrTextFailure("a script", VisGroupDocument(VisIncludeEvil), VisGroupHomes(VisIncludeFailure)),
            StrTextFailure(
                "an expression at place 0 and one at place 1",
                "[gd_scene format=3]\n\n"
                    + VisSub(VisExpression, "N2", "")
                    + VisSub(VisExpression, "N3", "")
                    + VisSub(
                        "VisualShaderGroup",
                        "V",
                        VisNodeLines("nodes/0/", "")
                            + "nodes/0/size = Vector2(1, 1)\n"
                            + VisNodeLines("nodes/1/", "", number: 3)
                            + "nodes/1/size = Vector2(1, 1)\n"
                    )
                    + VisHolder
            ),
            StrTextFailure(
                "a comment an enum name closes",
                VisGroupDocument("#include /*").Replace("[gd_scene format=3]\n\n", "[gd_scene format=3]\n\n" + enumerated, StringComparison.Ordinal),
                VisFailure("sub-resource P", "enum_names", VisNotEnum)
            ),
            StrTextFailure("the group Godot writes", File.ReadAllText(Path.Combine(VisFixtures, "tscn48", "visual_shader_group.tres"))),
            StrTextFailure(
                "a parameter's old name in a group",
                "[gd_scene format=3]\n\n"
                    + VisSub("Resource", "n", StrLine("resource_name", "// */ " + VisIncludeEvil + "//"))
                    + VisSub("VisualShaderNodeFloatParameter", "A", "uniform_name = \"a /*\"\n")
                    + VisSub("VisualShaderNodeFloatParameter", "B", "uniform_name = SubResource(\"n\")\n")
                    + VisSub("VisualShaderNodeGroupOutput", "O", "")
                    + VisSub(
                        "VisualShaderGroup",
                        "V",
                        "nodes/2/node = SubResource(\"A\")\nnodes/3/node = SubResource(\"B\")\nnodes/4/node = SubResource(\"O\")\n"
                    )
                    + VisHolder,
                VisFailure("sub-resource A", "uniform_name", VisNotName),
                VisFailure("sub-resource B", "uniform_name", VisNotText)
            )
        );
    }

    // C309: a resource is refused on every property of a visual shader's sections but those that hold one, since Godot
    // makes text of it, its unescaped name first.
    private static string APreviewRefusesAResourceAsAVisualShadersText()
    {
        const string parameter = "VisualShaderNodeFloatParameter";
        const string resource = "SubResource(\"n\")";
        const string external = "ExtResource(\"1_t\")";
        (string What, string Type, string Property, string Value, string Refusal)[] rows =
        [
            ("a parameter's old name", parameter, "uniform_name", "\"albedo\"", ""),
            ("a parameter's old name with a space", parameter, "uniform_name", "\"a b\"", VisNotName),
            ("a parameter's old name that is a resource", parameter, "uniform_name", resource, VisNotText),
            ("a title that is a resource", "VisualShaderNodeFrame", "title", resource, VisNotText),
            ("an unknown property that is a resource", parameter, "unknown_name", resource, VisNotText),
            ("an unknown property that is a file", parameter, "unknown_name", external, VisNotText),
            ("an unknown property that is a path", parameter, "unknown_name", "Resource(\"res://preview_vis_absent.json\")", VisNotText),
            ("a texture", "VisualShaderNodeTexture", "texture", external, ""),
            ("metadata that is a resource", parameter, "metadata/x", resource, ""),
            ("a preview value", "VisualShader", "preview_params/x", "\"Resource(\\\"res://icon.png\\\")\"", ""),
        ];
        return Failures([
            .. rows.Select(row =>
                StrTextFailure(
                    row.What,
                    $"[gd_scene format=3]\n\n[ext_resource type=\"Resource\" path=\"{PreviewPlainPath}\" id=\"1_t\"]\n\n"
                        + VisSub("Resource", "n", "")
                        + VisSub(row.Type, "V", $"{row.Property} = {row.Value}\n")
                        + VisHolder,
                    row.Refusal.Length == 0 ? [] : [VisFailure("sub-resource V", row.Property, row.Refusal)]
                )
            ),
        ]);
    }

    // C310: what a shader writes on a node is refused unless a node whose class has it is already there: Godot 4.7 casts
    // the node without a check, so with none there the editor would crash. It adds no node at a place below 2, as 4.8 does.
    private static string APreviewRefusesAPropertyOfANodeThatIsNotThere()
    {
        const string size = "nodes/fragment/2/size";
        const string sized = size + " = Vector2(1, 1)\n";
        string nodes =
            VisSub(VisExpression, "N2", "") + VisSub("VisualShaderNodeFloatConstant", "N3", "") + VisSub("VisualShaderNodeFrame", "N4", "");
        const string constant = "nodes/fragment/2/node = SubResource(\"N3\")\n";
        const string frame = "nodes/fragment/2/node = SubResource(\"N4\")\n";
        string firstNode = VisNodeLines("nodes/fragment/1/", "") + "nodes/fragment/1/size = Vector2(1, 1)\n";
        string external =
            $"[gd_scene format=3]\n\n[ext_resource type=\"{VisExpression}\" path=\"{PreviewPlainPath}\" id=\"1_n\"]\n\n"
            + VisSub("VisualShader", "V", "nodes/fragment/2/node = ExtResource(\"1_n\")\n" + sized)
            + VisHolder;
        (string What, string Lines, string[] Names)[] rows =
        [
            ("no node", sized, [size]),
            ("a node written later", sized + VisNodeTwo, [size]),
            ("a node with no size", constant + sized, [size]),
            ("a second node with no size", VisNodeTwo + sized + constant, [size]),
            ("a place only Godot 4.8 adds a node at", firstNode, FourEightRuns() ? [] : VisNodeKeys("nodes/fragment/1/")),
            (
                "a frame, which has a size alone",
                frame + sized + StrLine("nodes/fragment/2/input_ports", "") + StrLine("nodes/fragment/2/expression", ""),
                ["nodes/fragment/2/input_ports", "nodes/fragment/2/expression"]
            ),
            ("the order Godot writes", VisNodeLines("nodes/fragment/2/", "") + sized, []),
        ];
        return Failures([
            .. rows.Select(row =>
                StrTextFailure(row.What, VisDocument(nodes, row.Lines), [.. row.Names.Select(name => VisNameFailure("sub-resource V", name))])
            ),
            StrTextFailure("a node in another file", external, VisNameFailure("sub-resource V", size)),
        ]);
    }

    // C311: a node that a script property anywhere in the document names is no node of the shader: the strip takes it out
    // and leaves null at its place.
    private static string APreviewRefusesAPropertyOfANodeAScriptPropertyNames()
    {
        const string script = "script = SubResource(\"N2\")\n";
        string bundled = VisSub(
            "PackedScene",
            "B",
            "_bundled = " + Bundled("\"Root\", \"Node\", \"script\"", "SubResource(\"N2\")", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0") + "\n"
        );
        string[] refused = [.. VisNodeKeys("nodes/fragment/2/").Select(name => VisNameFailure("sub-resource V", name))];
        return Failures(
            StrTextFailure("the script of a resource", VisScriptedDocument(VisSub("Resource", "x", script), ""), refused),
            StrTextFailure("the script of a node", VisScriptedDocument("", "") + script, refused),
            StrTextFailure("the script of the shader itself", VisScriptedDocument("", script), refused),
            StrTextFailure("the script of a node a _bundled holds", VisScriptedDocument(bundled, ""), refused),
            StrTextFailure(
                "a global expression",
                VisGlobalDocument(VisIncludeSafe) + script,
                [
                    VisFailure("sub-resource N2", "expression", VisQuote),
                    .. VisNodeKeys("nodes/fragment/2/")[..3].Select(name => VisNameFailure("sub-resource V", name)),
                ]
            ),
            StrTextFailure(
                "a script that names another sub-resource",
                VisScriptedDocument(VisSub("Resource", "n", "") + VisSub("Resource", "x", "script = SubResource(\"n\")\n"), "")
            )
        );
    }

    // An expression as Godot writes one, with a size, beside other sub-resources and before other lines of the shader.
    private static string VisScriptedDocument(string subResources, string lines) =>
        VisDocument(
            VisSub(VisExpression, "N2", StrLine("expression", "")) + subResources,
            VisNodeLines("nodes/fragment/2/", "") + "nodes/fragment/2/size = Vector2(1, 1)\n" + lines
        );

    // The keys that only some nodes have, in the order VisNodeLines writes them, then the size.
    private static string[] VisNodeKeys(string prefix) => [prefix + "input_ports", prefix + "output_ports", prefix + "expression", prefix + "size"];

    private const string VisNodeTwo = "nodes/fragment/2/node = SubResource(\"N2\")\n";

    private static string VisFixtures => Path.GetFullPath(Path.Combine(Globalized("res://"), "..", "tests", "fixtures"));

    private static string VisNameFailure(string place, string name) =>
        $"{BuiltPreviewPath}: {place} has a property {name}, which Godot does not write in a visual shader; {AllowScriptsHint}";

    // A ColorRect whose material's shader is a visual shader with a constant wired to its output.
    private static string VisWholePreview =>
        $"<ColorRect {PreviewWorldNamespace} Name=\"Root\" Material=\"{{M}}\">\n  <x:Resources>\n"
        + "    <VisualShaderNodeColorConstant x:Key=\"C\" />\n    <VisualShader x:Key=\"S\">\n"
        + "      <x:Prop Name=\"mode\" Value=\"1\" />\n"
        + "      <x:Prop Name=\"nodes/fragment/2/node\" Value=\"{C}\" />\n"
        + "      <x:Prop Name=\"nodes/fragment/2/position\" Value=\"Vector2(0, 0)\" />\n"
        + "      <x:Prop Name=\"nodes/fragment/connections\" Value=\"PackedInt32Array(2, 0, 0, 0)\" />\n"
        + "    </VisualShader>\n    <ShaderMaterial x:Key=\"M\" Shader=\"{S}\" />\n  </x:Resources>\n</ColorRect>\n";

    private const string VisHolder = "[node name=\"Root\" type=\"Node\"]\nmetadata/r = SubResource(\"V\")\n";

    private static string VisSub(string type, string id, string lines) => $"[sub_resource type=\"{type}\" id=\"{id}\"]\n{lines}\n";

    // The sub-resources, then a visual shader V with the lines.
    private static string VisDocument(string subResources, string lines) =>
        "[gd_scene format=3]\n\n" + subResources + VisSub("VisualShader", "V", lines) + VisHolder;

    // What Godot writes of a node with ports in its parent: the node is the sub-resource N and its number.
    private static string VisNodeLines(string prefix, string expression, string outputs = "", int number = 2) =>
        $"{prefix}node = SubResource(\"N{number}\")\n"
        + StrLine(prefix + "input_ports", "")
        + StrLine(prefix + "output_ports", outputs)
        + StrLine(prefix + "expression", expression);

    private static string VisNodeDocument(string type, string expression, string outputs) =>
        VisDocument(VisSub(type, "N2", StrLine("expression", expression)), VisNodeLines("nodes/fragment/2/", expression, outputs));

    private static string VisGlobalDocument(string expression, string outputs = "") => VisNodeDocument(VisGlobal, expression, outputs);

    private static string VisTwoDocument(string type, string first, string second) =>
        VisDocument(
            VisSub(type, "N2", StrLine("expression", first)) + VisSub(type, "N3", StrLine("expression", second)),
            VisNodeLines("nodes/fragment/2/", first) + VisNodeLines("nodes/fragment/3/", second, number: 3)
        );

    private static string VisGroupDocument(string expression) =>
        "[gd_scene format=3]\n\n"
        + VisSub(VisGlobal, "N2", StrLine("expression", expression))
        + VisSub("VisualShaderGroup", "V", VisNodeLines("nodes/2/", expression))
        + VisHolder;

    // The message for each home of the global expression: the node's own text and its parent's.
    private static string[] VisBothHomes(Func<string, string, string> message) =>
        [message("sub-resource N2", "expression"), message("sub-resource V", "nodes/fragment/2/expression")];

    private static string[] VisGroupHomes(Func<string, string, string> message) =>
        [message("sub-resource N2", "expression"), message("sub-resource V", "nodes/2/expression")];

    private static Func<string, string, string> VisJoined(string what) => (place, property) => VisFailure(place, property, what);

    private static string VisIncludeFailure(string place, string property) => VisIncludeFailure(place, property, BuiltPreviewPath);

    private static string VisIncludeFailure(string place, string property, string location) =>
        StrMessage(location, place, $"text in {property}", "#include", $"{StrScript} is a script; {AllowScriptsHint}");

    private static string VisFailure(string place, string property, string what, string location = BuiltPreviewPath) =>
        $"{location}: {place} has a value in {property} that a visual shader would join into code the preview cannot check: {what}; "
        + AllowScriptsHint;
}
