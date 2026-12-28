using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Tscn;

namespace GodotXaml.AddonChecks;

// The proof, from Godot's side, that a preview with scripts off judges every path Godot asks for: a loader in front of all
// others notes each path while a document previews, and each one is among those the judge answered for.
public partial class Checks
{
    private const string ProofFolder = OutFolder + "proof/";

    // Stands for a document's own folder in its text and files, so that no two documents share a file Godot could have cached.
    private const string ProofHere = "~/";
    private const string ProofScript = ProofHere + "evil.gd";
    private const string ProofTexture = ProofHere + "evil.tres";
    private const string ProofClean = ProofHere + "clean.tres";
    private const string ProofFont = ProofHere + "font.tres";
    private const string ProofInclude = ProofHere + "clean.gdshaderinc";
    private const string ProofJson = ProofHere + "held.json";
    private const string ProofPng = ProofHere + "held.png";
    private const string ProofScene = ProofHere + "scene.tscn";
    private const string ProofNamed = ProofHere + "named.tres";
    private const string ProofCanvas = "shader_type canvas_item;\n";
    private const string ProofIncludesScript = "#include \"" + ProofScript + "\"\n";
    private const string ProofImage = "[img]" + ProofTexture + "[/img]";

    // As many as a scene tile takes to appear.
    private const int ProofFrames = 12;

    private int proofFolders;

    // A document in its own folder: the files it needs besides the ones every folder has, and its text.
    private sealed record ProofDocument(string What, string Text, params (string Path, string Text)[] Files)
    {
        // For a hostile document, the file Godot asks for when nothing stops it.
        internal string Hostile { get; init; } = "";

        // Whether the preview refuses the document, rather than stripping what is hostile in it.
        internal bool Refused { get; init; } = true;

        // For one stripped, the file only a stripped copy of which may load.
        internal string Original { get; init; } = "";

        // Why loading the hostile file runs no script, where it does not.
        internal string Silent { get; init; } = "";

        // The files Godot has to ask for, and how many in all, a stripped copy's path being no one's to know.
        internal string[] Asked { get; init; } = [];

        internal int Least { get; init; } = 1;
    }

    // What a preview gave: whether it has a root, whether the judge refused it, and the paths Godot asked for, without those of
    // the texts the load route wrote, and the judged paths.
    private sealed record ProofRun(bool Built, bool Refused, string Problems, string[] Noted, HashSet<string> Judged)
    {
        // Every path noted, the load route's own as well.
        internal int All { get; init; }

        // The documents' files Godot held in its cache as the preview began, for which it would not have asked again.
        internal string[] Cached { get; init; } = [];

        internal string[] Unjudged => [.. Noted.Where(path => !Judged.Contains(path))];
    }

    // Puts a recorder in front of Godot's loaders and collects the judged paths until it is disposed.
    private sealed class ProofScope : IDisposable
    {
        private readonly Action<string>? previous = XscnPreviewReferences.JudgedProbe;
        private readonly HashSet<string> judged = new(StringComparer.Ordinal);
        private readonly int routed = XscnLoadRoute.TempPaths.Count;
        private readonly string[] cached = ProofCached();

        internal ProofScope()
        {
            XscnPreviewReferences.JudgedProbe = path => judged.Add(ProjectSettings.LocalizePath(path));
            // The first scope adds the guard's loader, which has to stand behind the recorder: a path the judge missed is then
            // noted before the guard answers it.
            XscnPreviewGuard.Run(GrdNone, () => "");
            ResourceLoader.AddResourceFormatLoader(Recorder, atFront: true);
        }

        internal RecordingLoader Recorder { get; } = new();

        public void Dispose()
        {
            ResourceLoader.RemoveResourceFormatLoader(Recorder);
            Recorder.Dispose();
            XscnPreviewReferences.JudgedProbe = previous;
        }

        // The load route writes the text it was given, the stripped document or a judged .xres converted, to a file of its own,
        // and the guard's canary is another; All counts the canary, since a refused document asks for nothing at all.
        internal ProofRun Result(PreviewScene preview, bool built)
        {
            string[] all = [.. Recorder.Notes.Select(note => ProjectSettings.LocalizePath(note.Path))];
            var written = XscnLoadRoute.TempPaths.Skip(routed).Select(ProjectSettings.LocalizePath).ToHashSet(StringComparer.Ordinal);
            string[] noted = [.. all.Where(path => !written.Contains(path) && path != XscnPreviewGuard.LastCanary).Distinct(StringComparer.Ordinal)];
            return new ProofRun(
                built,
                preview.Issues.Any(issue => issue.Code == ConversionCodes.InstanceNotStripped),
                PreviewProblems(preview),
                noted,
                judged
            )
            {
                All = all.Length,
                Cached = cached,
            };
        }
    }

    // C331: the recorder notes a load and an existence test by path, and nothing once it is removed.
    private static string TheRecorderNotesWhatGodotAsksFor()
    {
        const string known = OutFolder + "proof_known.tres";
        const string missing = OutFolder + "proof_missing.json";
        return WithOutFile(
            known,
            NamedClean,
            () =>
            {
                using var recorder = new RecordingLoader();
                ResourceLoader.AddResourceFormatLoader(recorder, atFront: true);
                try
                {
                    using Resource loaded = ResourceLoader.Load(known, "Gradient", ResourceLoader.CacheMode.Ignore);
                    ResourceLoader.Exists(missing);
                }
                finally
                {
                    ResourceLoader.RemoveResourceFormatLoader(recorder);
                }

                (string Path, string Type)[] notes = recorder.Notes;
                using Resource again = ResourceLoader.Load(known, "Gradient", ResourceLoader.CacheMode.Ignore);
                ResourceLoader.Exists(missing);
                return Failures(
                    notes.Contains((known, "Gradient")) ? "" : $"the load of {known} was not noted: [{string.Join("; ", notes)}]",
                    notes.Any(note => note.Path == missing) ? "" : $"the test of {missing} was not noted: [{string.Join("; ", notes)}]",
                    recorder.Notes.Length == notes.Length ? "" : "a load was noted after the recorder was removed"
                );
            }
        );
    }

    // C332: a document whose text or visual shader makes Godot ask for a script is refused and nothing is asked for.
    private Task<string> AHostileTextIsRefusedBeforeGodotAsks() =>
        ProofFailures([.. ProofTexts(), .. ProofVisualShaders(), .. FourEightRuns() ? ProofVisualShaderGroups() : []], ProofHostileFailure);

    // C333: a document that leads to a script by a reference or a sidecar is refused, or loads without it by judged paths.
    private Task<string> AHostileReferenceLoadsNothingUnjudged() =>
        ProofFailures([.. ProofReferences(), .. ProofNamedResources()], ProofHostileFailure);

    // C334: every path an honest document makes Godot ask for is judged.
    private async Task<string> AnHonestPreviewLoadsOnlyJudgedPaths() =>
        Failures(await ProofFailures(ProofHonest(), ProofHonestFailure), await ProofCasesFailure());

    // C335: the same of documents put together at random from the pieces of BBCode and of shader code.
    private async Task<string> ARandomPreviewLoadsOnlyJudgedPaths() =>
        Failures(await ProofRandomFailure("label", ProofRandomLabel), await ProofRandomFailure("shader", ProofRandomShader));

    private static ProofDocument[] ProofTexts() =>
        [
            new("an include", StrShaderPreview(ProofIncludesScript)) { Hostile = ProofScript },
            new(
                "an include of a referenced resource",
                ReferencingResource(ProofNamed),
                (ProofNamed, NamedText("Shader", StrLine("code", ProofCanvas + ProofIncludesScript)))
            )
            {
                Hostile = ProofScript,
            },
            new("an include of a shader file", ShaFilePreview("~/a.gdshader"), ("~/a.gdshader", ProofCanvas + ProofIncludesScript))
            {
                Hostile = ProofScript,
            },
            new("an include of an include file", StrShaderPreview("#include \"~/b.gdshaderinc\"\n"), ("~/b.gdshaderinc", ProofIncludesScript))
            {
                Hostile = ProofScript,
            },
            new(
                "an include two files deep",
                ShaFilePreview("~/a.gdshader"),
                ("~/a.gdshader", ProofCanvas + "#include \"b.gdshaderinc\"\n"),
                ("~/b.gdshaderinc", "#include \"c.gdshaderinc\"\n"),
                ("~/c.gdshaderinc", "#include \"evil.gd\"\n")
            )
            {
                Hostile = ProofScript,
            },
            ProofLabel("an image", ProofImage),
            ProofLabel("a font", $"[font={ProofTexture}]x[/font]"),
            ProofLabel("a font's name", $"[font n={ProofTexture}]x[/font]"),
            ProofLabel("a dropcap's font", $"[dropcap font={ProofTexture}]x[/dropcap]"),
            ProofLabel("a scripted image beside a clean one", $"[img]{ProofClean}[/img]{ProofImage}"),
            new(
                "bbcode_text",
                $"<RichTextLabel {PreviewWorldNamespace} Name=\"Root\" BbcodeEnabled=\"True\">\n  <x:Prop Name=\"bbcode_text\" Value="
                    + StrAttribute(StrLiteral(ProofImage))
                    + " />\n</RichTextLabel>\n"
            )
            {
                Hostile = ProofTexture,
            },
            ProofInScene(
                "a text in a _bundled",
                TileSetScene(
                    "[sub_resource type=\"PackedScene\" id=\"P\"]\n_bundled = "
                        + Bundled(
                            "\"Label\", \"RichTextLabel\", \"bbcode_enabled\", \"text\"",
                            $"true, \"{ProofImage}\"",
                            1,
                            "-1, -1, 1, 0, -1, 2, 2, 0, 3, 1, 0"
                        )
                        + "\n\n",
                    "SubResource(\"P\")"
                ),
                ProofTexture
            ),
        ];

    private static ProofDocument ProofLabel(string what, string text) => new(what, StrLabelPreview(text)) { Hostile = ProofTexture };

    // A document that instances a scene file with the text.
    private static ProofDocument ProofInScene(string what, string scene, string hostile, params (string Path, string Text)[] files) =>
        new(what, InstancingScene(ProofScene), [(ProofScene, scene), .. files]) { Hostile = hostile };

    // Strings that are each harmless and that a visual shader joins, or changes, into an include of a script.
    private static ProofDocument[] ProofVisualShaders()
    {
        const string continued = "#include \"~/a/\\\n../../evil.gd\"";
        const string closed = "/* a\n" + ProofIncludesScript + "/**/";
        const string sampled = "#include \"~/tex\"";
        const string enumerated = "parameter_name = &\"p\"\nhint = 3\nenum_names = PackedStringArray(\"\\\"\")\n";
        // A "//" outside a string would end the path.
        const string commented = "/*\n#include \"evil.gd\"\n*/";
        const string wired = "nodes/fragment/connections = PackedInt32Array(2, 0, 0, 1)\n";
        return
        [
            ProofShaded(
                "two global expressions",
                VisSub(VisGlobal, "N2", StrLine("expression", "\"\n#include \""))
                    + VisSub(VisGlobal, "N3", StrLine("expression", "/../evil.gd\"\n\"")),
                VisNodeLines("nodes/fragment/2/", "\"\n#include \"") + VisNodeLines("nodes/fragment/3/", "/../evil.gd\"\n\"", number: 3)
            ),
            ProofShaded(
                "a line continuation",
                VisSub(VisGlobal, "N2", StrLine("expression", continued)),
                VisNodeLines("nodes/fragment/2/", continued)
            ) with
            {
                Hostile = "~/a/evil.gd",
            },
            ProofShaded(
                "a port named as a comment",
                VisSub(VisExpression, "N2", StrLine("expression", closed)),
                VisNodeLines("nodes/fragment/2/", closed, "0,0,/* a;") + wired
            ),
            // VisualShader::add_node cleans the name of a parameter, but not the name a reference to one has.
            ProofShaded(
                "a texture named as a file",
                VisSub(VisExpression, "N2", StrLine("expression", sampled))
                    + VisSub("VisualShaderNodeParameterRef", "N3", "parameter_name = &\"evil.gd\"\nparam_type = 9\n"),
                "nodes/fragment/3/node = SubResource(\"N3\")\n"
                    + VisNodeLines("nodes/fragment/2/", sampled, "0,0,o;")
                        .Replace("input_ports = \"\"", "input_ports = \"0,8,tex;\"", StringComparison.Ordinal)
                    + "nodes/fragment/connections = PackedInt32Array(3, 0, 2, 0, 2, 0, 0, 1)\n"
            ),
            // The quote leaves a string open, in which Godot sees no comment begin.
            ProofShaded(
                "an enum name that undoes a comment",
                VisSub("VisualShaderNodeIntParameter", "N3", enumerated) + VisSub(VisExpression, "N2", StrLine("expression", commented)),
                "nodes/fragment/3/node = SubResource(\"N3\")\n"
                    + VisNodeLines("nodes/fragment/2/", commented, "0,0,o;")
                        .Replace("input_ports = \"\"", "input_ports = \"0,0,i;\"", StringComparison.Ordinal)
                    + "nodes/fragment/connections = PackedInt32Array(3, 0, 2, 0, 2, 0, 0, 1)\n"
            ),
        ];
    }

    // The names of a group's parameters, which ShaderGraph::add_node (Godot 4.8, modules/visual_shader/shader_graph.cpp) leaves
    // as they are written.
    private static ProofDocument[] ProofVisualShaderGroups()
    {
        const string sampled = "#include \"~/tex\"";
        const string enumerated = "parameter_name = &\"x\\n#include \"\nhint = 3\nenum_names = PackedStringArray(\"evil.gd\\\" // \\\"\")\n";
        return
        [
            ProofGrouped(
                "a group's texture named as a file",
                VisSub(VisExpression, "N2", StrLine("expression", sampled))
                    + VisSub("VisualShaderNodeTexture2DParameter", "N3", "parameter_name = &\"evil.gd\"\n"),
                "nodes/3/node = SubResource(\"N3\")\n"
                    + VisNodeLines("nodes/2/", sampled, "0,0,o;")
                        .Replace("input_ports = \"\"", "input_ports = \"0,8,tex;\"", StringComparison.Ordinal)
                    + "nodes/connections = PackedInt32Array(3, 0, 2, 0, 2, 0, 4, 0)\n"
            ),
            ProofGrouped(
                "a group's enum name that is a path",
                VisSub("VisualShaderNodeIntParameter", "N2", enumerated),
                "nodes/2/node = SubResource(\"N2\")\nnodes/connections = PackedInt32Array(2, 0, 4, 0)\n"
            ),
        ];
    }

    // A visual shader that uses a group with the lines, whose one output is its node 4.
    private static ProofDocument ProofGrouped(string what, string nodes, string lines) =>
        ProofShaded(
            what,
            nodes
                + VisSub("VisualShaderNodeGroupOutput", "O", "")
                + VisSub(
                    "VisualShaderGroup",
                    "G",
                    "output_port_count = 1\noutput_port_0/name = \"o\"\noutput_port_0/type = 0\nnodes/4/node = SubResource(\"O\")\n" + lines
                )
                + VisSub("VisualShaderNodeGroup", "U", "group = SubResource(\"G\")\n"),
            "nodes/fragment/2/node = SubResource(\"U\")\nnodes/fragment/connections = PackedInt32Array(2, 0, 0, 1)\n"
        );

    // A scene file whose ColorRect draws with a visual shader that has the lines.
    private static ProofDocument ProofShaded(string what, string nodes, string lines) =>
        ProofInScene(
            what,
            "[gd_scene format=3]\n\n"
                + nodes
                + VisSub("VisualShader", "V", "mode = 1\n" + lines)
                + VisSub("ShaderMaterial", "M", "shader = SubResource(\"V\")\n")
                + "[node name=\"Root\" type=\"ColorRect\"]\nmaterial = SubResource(\"M\")\n",
            ProofScript
        );

    private static ProofDocument[] ProofReferences()
    {
        const string imported = "[remap]\n\nimporter=\"gxaml\"\ntype=\"Resource\"\n";
        const string held = "~/scripted.tscn";
        const string scripted =
            $"[gd_scene format=3]\n\n[ext_resource type=\"Script\" path=\"{ProofScript}\" id=\"1_s\"]\n\n"
            + "[node name=\"Root\" type=\"Node\"]\nscript = ExtResource(\"1_s\")\n";
        (string, string)[] remapped = [(ProofJson, "{}"), (ProofJson + ".remap", $"[remap]\n\npath=\"{ProofTexture}\"\n")];
        return
        [
            new("an ext_resource with a .remap", ReferencingResource(ProofJson), remapped) { Hostile = ProofTexture },
            ProofInScene("a Resource() value with a .remap", ReachTyped("Node", $"metadata/x = Resource(\"{ProofJson}\")\n"), ProofTexture, remapped),
            ProofInScene(
                "a placeholder with a .remap",
                ReachHeader + $"[node name=\"Held\" parent=\".\" instance_placeholder=\"{ProofJson}\"]\n",
                ProofTexture,
                remapped
            ) with
            {
                Silent = "a placeholder asks for a PackedScene, for which the text loader takes no .tres",
            },
            new(
                "an .import to a scripted resource",
                ReferencingResource(ProofPng),
                (ProofPng, "not an image\n"),
                (ProofPng + ".import", $"{imported}path=\"{ProofTexture}\"\n")
            )
            {
                Hostile = ProofTexture,
            },
            new(
                "a value after a number in an .import",
                ReferencingResource(ProofPng),
                (ProofPng, "not an image\n"),
                (ProofPng + ".import", $"{imported}x=1ee[y=Resource(\"{ProofTexture}\")]\n")
            )
            {
                Hostile = ProofTexture,
            },
            new("a scripted resource", ReferencingResource(ProofTexture))
            {
                Hostile = ProofTexture,
                Refused = false,
                Original = ProofTexture,
            },
            ProofInScene("a scripted scene", scripted, ProofScript) with
            {
                Refused = false,
                Original = ProofScene,
            },
            ProofInScene(
                "a scene that instances a scripted scene",
                $"[gd_scene format=3]\n\n[ext_resource type=\"PackedScene\" path=\"{held}\" id=\"1_i\"]\n\n"
                    + "[node name=\"Root\" type=\"Node\"]\n\n[node name=\"I\" parent=\".\" instance=ExtResource(\"1_i\")]\n",
                ProofScript,
                (held, scripted)
            ) with
            {
                Refused = false,
                Original = held,
            },
            ProofInScene(
                "a placeholder of a scripted scene",
                ReachHeader + $"[node name=\"Held\" parent=\".\" instance_placeholder=\"{held}\"]\n",
                ProofScript,
                (held, scripted)
            ) with
            {
                Refused = false,
                Original = held,
            },
        ];
    }

    // An image that is a text resource which leads to a script itself.
    private static ProofDocument[] ProofNamedResources()
    {
        const string image = "[img]" + ProofNamed + "[/img]";
        return
        [
            new("a named resource's reference", StrLabelPreview(image), (ProofNamed, NamedReference("Texture2D", ProofTexture)))
            {
                Hostile = ProofTexture,
            },
            new(
                "a named resource's shader",
                StrLabelPreview(image),
                (
                    ProofNamed,
                    NamedText("Resource", "metadata/s = SubResource(\"S\")\n", NamedSub("Shader", StrLine("code", ProofCanvas + ProofIncludesScript)))
                )
            )
            {
                Hostile = ProofScript,
            },
            new(
                "a resource a named resource's reference names",
                StrLabelPreview(image),
                (ProofNamed, NamedReference("Resource", "~/nested.tres")),
                ("~/nested.tres", NamedReference("Texture2D", ProofTexture))
            )
            {
                Hostile = ProofTexture,
            },
        ];
    }

    private static ProofDocument[] ProofHonest()
    {
        const string inner = "~/inner.tscn";
        const string plain = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node2D\"]\n";
        const string clean = "#include \"" + ProofInclude + "\"\n";
        const string xres = $"<Gradient {PreviewWorldNamespace} />\n";
        string held = $"[ext_resource type=\"PackedScene\" path=\"{inner}\" id=\"1_i\"]\n\n";
        return
        [
            new("a label", StrLabelPreview($"[img]{ProofClean}[/img][font={ProofFont}]x[/font]")) { Asked = [ProofClean, ProofFont] },
            new(
                "an imported image",
                StrLabelPreview($"[img]{ProofPng}[/img]"),
                (ProofPng, "not an image\n"),
                (ProofPng + ".import", ShaImport("res://.godot/imported/proof_held.res"))
            )
            {
                Asked = [ProofPng, "res://.godot/imported/proof_held.res"],
            },
            new("a label with an .xres", StrLabelPreview("[img]~/held.xres[/img]"), ("~/held.xres", xres)) { Asked = ["~/held.xres"] },
            new(
                "a shader with a nested include",
                ShaFilePreview("~/a.gdshader"),
                ("~/a.gdshader", ProofCanvas + "#include \"b.gdshaderinc\"\n"),
                ("~/b.gdshaderinc", clean)
            )
            {
                Asked = ["~/a.gdshader", "~/b.gdshaderinc", ProofInclude],
            },
            ProofShaded("a visual shader", VisSub(VisGlobal, "N2", StrLine("expression", clean)), VisNodeLines("nodes/fragment/2/", clean)) with
            {
                Asked = [ProofInclude],
                Least = 2,
            },
            ProofInScene(
                "a scene two instances deep",
                "[gd_scene format=3]\n\n"
                    + held
                    + "[node name=\"Root\" type=\"Node\"]\n\n[node name=\"I\" parent=\".\" instance=ExtResource(\"1_i\")]\n",
                "",
                (inner, plain)
            ) with
            {
                Least = 2,
            },
            ProofInScene("a scene tile", TileSetScene(held, "ExtResource(\"1_i\")"), "", (inner, plain)) with
            {
                Least = 2,
            },
            ProofInScene(
                "a placeholder",
                ReachHeader + $"[node name=\"Held\" parent=\".\" instance_placeholder=\"{inner}\"]\n",
                "",
                (inner, plain)
            ) with
            {
                Least = 2,
            },
        ];
    }

    // Each document's failure, named by the document.
    private async Task<string> ProofFailures(ProofDocument[] documents, Func<ProofDocument, Task<string>> failureOf)
    {
        List<string> failures = [];
        foreach (ProofDocument document in documents)
        {
            failures.Add(await ProofInFolder(document.What, folder => failureOf(ProofPlaced(document, folder))));
        }

        return Failures([.. failures]);
    }

    // Runs the check with a folder no other check has used, which holds a scripted resource, its scripts and the clean files.
    private async Task<string> ProofInFolder(string what, Func<string, Task<string>> check)
    {
        string folder = $"{ProofFolder}{++proofFolders}/";
        string script = File.ReadAllText(Globalized(StrScript));
        DeleteFolder(OutFolder);
        try
        {
            ProofWrite(
                folder,
                (ProofScript, script),
                ("~/a/evil.gd", script),
                ("~/evil_texture.gd", File.ReadAllText(Globalized(CasesPath + "preview_str_evil_texture.gd"))),
                (ProofTexture, File.ReadAllText(Globalized(StrResource)).Replace(CasesPath + "preview_str_", ProofHere, StringComparison.Ordinal)),
                (ProofClean, NamedText("GradientTexture1D", "")),
                (ProofFont, NamedText("SystemFont", "")),
                (ProofInclude, ShaClean)
            );
            return Labeled(what, await check(folder));
        }
        finally
        {
            DeleteFolder(OutFolder);
        }
    }

    private static string ProofPlace(string text, string folder) => text.Replace(ProofHere, folder, StringComparison.Ordinal);

    private static void ProofWrite(string folder, params (string Path, string Text)[] files)
    {
        foreach ((string path, string text) in files)
        {
            string file = Globalized(ProofPlace(path, folder));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, ProofPlace(text, folder));
        }
    }

    // The document with its files written to the folder and its paths those of it.
    private static ProofDocument ProofPlaced(ProofDocument document, string folder)
    {
        ProofWrite(folder, document.Files);
        return document with
        {
            Text = ProofPlace(document.Text, folder),
            Hostile = ProofPlace(document.Hostile, folder),
            Original = ProofPlace(document.Original, folder),
            Asked = [.. document.Asked.Select(path => ProofPlace(path, folder))],
        };
    }

    // With scripts off the document runs no script and loads nothing unjudged, or nothing at all when it is refused; with
    // scripts allowed Godot asks for the hostile file, without which the document would show nothing.
    private async Task<string> ProofHostileFailure(ProofDocument document)
    {
        Godot.GodotObject engine = Engine.Singleton;
        engine.RemoveMeta(StrMarker);
        try
        {
            ProofRun stripped = await ProofPreview(document.Text, scripts: false, ProofFrames);
            string ran = engine.HasMeta(StrMarker) ? "the script ran with scripts off" : "";
            ProofRun allowed = await ProofPreview(document.Text, scripts: true, ProofFrames);
            string silent = document.Silent;
            return Failures(
                ran,
                ProofRuleFailure(stripped),
                stripped.Refused == document.Refused ? "" : $"refused: {stripped.Refused}, problems: [{stripped.Problems}]",
                document.Refused ? "" : ProofStrippedFailure(document, stripped),
                ProofCachedFailure(allowed),
                engine.HasMeta(StrMarker) == (silent.Length == 0)
                    ? ""
                    : $"with scripts allowed the script {(silent.Length == 0 ? "did not run" : "ran")}",
                allowed.Noted.Contains(document.Hostile, StringComparer.Ordinal)
                    ? ""
                    : $"with scripts allowed Godot did not ask for {document.Hostile}, only for [{string.Join("; ", allowed.Noted)}]"
            );
        }
        finally
        {
            engine.RemoveMeta(StrMarker);
        }
    }

    // A document stripped of its script shows a preview, and the file that has the script was neither accepted nor asked for.
    private static string ProofStrippedFailure(ProofDocument document, ProofRun run) =>
        Failures(
            run.Built ? "" : $"no root, problems: [{run.Problems}]",
            run.Noted.Length > 0 ? "" : "Godot asked for nothing",
            run.Judged.Contains(document.Original) ? $"{document.Original} was accepted as it is" : "",
            run.Noted.Contains(document.Original, StringComparer.Ordinal) ? $"Godot asked for {document.Original}" : ""
        );

    // The documents' files Godot holds in its cache now.
    private static string[] ProofCached()
    {
        string folder = Globalized(ProofFolder);
        return Directory.Exists(folder)
            ?
            [
                .. Directory
                    .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                    .Select(file => ProjectSettings.LocalizePath(file.Replace('\\', '/')))
                    .Where(file => ResourceLoader.HasCached(file)),
            ]
            : [];
    }

    private static string ProofCachedFailure(ProofRun run) =>
        run.Cached.Length == 0 ? "" : $"in Godot's cache before the preview: [{string.Join("; ", run.Cached)}]";

    // A refused document asks for nothing, and any other for judged paths alone.
    private static string ProofRuleFailure(ProofRun run) =>
        Failures(
            ProofCachedFailure(run),
            run.Refused && run.All > 0 ? $"refused, and Godot asked for {run.All} paths: [{string.Join("; ", run.Noted)}]" : "",
            !run.Refused && run.Unjudged.Length > 0 ? $"Godot asked for paths nobody judged: [{string.Join("; ", run.Unjudged)}]" : ""
        );

    private async Task<string> ProofHonestFailure(ProofDocument document)
    {
        const string imported = "res://.godot/imported/proof_held.res";
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        using var texture = new GradientTexture1D();
        try
        {
            Error saved = ResourceSaver.Save(texture, imported);
            ProofRun run = await ProofPreview(document.Text, scripts: false, ProofFrames);
            string[] unasked = [.. document.Asked.Except(run.Noted, StringComparer.Ordinal)];
            return Failures(
                saved == Error.Ok ? "" : $"setup: saving {imported} gave {saved}",
                run.Built && !run.Refused ? "" : $"root: {run.Built}, problems: [{run.Problems}]",
                ProofRuleFailure(run),
                unasked.Length == 0 ? "" : $"Godot did not ask for [{string.Join("; ", unasked)}]",
                run.Noted.Length >= document.Least ? "" : $"Godot asked for {run.Noted.Length} paths, not {document.Least}"
            );
        }
        finally
        {
            DeleteFiles(imported);
        }
    }

    // Previews the text, shows it for so many frames and frees it, a recorder in front of the loaders all the while.
    private async Task<ProofRun> ProofPreview(string text, bool scripts, int frames)
    {
        using var setting = new PreviewSettingScope();
        ProjectSettings.SetSetting(PreviewScriptsSetting, scripts);
        using var scope = new ProofScope();
        PreviewScene preview = XscnPreviewScene.Instantiate(text, PreviewPath, scripts);
        if (preview.Root is not { } root)
        {
            return scope.Result(preview, built: false);
        }

        AddChild(root);
        try
        {
            ProofUse(root);
            for (int frame = 0; frame < frames; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
        }
        finally
        {
            RemoveChild(root);
            preview.Free();
        }

        return scope.Result(preview, built: true);
    }

    // Does what only the editor or a renderer does with a scene: builds a visual shader's code, and loads a placeholder's
    // scene, which the editor loads as it instantiates the scene. The stripped copy is gone by now, so such a load only shows
    // which file is asked for.
    private static void ProofUse(Node node)
    {
        if (node is InstancePlaceholder placeholder)
        {
            placeholder.CreateInstance();
        }
        else if (node is CanvasItem item)
        {
            ProofUseMaterial(item);
        }

        // Listed first, since a placeholder's scene is added beside it.
        foreach (Node child in node.GetChildren())
        {
            ProofUse(child);
        }
    }

    // Each wrapper would keep its resource, and the files that includes, in Godot's cache until it is collected.
    private static void ProofUseMaterial(CanvasItem item)
    {
        using Material? material = item.Material;
        using Shader? shader = (material as ShaderMaterial)?.Shader;
        if (shader is VisualShader visual)
        {
            _ = visual.Code;
        }
    }

    // Outside an editor Godot cannot free this scene, whose TileMap renames a layer behind its parent's back: the free ends
    // the process with heap corruption (0xC0000374). An editor frees it. No check shows it.
    private const string ProofUnshown = CasesPath + "preview_move_layer.tscn";

    // Every scene and resource of the repo that previews with no issue asks for judged paths alone, and for one at least when
    // another document references it.
    private async Task<string> ProofCasesFailure()
    {
        string project = Globalized("res://");
        string[] folders =
        [
            Path.Combine(project, "checks", "cases"),
            Path.Combine(project, "cases"),
            Path.Combine(project, "..", "tests", "fixtures", "scenes"),
        ];
        string[] files =
        [
            .. folders
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(Path.GetFullPath(folder), "*", SearchOption.AllDirectories))
                .Where(file => Path.GetExtension(file) is ".tscn" or ".tres" or ".xscn" or ".xres")
                .Select(file => ProjectSettings.LocalizePath(file.Replace('\\', '/')))
                .Where(file => file != ProofUnshown)
                .Order(StringComparer.Ordinal),
        ];
        List<string> failures = [];
        int previewed = 0;
        foreach (string file in files)
        {
            bool scene = file.GetExtension() is "tscn" or "xscn";
            ProofRun run = await ProofPreview(scene ? InstancingScene(file) : ReferencingResource(file), scripts: false, frames: 2);
            previewed += run.Built ? 1 : 0;
            failures.Add(Labeled(file, ProofRuleFailure(run)));
            // A resource that is itself a script leaves the document with nothing to load.
            bool script = XscnPreviewReferences.ClassifyFile(file) == PreviewReferenceKind.Script;
            failures.Add(run.Built && run.Noted.Length == 0 && !script ? $"{file} previews and Godot asked for nothing" : "");
        }

        GD.Print($"preview proof: {previewed} of {files.Length} files of the repo preview");
        failures.Add(previewed >= 40 ? "" : $"{previewed} of {files.Length} files preview");
        return Failures([.. failures]);
    }

    // Previews 3,000 random documents of the kind, each put together from the seed alone and in a folder of its own: the load
    // route's walk leaves a wrapper of each shader, which keeps the files it includes in Godot's cache until it is collected.
    private async Task<string> ProofRandomFailure(string kind, Func<Random, string> compose)
    {
        const int documents = 3000;
        const int least = 200;
        var random = new Random(333);
        Engine.Singleton.RemoveMeta(StrMarker);
        List<string> failures = [];
        int asked = 0;
        // Godot reports nearly every one of them, thousands of lines that say nothing here.
        bool printed = Engine.PrintErrorMessages;
        Engine.PrintErrorMessages = false;
        try
        {
            for (int number = 1; number <= documents; number++)
            {
                string text = compose(random);
                (string failure, bool loads) = await ProofRandomResult($"random {kind} {number} {JsonSerializer.Serialize(text)}", text);
                asked += loads ? 1 : 0;
                failures.Add(failure);
                if (number % 500 == 0)
                {
                    GD.Print($"preview proof: {number} random {kind} documents, {asked} accepted ones asked for a file");
                }
            }
        }
        finally
        {
            Engine.PrintErrorMessages = printed;
        }

        string[] found = [.. failures.Where(failure => failure.Length > 0)];
        return Failures([
            asked >= least ? "" : $"{asked} accepted {kind} documents asked for a file, not {least}",
            found.Length == 0 ? "" : $"{found.Length} {kind} documents fail",
            .. found.Take(5),
        ]);
    }

    // The failure of one random document, and whether it was accepted and asked for a file.
    private async Task<(string Failure, bool Loads)> ProofRandomResult(string what, string text)
    {
        bool loads = false;
        string failure = await ProofInFolder(
            what,
            async folder =>
            {
                ProofRun run = await ProofPreview(ProofPlace(text, folder), scripts: false, frames: 0);
                loads = run is { Refused: false, Noted.Length: > 0 };
                return Failures(ProofRuleFailure(run), Engine.Singleton.HasMeta(StrMarker) ? "a script ran" : "");
            }
        );
        Engine.Singleton.RemoveMeta(StrMarker);
        return (failure, loads);
    }

    private static readonly ImmutableArray<string> ProofPaths =
    [
        ProofClean,
        ProofClean,
        ProofInclude,
        ProofInclude,
        ProofFont,
        ProofTexture,
        ProofScript,
        "~/absent.png",
        "~/a/../clean.tres",
        "~/a/../clean.gdshaderinc",
    ];

    // The pieces both grammars share.
    private static readonly ImmutableArray<string> ProofPieces =
    [
        "\"",
        "'",
        "[",
        "]",
        "=",
        "..",
        "/",
        "\\",
        "//",
        "/*",
        "*/",
        "\\\n",
        "\n",
        "\r",
        "\r\n",
        "\t",
        " ",
        ":",
        "x",
        "tex",
        "output0",
        "input_a",
        "#include ",
    ];

    private static readonly ImmutableArray<string> ProofLabelPieces =
    [
        .. ProofPieces,
        "[img]",
        "[/img]",
        "[img width=8]",
        "[font=",
        "[font n=",
        "[/font]",
        "[dropcap font=",
        "[/dropcap]",
        "[b]",
        "[lb]",
        "[code]",
        "[/code]",
    ];

    private static readonly ImmutableArray<string> ProofShaderPieces =
    [
        .. ProofPieces,
        "#include \"",
        "#define A ",
        "#if 0\n",
        "#if 1\n",
        "#endif\n",
        "# include",
        "uniform sampler2D tex;\n",
        "// a\n",
        "/* a */",
    ];

    private static string ProofPick(Random random, ImmutableArray<string> pieces) => pieces[random.Next(pieces.Length)];

    // Up to three pieces, or none.
    private static string ProofNoise(Random random, ImmutableArray<string> pieces) =>
        string.Concat(Enumerable.Range(0, Math.Max(0, random.Next(6) - 2)).Select(_ => ProofPick(random, pieces)));

    // Parts of a load each with noise around it, so that some are whole and others are not.
    private static string ProofMixed(Random random, ImmutableArray<string> pieces, Func<string, string[]> form)
    {
        IEnumerable<string> forms = Enumerable
            .Range(0, random.Next(1, 4))
            .SelectMany(_ => form(ProofPick(random, ProofPaths)))
            .Select(part => random.Next(8) == 0 ? part + ProofNoise(random, pieces) : part)
            .Select(part => random.Next(24) == 0 ? "" : part);
        return ProofNoise(random, pieces) + string.Concat(forms) + ProofNoise(random, pieces);
    }

    private static string ProofRandomLabel(Random random) =>
        ProofAttributes(
            StrLabelPreview(
                ProofMixed(
                    random,
                    ProofLabelPieces,
                    path =>
                        random.Next(4) switch
                        {
                            0 => ["[font=", path, "]", "x", "[/font]"],
                            1 => ["[dropcap ", "font=", path, "]", "x", "[/dropcap]"],
                            _ => ["[img]", path, "[/img]"],
                        }
                )
            )
        );

    private static string ProofRandomShader(Random random) =>
        ProofAttributes(StrShaderPreview(ProofMixed(random, ProofShaderPieces, path => ["#include ", "\"", path, "\"", "\n"])));

    // The line ends and tabs an XML attribute would lose, written as references.
    private static string ProofAttributes(string text) =>
        text.Replace("\r", "&#13;", StringComparison.Ordinal).Replace("\t", "&#9;", StringComparison.Ordinal);
}
