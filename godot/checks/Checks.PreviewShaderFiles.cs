using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Tscn;

namespace GodotXaml.AddonChecks;

// The checks of the shader files a preview with scripts off would load: each is read, however it is named, and its includes
// are followed (XscnPreviewStrings).
public partial class Checks
{
    // Godot runs a script's static initialiser on its first load alone, so each whole preview that would load one names a
    // copy no other check loads.
    private const string ShaFreshScript = OutFolder + "sha_fresh.gd";
    private const string ShaIncludeEvil = "#include \"" + StrScript + "\"\n";
    private const string ShaScriptWhy = StrScript + " is a script; " + AllowScriptsHint;
    private const string ShaClean = "float sha_clean() {\n\treturn 1.0;\n}\n";
    private const string ShaCanvas = "shader_type canvas_item;\n";
    private const string ShaTooLong = "is a shader file too long to check; " + AllowScriptsHint;
    private const string ShaIncludesItself = " is a shader file that includes itself, straight or through the files it includes; " + AllowScriptsHint;
    private const string ShaNotText = "is a shader file that is not plain UTF-8 text, which the preview cannot check; " + AllowScriptsHint;

    // C281: a shader file that reaches no file that could run code previews, named by a string or by an ext_resource.
    private static string APreviewKeepsCleanShaderFiles()
    {
        const string clean = OutFolder + "clean.gdshaderinc";
        const string first = OutFolder + "first.gdshader";
        const string second = OutFolder + "second.gdshader";
        const string image = "user://preview_sha_icon.png";
        string shader = ShaCanvas + "#include \"clean.gdshaderinc\"\n";
        return Failures(
            StrSafePreview("a string", StrShaderPreview($"#include \"{StrShaderInclude}\"")),
            ShaWithFiles(
                [(clean, ShaClean), (first, shader), (second, shader)],
                () =>
                    Failures(
                        StrSafePreview("an ext_resource", ShaFilePreview(first)),
                        StrSafePreview("two files that include one", ShaFilePreview(first, second)),
                        ShaTextFailure("an include of a .gdshader", first)
                    )
            ),
            ShaWithImport(image, "res://.godot/imported/preview_sha_icon.ctex", () => ShaTextFailure("an include of an imported image", image))
        );
    }

    // C282: files that include each other are refused, by what one of them loads before the cycle itself, whichever is asked
    // for first.
    private static string APreviewJudgesACycleOfIncludesWhole()
    {
        const string a = OutFolder + "a.gdshaderinc";
        const string b = OutFolder + "b.gdshaderinc";
        const string outside = OutFolder + "outside.gdshaderinc";
        const string toA = "#include \"a.gdshaderinc\"\n";
        const string toB = "#include \"b.gdshaderinc\"\n";
        string why = ShaIncludes(b, ShaScriptWhy);
        string both = ReachTyped(
            "Node",
            StrLine("metadata/r", $"#include \"{StrShaderInclude}\"")
                + StrLine("metadata/s", $"#include \"{a}\"")
                + StrLine("metadata/t", $"#include \"{b}\"")
        );
        return Failures(
            ShaWithFiles(
                [(a, toB), (b, toA), (outside, toA)],
                () =>
                    Failures(
                        ShaTextFailure("a clean cycle", a, a + ShaIncludesItself),
                        ShaTextFailure("a clean cycle from its other file", b, b + ShaIncludesItself),
                        ShaTextFailure("a clean cycle from a file outside it", outside, a + ShaIncludesItself)
                    )
            ),
            ShaWithFiles([(a, toA)], () => ShaTextFailure("a file that includes itself", a, a + ShaIncludesItself)),
            ShaWithFiles(
                [(a, toB), (b, toA + ShaIncludeEvil)],
                () =>
                    Failures(
                        ShaTextFailure("a dirty cycle from its clean file", a, why),
                        ShaTextFailure("a dirty cycle from its dirty file", b, why),
                        StrTextFailure(
                            "a clean text, then each file of a dirty cycle",
                            both,
                            ShaMessage("metadata/s", why),
                            ShaMessage("metadata/t", why)
                        )
                    )
            )
        );
    }

    // C283: includes are followed to the end of a chain, up to the files and the bytes one preview reads.
    private static string APreviewFollowsAChainOfIncludesWithinItsBudget()
    {
        const string large = OutFolder + "large.gdshaderinc";
        const int mostIncluded = 255;
        const int mostBytes = 16_777_216;
        return Failures(
            ShaWithFiles(ShaChain(30, ShaIncludeEvil), () => ShaTextFailure("30 files", ShaLink(1), ShaIncludes(ShaLink(30), ShaScriptWhy))),
            ShaWithFiles(
                [.. ShaWide("a", mostIncluded), .. ShaWide("b", mostIncluded + 1)],
                () =>
                    Failures(
                        ShaTextFailure("the most files", ShaHub("a")),
                        ShaTextFailure("one file too many", ShaHub("b"), $"{ShaWideFile("b", mostIncluded + 1)} {ShaTooLong}")
                    )
            ),
            ShaWithFiles([.. ShaWide("a", 150), .. ShaWide("b", 150)], ShaTwoSetsFailure),
            ShaWithFiles([(large, "//" + new string('a', mostBytes - 1))], () => ShaTextFailure("one byte too many", large, $"{large} {ShaTooLong}"))
        );
    }

    // Two texts of one document that each reach 151 files: the second's 105th small file is the 257th of the preview.
    private static string ShaTwoSetsFailure() =>
        StrTextFailure(
            "two texts that share the most files",
            ReachTyped("Node", StrLine("metadata/s", $"#include \"{ShaHub("a")}\"") + StrLine("metadata/t", $"#include \"{ShaHub("b")}\"")),
            ShaMessage("metadata/t", $"{ShaWideFile("b", 105)} {ShaTooLong}")
        );

    private static string ShaHub(string set) => $"{OutFolder}hub_{set}.gdshaderinc";

    private static string ShaWideFile(string set, int number) => $"{OutFolder}wide_{set}_{number}.gdshaderinc";

    // One file that includes each of the count small ones, and those.
    private static (string Path, string Text)[] ShaWide(string set, int count)
    {
        int[] numbers = [.. Enumerable.Range(1, count)];
        string includes = string.Concat(numbers.Select(i => $"#include \"{ShaWideFile(set, i)}\"\n"));
        return [(ShaHub(set), includes), .. numbers.Select(i => (ShaWideFile(set, i), ShaClean))];
    }

    private static string ShaLink(int number) => $"{OutFolder}link_{number}.gdshaderinc";

    // Files that each include the next, the last with the text.
    private static (string Path, string Text)[] ShaChain(int count, string last) =>
        [.. Enumerable.Range(1, count).Select(i => (ShaLink(i), i == count ? last : $"#include \"link_{i + 1}.gdshaderinc\"\n"))];

    // C284: a shader file is read whichever way the document names it.
    private static string APreviewReadsAShaderFileHoweverItIsNamed()
    {
        const string shader = OutFolder + "dirty.gdshader";
        const string scene = OutFolder + "holder.tscn";
        const string include = OutFolder + "dirty.gdshaderinc";
        string why = ShaIncludes(shader, ShaScriptWhy);
        string holder =
            $"[gd_scene format=3]\n\n[ext_resource type=\"Shader\" path=\"{shader}\" id=\"1_s\"]\n\n"
            + "[node name=\"Root\" type=\"Node\"]\nmetadata/s = ExtResource(\"1_s\")\n";
        return Failures(
            ShaWithFiles(
                [(shader, $"{ShaCanvas}#include \"{ShaFreshScript}\"\n"), (ShaFreshScript, File.ReadAllText(Globalized(StrScript)))],
                () =>
                    StrRefusedPreview(
                        "an ext_resource",
                        ShaFilePreview(shader),
                        ShaIncludes(shader, $"{ShaFreshScript} is a script; {AllowScriptsHint}"),
                        location: shader
                    )
            ),
            ShaWithFiles(
                [(shader, ShaCanvas + ShaIncludeEvil), (scene, holder)],
                () =>
                    Failures(
                        StrDocumentFailure(
                            "a Resource() value",
                            TscnReader.Read(ReachTyped("Node", $"metadata/x = Resource(\"{shader}\")\nmetadata/y = Resource(\"{shader}\")\n")),
                            shader,
                            why
                        ),
                        StrDocumentFailure("a referenced scene", ReferencingDocument(scene), shader, why)
                    )
            ),
            ShaWithFiles([(include, ShaIncludeEvil)], () => StrWithUserJson("user://preview_sha_a.json", json => ShaTranslatedFailure(json, include)))
        );
    }

    // A kept file with a translation remap to a shader file is refused by an ext_resource and by a string.
    private static string ShaTranslatedFailure(string json, string target)
    {
        const string setting = "internationalization/locale/translation_remaps";
        string why = ShaIncludes($"{target}, loaded in place of {json}", ShaScriptWhy);
        using var previous = new PreviewSettingScope(setting);
        using var remaps = new Godot.Collections.Dictionary { [json] = new[] { $"{target}:de" } };
        ProjectSettings.SetSetting(setting, remaps);
        return Failures(
            StrDocumentFailure("an ext_resource with a translation remap", ReferencedDocument(json, "Resource"), json, why),
            ShaTextFailure("a string with a translation remap", json, why)
        );
    }

    // C285: a remapped shader file's relative include is judged against the folder of the file opened and of the path asked for.
    private static string APreviewJudgesARemappedShaderFileAgainstBothFolders()
    {
        const string asked = OutFolder + "d/x.gdshaderinc";
        const string opened = OutFolder + "e/y.gdshaderinc";
        string[] scripts = [OutFolder + "d/z.gd", OutFolder + "e/z.gd"];
        return Failures([
            .. scripts.Select(script =>
                ShaWithFiles(
                    [(asked, ShaClean), (opened, "#include \"z.gd\"\n"), (script, "extends RefCounted\n")],
                    () =>
                    {
                        WriteRemap(asked, opened);
                        return ShaTextFailure(
                            script,
                            asked,
                            ShaIncludes($"{opened}, loaded in place of {asked}", $"{script} is a script; {AllowScriptsHint}")
                        );
                    }
                )
            ),
        ]);
    }

    // C286: a shader file with an .import sidecar, and a file imported to a shader file, are refused, since no importer has
    // to do with one.
    private static string APreviewRefusesAnImportedShaderFile()
    {
        const string sided = OutFolder + "sided.gdshaderinc";
        const string target = OutFolder + "target.gdshader";
        const string image = "user://preview_sha_image.png";
        const string sidedWhy = sided + " is a shader file with an .import sidecar, which Godot never writes; " + AllowScriptsHint;
        const string targetWhy = image + " is imported to " + target + ", a shader file, which no importer writes; " + AllowScriptsHint;
        return Failures(
            ShaWithFiles(
                [(sided, ShaClean), (sided + ".import", ShaImport("res://.godot/imported/preview_sha_sided.res"))],
                () =>
                    Failures(
                        ShaTextFailure("a string to a file with a sidecar", sided, sidedWhy),
                        StrDocumentFailure("an ext_resource to a file with a sidecar", ReferencedDocument(sided, "Resource"), sided, sidedWhy)
                    )
            ),
            ShaWithFiles(
                [(target, ShaCanvas)],
                () =>
                    ShaWithImport(
                        image,
                        target,
                        () => StrDocumentFailure("a file imported to a shader file", ReferencedDocument(image, "Resource"), image, targetWhy)
                    )
            ),
            ShaImportedBinaryFailure()
        );
    }

    // A file under the importer's folder that starts as a binary resource and is named as a shader file, which Godot's shader
    // loader reads as text.
    private static string ShaImportedBinaryFailure()
    {
        const string image = "user://preview_sha_raw.png";
        const string target = "res://.godot/imported/preview_sha_raw.gdshader";
        const string why = image + " is imported to " + target + ", a shader file, which no importer writes; " + AllowScriptsHint;
        string header = "RSRC" + new string('\0', 20) + "\u0008\0\0\0Resource";
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        try
        {
            File.WriteAllText(Globalized(target), header, Encoding.Latin1);
            return ShaWithImport(
                image,
                target,
                () => StrDocumentFailure("a binary resource named as a shader file", ReferencedDocument(image, "Resource"), image, why)
            );
        }
        finally
        {
            DeleteFiles(target);
        }
    }

    // C287: a shader file is judged by the text Godot reads from its bytes, and refused when that text cannot be told.
    private static string APreviewReadsAShaderFilesBytesAsGodotDoes()
    {
        const string mark = "\u00EF\u00BB\u00BF";
        const string clean = "#include \"" + StrShaderInclude + "\"\n";
        (string What, string Text, string[] Whys)[] rows =
        [
            ("a 0 byte", $"#include \"{StrScript}\0", [$"{ShaFile} {ShaNotText}"]),
            ("an invalid byte", "// \u00FF\n", [$"{ShaFile} {ShaNotText}"]),
            ("a byte order mark and a clean include", mark + clean, []),
            ("a byte order mark and a script", mark + ShaIncludeEvil, [ShaIncludes(ShaFile, ShaScriptWhy)]),
        ];
        return Failures([.. rows.Select(row => ShaWithFiles([(ShaFile, row.Text)], () => ShaTextFailure(row.What, ShaFile, row.Whys)))]);
    }

    private const string ShaFile = OutFolder + "file.gdshaderinc";

    // C288: nothing in a shader file's text or name hides what it includes, and a named resource or scene stays refused.
    private static string AShaderFileHidesNoInclude()
    {
        const string capitals = OutFolder + "capitals.GDSHADERINC";
        (string What, string Path, string Text, string Why)[] rows =
        [
            ("an #if 0", ShaFile, $"#if 0\n{ShaIncludeEvil}#endif\n", ShaIncludes(ShaFile, ShaScriptWhy)),
            ("a resource's text", ShaFile, "[gd_resource type=\"Resource\" format=3]\n\n[resource]\n", $"{ShaFile} {StrMayHoldScript}"),
            ("an extension in capitals", capitals, ShaIncludeEvil, ShaIncludes(capitals, ShaScriptWhy)),
            ("a resource", ShaFile, $"#include \"{StrResource}\"\n", ShaIncludes(ShaFile, $"{StrResource} {StrIsResource}")),
            (
                "a scene",
                ShaFile,
                $"#include \"{StrScene}\"\n",
                ShaIncludes(ShaFile, $"{StrScene} is a scene the preview cannot strip in place; {AllowScriptsHint}")
            ),
        ];
        return Failures([.. rows.Select(row => ShaWithFiles([(row.Path, row.Text)], () => ShaTextFailure(row.What, row.Path, row.Why)))]);
    }

    // C289: a kept file that is no shader file gives no issue as an ext_resource.
    private static string APreviewKeepsOtherReferencedFiles()
    {
        const string image = "user://preview_sha_kept.png";
        const string missing = "user://preview_sha_missing.json";
        DeleteFiles(missing);
        return Failures(
            ShaWithImport(image, "res://.godot/imported/preview_sha_kept.ctex", () => ShaKeptFailure("an imported texture", image)),
            ShaWithImport(image, "res://.godot/imported/preview_sha_kept.res", () => ShaImportedResourceFailure(image)),
            StrWithUserJson("user://preview_sha_b.json", json => ShaKeptFailure("a JSON file", json)),
            ShaKeptFailure("a missing file", missing)
        );
    }

    // The image imported to a resource saved uncompressed.
    private static string ShaImportedResourceFailure(string image)
    {
        const string imported = "res://.godot/imported/preview_sha_kept.res";
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        using var box = new StyleBoxFlat();
        Error saved = ResourceSaver.Save(box, imported);
        try
        {
            return saved == Error.Ok ? ShaKeptFailure("an uncompressed imported file", image) : $"setup: saving {imported} gave {saved}";
        }
        finally
        {
            DeleteFiles(imported);
        }
    }

    private static string ShaKeptFailure(string what, string path) => StrDocumentFailure(what, ReferencedDocument(path, "Resource"), path);

    // C290: a referenced file is judged by the path Godot loads, which it simplifies, not by the path as written.
    private static string APreviewJudgesThePathGodotLoads()
    {
        const string shader = OutFolder + "dirty.gdshader";
        const string target = OutFolder + "dirty.gdshaderinc";
        const string json = OutFolder + "k.json";
        const string setting = "internationalization/locale/translation_remaps";
        string why = ShaIncludes(shader, ShaScriptWhy);
        return Failures(
            StrSafePreview("a scripted resource", $"<TextureRect Name=\"Root\" Texture=\"{ShaDetour(StrResource)}\" />\n"),
            ShaCopiedOnceFailure(PreviewPlainPath),
            ShaWithFiles(
                [(shader, ShaCanvas + ShaIncludeEvil), (target, ShaIncludeEvil), (json, "{}")],
                () =>
                {
                    using var previous = new PreviewSettingScope(setting);
                    using var remaps = new Godot.Collections.Dictionary { [json] = new[] { $"{target}:de" } };
                    ProjectSettings.SetSetting(setting, remaps);
                    return Failures(
                        StrDocumentFailure("an ext_resource", ReferencedDocument(ShaDetour(shader), "Shader"), shader, why),
                        StrDocumentFailure(
                            "a Resource() value",
                            TscnReader.Read(ReachTyped("Node", $"metadata/x = Resource(\"{ShaDetour(shader)}\")\n")),
                            shader,
                            why
                        ),
                        StrDocumentFailure(
                            "an ext_resource with a translation remap",
                            ReferencedDocument("res://./" + json["res://".Length..], "Resource"),
                            json,
                            ShaIncludes($"{target}, loaded in place of {json}", ShaScriptWhy)
                        )
                    );
                }
            ),
            ShaWithFiles([(shader, ShaCanvas + ShaIncludeEvil)], () => ShaRegisteredFailure(shader, why)),
            ShaWithFiles([(shader, ShaCanvas)], () => ShaRegisteredFailure(shader))
        );
    }

    // The path written another way, which Godot simplifies to it.
    private static string ShaDetour(string path) => "res://res:/../" + path["res://".Length..];

    // An ext_resource that names the file by a registered uid beside another path, and by the uid as its path.
    private static string ShaRegisteredFailure(string shader, params string[] whys)
    {
        long id = ResourceUid.CreateId();
        ResourceUid.AddId(id, shader);
        try
        {
            TscnDocument beside = ReferencedDocument(OutFolder + "absent.gdshader", "Shader");
            beside = beside with { ExtResources = [beside.ExtResources[0] with { Uid = ResourceUid.IdToText(id) }] };
            return Failures(
                StrDocumentFailure("a registered uid", beside, shader, whys),
                StrDocumentFailure("a uid as the path", ReferencedDocument(ResourceUid.IdToText(id), "Shader"), shader, whys)
            );
        }
        finally
        {
            ResourceUid.RemoveId(id);
        }
    }

    // Two ext_resources that name one text resource, one with a "./" in its path, are pointed at one copy with no issue.
    private static string ShaCopiedOnceFailure(string path)
    {
        TscnDocument document = ReferencedDocument(path, "Resource");
        TscnExtResource named = document.ExtResources[0];
        TscnExtResource dotted = named with { Path = "res://./" + path["res://".Length..], Id = "2_ref" };
        (ConversionIssue[] issues, TscnDocument stripped) = StrippedIssues(document with { ExtResources = [named, dotted] });
        string[] copies = [.. stripped.ExtResources.Select(ext => ext.Path).Distinct(StringComparer.Ordinal)];
        return issues.Length == 0 && copies.Length == 1 && copies[0] != path
            ? ""
            : $"{path} written two ways gave [{IssueText([.. issues])}] and the paths [{string.Join("; ", copies)}]";
    }

    // C291: a document that names a path Godot could take too long over is refused before Godot is asked about it.
    private static string APreviewRefusesAPathTooLongToCheck()
    {
        const string why = BuiltPreviewPath + " names a path too long to check; " + AllowScriptsHint;
        (string What, string Path)[] paths =
        [
            ("many segments", string.Concat(Enumerable.Repeat("a/", 600)) + "x:/"),
            ("many characters", "res://" + new string('a', 5000) + ".json"),
        ];
        return Failures([
            .. paths.SelectMany(row =>
                new[]
                {
                    StrDocumentFailure($"an ext_resource of {row.What}", ReferencedDocument(row.Path, "Resource"), BuiltPreviewPath, why),
                    StrTextFailure(
                        $"a placeholder of {row.What}",
                        ReachHeader + $"[node name=\"Held\" parent=\".\" instance_placeholder=\"{row.Path}\"]\n",
                        why
                    ),
                    StrTextFailure($"a Resource() value of {row.What}", ReachTyped("Node", $"metadata/x = [Resource(\"{row.Path}\")]\n"), why),
                    StrTextFailure($"a Resource() instance of {row.What}", ReachHeader + ShaInstance(row.Path), why),
                    StrTextFailure(
                        $"a Resource() type of {row.What}",
                        ReachTyped("Node", $"metadata/x = Array[Resource(\"{row.Path}\")]([])\n"),
                        why
                    ),
                }
            ),
        ]);
    }

    private static string ShaInstance(string path) => $"[node name=\"Held\" parent=\".\" instance=Resource(\"{path}\")]\n";

    // C292: includes whose files Godot could load over and over are refused by the work that could take, for one file and for
    // all the texts and paths of a preview.
    private static string APreviewBoundsTheWorkOfIncludes()
    {
        const string common = OutFolder + "common.gdshaderinc";
        const string first = OutFolder + "first.gdshaderinc";
        const string second = OutFolder + "second.gdshaderinc";
        const string shader = OutFolder + "common.gdshader";
        const int most = 67_108_864;
        const int large = 300_000;
        const int cost = large + 4096;
        string[] manyRefused = [$"{ShaMany(8)} {ShaTooLong}"];
        string[] refused =
        [
            .. Enumerable
                .Range(1, 200)
                .Skip(most / (2 * cost))
                .Select(i => $"{BuiltPreviewPath}: sub-resource S{i} has text in code too long to check; {AllowScriptsHint}"),
        ];
        return Failures(
            ShaWithFiles(ShaChain(12, ShaClean), () => ShaTextFailure("a chain of 12", ShaLink(1))),
            // The 14 files from the seventh on cost more than the limit, the 13 after it do not.
            ShaWithFiles(ShaChain(20, ShaClean), () => ShaTextFailure("a chain of 20", ShaLink(1), $"{ShaLink(7)} {ShaTooLong}")),
            ShaWithFiles([(common, ShaPadding(20_000))], () => StrTextFailure("200 uses of a small file", ShaHolders(200, common))),
            ShaWithFiles([(common, ShaPadding(large))], () => StrTextFailure("200 uses of a large file", ShaHolders(200, common), refused)),
            ShaWithFiles(
                [(shader, ShaPadding(large))],
                () =>
                    Failures(
                        StrDocumentFailure("300 ext_resources to one file", ShaReferences(Enumerable.Repeat(shader, 300)), shader),
                        StrTextFailure(
                            "300 Resource() values of one file",
                            ReachTyped("Node", $"metadata/x = [{string.Join(", ", Enumerable.Repeat($"Resource(\"{shader}\")", 300))}]\n")
                        )
                    )
            ),
            ShaWithFiles(
                [(shader, ShaPadding(large)), .. Enumerable.Range(1, 3).Select(i => (ShaHolderFile(i), ShaResourceOf(100, shader)))],
                () =>
                    StrDocumentFailure(
                        "300 ext_resources to one file across three files",
                        ShaReferences(Enumerable.Range(1, 3).Select(ShaHolderFile)),
                        shader
                    )
            ),
            // Each of these includes a chain of 10, and 8 of them cost more than the limit together.
            ShaWithFiles(
                [.. ShaChain(10, ShaClean), .. Enumerable.Range(1, 8).Select(i => (ShaMany(i), "#include \"link_1.gdshaderinc\"\n"))],
                () =>
                    Failures(
                        StrDocumentFailure("7 shader files", ShaReferences(Enumerable.Range(1, 7).Select(ShaMany)), shader),
                        StrDocumentFailure("8 shader files", ShaReferences(Enumerable.Range(1, 8).Select(ShaMany)), ShaMany(8), manyRefused)
                    )
            ),
            ShaWithFiles(
                [(first, "#include \"second.gdshaderinc\"\n" + ShaPadding(9_000_000)), (second, ShaPadding(9_000_000))],
                () => ShaTextFailure("two files past the bytes", first, $"{second} {ShaTooLong}")
            )
        );
    }

    // A comment of so many bytes.
    private static string ShaPadding(int bytes) => "//" + new string('a', bytes - 2);

    // A scene of so many shaders whose code includes the file.
    private static string ShaHolders(int count, string path) =>
        "[gd_scene format=3]\n\n"
        + string.Concat(
            Enumerable
                .Range(1, count)
                .Select(i => $"[sub_resource type=\"Shader\" id=\"S{i}\"]\n{StrLine("code", $"{ShaCanvas}#include \"{path}\"\n")}\n")
        )
        + "[node name=\"Root\" type=\"Node\"]\n";

    private static string ShaMany(int number) => $"{OutFolder}many_{number}.gdshader";

    private static string ShaHolderFile(int number) => $"{OutFolder}holder_{number}.tres";

    // A scene of an ext_resource to each path.
    private static TscnDocument ShaReferences(IEnumerable<string> paths)
    {
        TscnDocument one = ReferencedDocument(ShaFile, "Resource");
        return one with { ExtResources = [.. paths.Select((path, i) => one.ExtResources[0] with { Path = path, Id = $"{i}_ref" })] };
    }

    // The text of a resource with so many ext_resources to the shader file.
    private static string ShaResourceOf(int count, string shader) =>
        "[gd_resource type=\"Resource\" format=3]\n\n"
        + string.Concat(Enumerable.Range(1, count).Select(i => $"[ext_resource type=\"Shader\" path=\"{shader}\" id=\"{i}_s\"]\n"))
        + "\n[resource]\n";

    // C294: a quote in a long text makes no path of it, and a long part of a path hides no file the path leads to once it
    // leaves that part again.
    private static string APreviewKeepsALongTextWithAQuote()
    {
        const string held = OutFolder + "held.tres";
        const string climb = "checks/cases/preview_str_evil";
        string words = string.Concat(Enumerable.Repeat("lorem ipsum ", 850))[..10_000];
        string slashed = string.Join('/', words.Chunk(910).Select(part => new string(part)));
        string longName = new('a', 400);
        // Windows gets this path simplified once more, which takes the long part out.
        string twice = $@"a {longName}\..\{Globalized(StrScript)}";
        string[] twiceWhys = OperatingSystem.IsWindows() ? [$"{twice} is a script; {AllowScriptsHint}"] : [];
        string resource = StrImageMessage(StrTarget, "text in text", $"{StrResource} {StrIsResource}");
        return Failures(
            StrTextFailure("words", ReachTyped("Label", StrLine("text", "\"" + words))),
            StrTextFailure("words and ten slashes", ReachTyped("Label", StrLine("text", "\"" + slashed))),
            StrSafePreview("words in a preview", $"<Label Name=\"Root\" Text={StrAttribute("\"" + slashed)} />\n"),
            ShaWithFiles(
                [(held, $"[gd_resource type=\"Resource\" format=3]\n\n[resource]\n{StrLine("metadata/t", "\"" + slashed)}")],
                () => StrDocumentFailure("words in a referenced file", ReferencedDocument(held, "Resource"), held)
            ),
            ShaTextFailure("a long part that is left again", $"{longName}/../{climb}.gd", ShaScriptWhy),
            ShaTextFailure("a long part Windows leaves again", twice, twiceWhys),
            ShaTextFailure("a long folder", longName + "/x.gd"),
            StrTextFailure(
                "a long part that BBCode leaves again",
                ReachTyped("RichTextLabel", StrLine("text", $"[img]{longName}/../{climb}.tres[/img]")),
                resource
            ),
            StrTextFailure(
                "a long name inside a file",
                ReachTyped("RichTextLabel", StrLine("text", $"[img]{StrResource}::{longName}[/img]")),
                resource
            ),
            ShaWithFiles(
                [(ShaFile, $"#include \"{longName}/../../cases/preview_str_evil.gd\"\n")],
                () => ShaTextFailure("a long part in a shader file", ShaFile, ShaIncludes(ShaFile, ShaScriptWhy))
            ),
            ShaWithFiles([(ShaFile, $"#include \"{longName}/x.gd\"\n")], () => ShaTextFailure("a long folder in a shader file", ShaFile))
        );
    }

    // C295: a uid:// path a text or a shader file names is judged by the file it is registered to, however many zero digits
    // lead it, and refused when Godot reads no id in it.
    private static string APreviewJudgesAUidAsGodotReadsIt() =>
        ShaWithUid(StrScript, script => ShaWithUid(StrResource, resource => ShaUidFailure(script, resource)));

    private static string ShaUidFailure(string script, string resource)
    {
        const string differs = "a path Godot reads differently from this tool; " + AllowScriptsHint;
        string unregistered = ResourceUid.IdToText(ResourceUid.CreateId());
        string resourceWhy = $"{StrResource} {StrIsResource}";
        (string What, string Path, string Why)[] includes =
        [
            ("a uid", "uid://" + script, ShaScriptWhy),
            ("a uid after 301 zero digits", "uid://" + new string('a', 301) + script, ShaScriptWhy),
            ("a uid after 5,000 zero digits", "uid://" + new string('a', 5000) + script, ShaScriptWhy),
            ("a uid after a dot", "uid://./" + script, differs),
        ];
        (string What, string Path, string[] Whys)[] images =
        [
            ("an image's uid after 301 zero digits", "uid://" + new string('a', 301) + resource, [resourceWhy]),
            ("an image's uid after a dot", "uid://./" + resource, [differs]),
            ("an image's uid in capitals", "uid://BAD", [differs]),
            ("an image's invalid uid", "uid://<invalid>", [differs]),
            ("an image's unregistered uid", unregistered, []),
        ];
        return Failures([
            .. includes.SelectMany(row =>
                new[]
                {
                    ShaTextFailure(row.What, row.Path, row.Why),
                    ShaWithFiles(
                        [(ShaFile, $"#include \"{row.Path}\"\n")],
                        () => ShaTextFailure($"{row.What} in a shader file", ShaFile, ShaIncludes(ShaFile, row.Why))
                    ),
                }
            ),
            .. images.Select(row => ShaImageFailure(row.What, row.Path, row.Whys)),
        ]);
    }

    // The strip of a document whose BBCode shows the path as an image gives exactly the reasons.
    private static string ShaImageFailure(string what, string path, params string[] whys) =>
        StrTextFailure(
            what,
            ReachTyped("RichTextLabel", StrLine("text", $"[img]{path}[/img]")),
            [.. whys.Select(why => StrImageMessage(StrTarget, "text in text", why))]
        );

    // Runs the check with the file registered to a new uid, given as its text after uid://.
    private static string ShaWithUid(string path, Func<string, string> check)
    {
        long id = ResourceUid.CreateId();
        ResourceUid.AddId(id, path);
        try
        {
            return check(ResourceUid.IdToText(id)["uid://".Length..]);
        }
        finally
        {
            ResourceUid.RemoveId(id);
        }
    }

    // C296: a document that names a file by a uid:// path Godot reads no id in is refused whole, and one whose
    // ext_resource has such a uid, or one nothing registers, beside its path is not.
    private static string APreviewRefusesAUidPathGodotReadsNoIdIn()
    {
        const string why = BuiltPreviewPath + " names a path Godot reads differently from this tool, which the preview cannot check";
        string unregistered = ResourceUid.IdToText(ResourceUid.CreateId());
        return Failures(
            ShaWithUid(
                StrScene,
                scene =>
                    StrTextFailure(
                        "a placeholder's uid after a dot",
                        ReachHeader + $"[node name=\"Held\" parent=\".\" instance_placeholder=\"uid://./{scene}\"]\n",
                        why
                    )
            ),
            StrDocumentFailure("an ext_resource's path", ReferencedDocument("uid://BAD.json", "Resource"), BuiltPreviewPath, why),
            StrTextFailure("a Resource() value", ReachTyped("Node", "metadata/x = Resource(\"uid://BAD\")\n"), why),
            StrWithUserJson(
                "user://preview_sha_uid.json",
                json =>
                    Failures(
                        StrDocumentFailure("an ext_resource's invalid uid", ShaReferenceWithUid(json, "uid://<invalid>"), json),
                        StrDocumentFailure("an ext_resource's unregistered uid", ShaReferenceWithUid(json, unregistered), json),
                        StrTextFailure("a Resource() value's uid", ReachTyped("Node", $"metadata/x = Resource(\"uid://BAD\", \"{json}\")\n"))
                    )
            )
        );
    }

    private static TscnDocument ShaReferenceWithUid(string path, string uid)
    {
        TscnDocument document = ReferencedDocument(path, "Resource");
        return document with { ExtResources = [document.ExtResources[0] with { Uid = uid }] };
    }

    // C297: a long part hides no file when Godot takes it out of the path again, and a file with a long name is read.
    private static string APreviewFollowsAPathOutOfALongPart()
    {
        string named = OutFolder + new string('n', 188) + ".gdshaderinc";
        string resource = $"{StrResource} {StrIsResource}";
        string script = StrScript["res://".Length..];
        string tooLong = new('a', 40_000);
        string share = $@"~\..\UNC\host\share\a:/../../../../../../C:/{tooLong}.png";
        // Godot sees no drive before the "..", since the path has no '/'.
        string climb = @":\..\" + StrResource["res://".Length..].Replace('/', '\\');
        return Failures(
            ShaImageFailure("a part of 301 characters left by a backslash", new string('a', 301) + climb, resource),
            ShaImageFailure("a part of 5,000 characters left by a backslash", new string('a', 5000) + climb, resource),
            ShaTextFailure("a path short once simplified", $"{new string('a', 5000)}/../{script}", ShaScriptWhy),
            ShaImageFailure("an image's path short once simplified", $"{new string('a', 5000)}/../{script}", ShaScriptWhy),
            ShaTextFailure("a path of 40,000 characters short once simplified", $"{tooLong}/../{script}", ShaScriptWhy),
            ShaImageFailure("an image's path of 40,000 characters short once simplified", $"{tooLong}/../{script}", ShaScriptWhy),
            ShaImageFailure("a name of 40,000 characters inside a file", $"{StrResource}::{tooLong}", resource),
            ShaImageFailure("a share before a drive and 40,000 characters", share, $"{share} {StrIsRemote}"),
            ShaWithFiles(
                [(named, ShaIncludeEvil)],
                () => ShaTextFailure("a file with a name of 200 characters", named, ShaIncludes(named, ShaScriptWhy))
            ),
            ShaTextFailure("a long name of no file", $"res://{new string('b', 400)}.gd")
        );
    }

    // C299: an extension with a character outside ASCII, which Godot can fold to one its own loaders claim, is unknown
    // whatever the file's .import sidecar says.
    private static string APreviewRefusesAnExtensionGodotFolds()
    {
        const string evil = OutFolder + "evil.tre\u017F";
        const string include = OutFolder + "x.gd\u017Fhaderinc";
        const string unknown = " has an extension no Godot loader claims, so a project loader script could run on load; " + AllowScriptsHint;
        string sidecar = ShaImport("res://.godot/imported/preview_sha_folded.ctex")
            .Replace("Texture2D", "CompressedTexture2D", StringComparison.Ordinal);
        return Failures(
            ShaWithFiles(
                [
                    (evil, File.ReadAllText(Globalized(StrResource))),
                    (evil + ".import", sidecar),
                    (include, ShaIncludeEvil),
                    (include + ".import", sidecar),
                ],
                () =>
                    Failures(
                        ShaImageFailure("an image", evil, evil + unknown),
                        StrDocumentFailure("an ext_resource", ReferencedDocument(evil, "Resource"), evil, evil + unknown),
                        StrDocumentFailure(
                            "a Resource() value",
                            TscnReader.Read(ReachTyped("Node", $"metadata/x = Resource(\"{evil}\")\n")),
                            evil,
                            evil + unknown
                        ),
                        ShaTextFailure("an include", include, include + unknown)
                    )
            ),
            StrTextFailure("a text", ReachTyped("RichTextLabel", StrLine("text", "[b]foto[/b] na\u00EFve.caf\u00E9"))),
            StrWithUserJson(
                "user://preview_sha_na\u00EFve.json",
                json => Failures(ShaKeptFailure("a file with another name outside ASCII", json), ShaImageFailure("an image of it", json))
            )
        );
    }

    // C300: a uid nothing registers is judged as res://, whose .remap sidecar Godot reads as it looks for the file.
    private static string APreviewJudgesAnUnregisteredUidByTheProjectsRemap()
    {
        const string sidecar = "res://.remap";
        const string value =
            "res://'s .remap sidecar holds a Resource() or Object() value, which Godot loads as it reads the sidecar; " + AllowScriptsHint;
        const string script = StrScript + ", loaded in place of res:// is a script; " + AllowScriptsHint;
        string uid = ResourceUid.IdToText(ResourceUid.CreateId());
        (string Path, string Why)[] remaps = [($"Resource(\"{StrScript}\")", value), ($"\"{StrScript}\"", script)];
        try
        {
            string[] failures =
            [
                .. remaps.Select(row =>
                {
                    File.WriteAllText(Globalized(sidecar), $"[remap]\n\npath={row.Path}\n");
                    return Failures(
                        ShaTextFailure($"a .remap to {row.Path}", uid, row.Why),
                        ShaWithFiles(
                            [(ShaFile, $"#include \"{uid}\"\n")],
                            () => ShaTextFailure($"a .remap to {row.Path} in a shader file", ShaFile, ShaIncludes(ShaFile, row.Why))
                        )
                    );
                }),
            ];
            DeleteFiles(sidecar);
            return Failures([
                .. failures,
                ShaTextFailure("no .remap", uid),
                ShaWithFiles([(ShaFile, $"#include \"{uid}\"\n")], () => ShaTextFailure("no .remap in a shader file", ShaFile)),
            ]);
        }
        finally
        {
            DeleteFiles(sidecar);
        }
    }

    // C301: a long text that names no file previews, whatever its length and its separators.
    private static string APreviewKeepsALongTextOfAnyShape()
    {
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+";
        string credits = string.Concat(Enumerable.Range(0, 63).Select(i => $"\nMusic {i:D2} https://example.com/a/{i:D2}".PadRight(80, 'x')));
        string encoded = string.Concat(Enumerable.Repeat(letters + "/", 94))[..6000];
        string words = string.Concat(Enumerable.Repeat("lorem ipsum ", 3400))[..40_000];
        string slashed = string.Join('/', words.Chunk(9000).Select(part => new string(part)));
        return Failures(
            StrTextFailure("lines with a URL", ReachTyped("RichTextLabel", StrLine("text", "[b]Credits[/b]" + credits))),
            StrTextFailure("base64", ReachTyped("Node", StrLine("metadata/s", $"\"{encoded}\""))),
            StrTextFailure("40,000 characters of words", ReachTyped("RichTextLabel", StrLine("text", $"\"[b]Note[/b]{slashed}")))
        );
    }

    // C293: a preview asks about so many paths and no more, and a long path that names no file is no reason to refuse.
    private static string APreviewBoundsThePathsItAsksAbout()
    {
        const string fileWhy = ShaFile + " " + ShaTooLong;
        string names = string.Concat(Enumerable.Range(1, 70_000).Select(i => $"\"n{i}\"\n"));
        (string What, string Name)[] longNames =
        [
            ("a long path", string.Concat(Enumerable.Repeat("aaaaaaaaa/", 500))),
            ("a long joined path", string.Concat(Enumerable.Repeat("aaaaaaaaa/", 409))),
        ];
        return Failures([
            ShaWithFiles([(ShaFile, names)], () => ShaTextFailure("70,000 names", ShaFile, fileWhy)),
            .. longNames.SelectMany(row =>
                new[]
                {
                    StrTextFailure($"{row.What} in a text", ReachTyped("Node", StrLine("metadata/s", $"#include \"{row.Name}\""))),
                    ShaWithFiles([(ShaFile, $"#include \"{row.Name}\"\n")], () => ShaTextFailure($"{row.What} in a shader file", ShaFile)),
                }
            ),
        ]);
    }

    // C377: a freed preview lets go of the shader files it read, so the next preview has an edit of one on disk. Each row has
    // files of its own, since a file a failing row leaves in Godot's cache would fail the next row's setup.
    private static string AFreedPreviewLetsGoOfItsShaderFiles()
    {
        const string held = OutFolder + "held.gdshader";
        const string alone = OutFolder + "alone.gdshader";
        const string ofBuiltIn = OutFolder + "of_built_in.gdshaderinc";
        const string ofFile = OutFolder + "of_file.gdshaderinc";
        string builtIn = BuiltInShaderScene(ofBuiltIn);
        return Failures(
            ShaWithFiles([], () => FreedShaderFailure("an include of a built-in shader", ofBuiltIn, "", builtIn, scripts: false)),
            ShaWithFiles(
                [(held, $"{ShaCanvas}#include \"{ofFile}\"\n")],
                () => FreedShaderFailure("an include of a shader file", ofFile, "", ShaFilePreview(held), scripts: false)
            ),
            ShaWithFiles([], () => FreedShaderFailure("a shader file", alone, ShaCanvas, ShaFilePreview(alone), scripts: false))
        );
    }

    // C379: with scripts kept, an instanced .xscn loads through the addon's loader, whose walk reads its shader files; a freed
    // preview lets go of those too.
    private static string APreviewWithScriptsKeptLetsGoOfAnInstancedScenesShader()
    {
        const string shader = OutFolder + "instanced.gdshader";
        const string inner = OutFolder + "instanced.xscn";
        return ShaWithFiles(
            [(inner, ShaFilePreview(shader))],
            () =>
            {
                using var setting = new PreviewSettingScope();
                ProjectSettings.SetSetting(PreviewScriptsSetting, true);
                return FreedShaderFailure("an instanced scene's shader", shader, ShaCanvas, InstancingScene(inner), scripts: true);
            }
        );
    }

    // C390: a refused preview is freed in the frame that built it, before Godot runs the call that lets go of an instanced
    // .xscn; it lets go of the scene and its shader file all the same.
    private static string ARefusedPreviewLetsGoOfAnInstancedScenesShader()
    {
        const string shader = OutFolder + "refused.gdshader";
        const string inner = OutFolder + "refused.xscn";
        const string map = OutFolder + "refused_map.tscn";
        const string broken = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node2D\" parent=\".\"]\n";
        string tiled = TileSetScene(SceneExt("PackedScene", "refused_tile.tscn"), "ExtResource(\"1_i\")");
        string both = InstancingScene(inner)
            .Replace("</Control>", $"  <x:Instance Scene=\"{map}\" Name=\"Map\" />\n</Control>", StringComparison.Ordinal);
        return ShaWithFiles(
            [(shader, ShaCanvas), (inner, ShaFilePreview(shader)), (OutFolder + "refused_tile.tscn", broken), (map, tiled)],
            () =>
            {
                using var setting = new PreviewSettingScope();
                ProjectSettings.SetSetting(PreviewScriptsSetting, true);
                PreviewScene preview = XscnPreviewScene.Instantiate(both, BuiltPreviewPath, scriptsRequested: true);
                bool refused = preview.Root is null && preview.Issues.Any(issue => issue.Code == ConversionCodes.InstanceNotStripped);
                preview.Free();
                return Failures(
                    refused ? "" : $"setup: the preview was not refused for its tile: {PreviewProblems(preview)}",
                    ResourceLoader.HasCached(inner) ? $"{inner} is still cached after the refused preview was freed" : "",
                    ResourceLoader.HasCached(shader) ? $"{shader} is still cached after the refused preview was freed" : ""
                );
            }
        );
    }

    // A ColorRect whose material has a built-in shader that includes the file.
    private static string BuiltInShaderScene(string include) =>
        $"<ColorRect {PreviewWorldNamespace} Name=\"Root\" Material=\"{{M}}\">\n  <x:Resources>\n"
        + $"    <Shader x:Key=\"S\" Code=\"shader_type canvas_item;&#10;#include &quot;{include}&quot;&#10;\" />\n"
        + "    <ShaderMaterial x:Key=\"M\" Shader=\"{S}\" />\n  </x:Resources>\n</ColorRect>\n";

    // Previews the scene with one text in the file, frees it, and previews it again with another.
    private static string FreedShaderFailure(string what, string path, string head, string scene, bool scripts)
    {
        if (ResourceLoader.HasCached(path))
        {
            return $"setup: {what}: {path} is cached before the preview";
        }

        string first = head + "// first\n";
        string edited = head + "// edited\n";
        string before = PreviewedCode(path, first, scene, scripts);
        bool left = ResourceLoader.HasCached(path);
        string after = PreviewedCode(path, edited, scene, scripts);
        return Failures(
            before == first ? "" : $"{what}: the first preview has \"{Escaped(before)}\"",
            left ? $"{what}: {path} is still cached after the preview was freed" : "",
            after == edited ? "" : $"{what}: the preview after the edit has \"{Escaped(after)}\""
        );
    }

    // Writes the file, previews the scene, and gives the text the live preview has of the file, or why there is no preview.
    private static string PreviewedCode(string path, string text, string scene, bool scripts)
    {
        File.WriteAllText(Globalized(path), text);
        PreviewScene preview = XscnPreviewScene.Instantiate(scene, BuiltPreviewPath, scripts);
        string code = preview.Root is null ? PreviewProblems(preview) : CachedCode(path);
        preview.Free();
        return code;
    }

    // Never inlined: a wrapper this method read must be gone when the preview is freed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string CachedCode(string path)
    {
        using Variant code = ResourceLoader.GetCachedRef(path)?.Get("code") ?? default;
        return code.AsString();
    }

    // C378: a preview says it may hold files only when its document can make it hold one that letting go helps with.
    private static string APreviewSaysWhetherItMayHoldFiles()
    {
        const string plain = OutFolder + "plain.tscn";
        const string theme = OutFolder + "theme.tres";
        const string shader = OutFolder + "holds.gdshader";
        const string image = OutFolder + "holds.png";
        const string imported = "res://.godot/imported/preview_holds.res";
        const string root = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node\"]\n";
        string control = $"<Control {PreviewWorldNamespace} Name=\"Root\"";
        string nested = $"{control} Metadata.held='{{\"a\": [Resource(\"{plain}\")]}}' />\n";
        string bound = $"{control}>\n  <x:Connect Signal=\"Resized\" Method=\"Hide\" Binds='[Resource(\"{plain}\")]' />\n</Control>\n";
        (string What, string Scene, bool Scripts, bool Holds)[] rows =
        [
            ("a plain ColorRect", $"<ColorRect {PreviewWorldNamespace} Name=\"Root\" />\n", false, false),
            ("a scene that only instances another", InstancingScene(plain), false, false),
            ("a scene instanced with scripts kept", InstancingScene(plain), true, true),
            ("a scene held as a value", nested, false, true),
            ("a scene bound to a connection", bound, false, true),
            ("an imported texture", $"<TextureRect {PreviewWorldNamespace} Name=\"Root\" Texture=\"{image}\" />\n", false, false),
            ("a shader file", ShaFilePreview(shader), false, true),
            (
                "a built-in shader",
                BuiltInShaderScene(OutFolder + "absent.gdshaderinc").Replace("#include", "//", StringComparison.Ordinal),
                false,
                true
            ),
            ("a .tres theme", $"{control} Theme=\"{theme}\" />\n", false, true),
        ];
        return ShaWithFiles(
            [(plain, root), (theme, "[gd_resource type=\"Theme\" format=3]\n\n[resource]\n"), (shader, ShaCanvas)],
            () => ShaWithImport(image, imported, () => WithSavedTexture(imported, () => HoldsFilesFailures(rows)))
        );
    }

    // Saves a texture as the imported file of an image while the check runs.
    private static string WithSavedTexture(string path, Func<string> check)
    {
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        using var texture = new PlaceholderTexture2D();
        Error saved = ResourceSaver.Save(texture, path);
        try
        {
            return saved == Error.Ok ? check() : $"setup: saving {path} gave {saved}";
        }
        finally
        {
            DeleteFiles(path);
        }
    }

    private static string HoldsFilesFailures((string What, string Scene, bool Scripts, bool Holds)[] rows)
    {
        using var setting = new PreviewSettingScope();
        return Failures([
            .. rows.Select(row =>
            {
                ProjectSettings.SetSetting(PreviewScriptsSetting, row.Scripts);
                PreviewScene preview = XscnPreviewScene.Instantiate(row.Scene, BuiltPreviewPath, row.Scripts);
                string failure =
                    preview.Root is null ? $"{row.What}: no root: {PreviewProblems(preview)}"
                    : preview.HoldsFiles == row.Holds ? ""
                    : $"{row.What}: HoldsFiles is {preview.HoldsFiles}";
                preview.Free();
                return failure;
            }),
        ]);
    }

    // The strip of a document whose text includes the path gives exactly the reasons.
    private static string ShaTextFailure(string what, string path, params string[] whys) =>
        StrTextFailure(
            what,
            ReachTyped("Node", StrLine("metadata/s", $"#include \"{path}\"")),
            [.. whys.Select(why => ShaMessage("metadata/s", why))]
        );

    private static string ShaMessage(string property, string why) => StrMessage(BuiltPreviewPath, StrTarget, $"text in {property}", "#include", why);

    private static string ShaIncludes(string named, string why) => $"{named} has an #include that makes Godot load a file: {why}";

    // A Control with a ColorRect for each shader file, whose material uses it.
    private static string ShaFilePreview(params string[] shaders) =>
        $"<Control {PreviewWorldNamespace} Name=\"Root\">\n  <x:Resources>\n"
        + string.Concat(shaders.Select((shader, i) => $"    <ShaderMaterial x:Key=\"M{i}\" Shader=\"{shader}\" />\n"))
        + "  </x:Resources>\n"
        + string.Concat(shaders.Select((_, i) => $"  <ColorRect Name=\"Rect{i}\" Material=\"{{M{i}}}\" />\n"))
        + "</Control>\n";

    // Writes the files under the out folder, each character one byte, runs the check, and removes the folder.
    private static string ShaWithFiles((string Path, string Text)[] files, Func<string> check) =>
        WithOutFile(
            OutFolder + "sha_files.txt",
            "",
            () =>
            {
                foreach ((string path, string text) in files)
                {
                    string file = Globalized(path);
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllText(file, text, Encoding.Latin1);
                }

                return check();
            }
        );

    private static string ShaImport(string target) => $"[remap]\n\nimporter=\"texture\"\ntype=\"Texture2D\"\npath=\"{target}\"\n";

    // Runs the check with a file that an .import sidecar says is imported to the target, then deletes both.
    private static string ShaWithImport(string path, string target, Func<string> check)
    {
        File.WriteAllText(Globalized(path), "not an image\n");
        File.WriteAllText(Globalized(path + ".import"), ShaImport(target));
        try
        {
            return check();
        }
        finally
        {
            DeleteFiles(path, path + ".import");
        }
    }
}
