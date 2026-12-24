using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Tscn;

namespace GodotXaml.AddonChecks;

// The checks of a placeholder's path and of the text resources a preview with scripts off loads as they are on disk, since a
// text names them (XscnPreviewStrings.Verdicts).
public partial class Checks
{
    private const string NamedTres = OutFolder + "preview_named.tres";
    private const string NamedXres = OutFolder + "preview_named.xres";
    private const string NamedA = OutFolder + "preview_named_a.tres";
    private const string NamedB = OutFolder + "preview_named_b.tres";
    private const string NamedShader = OutFolder + "preview_named.gdshader";
    private const string NamedShare = "//host/share/x.tres";
    private const string NamedNotWritten =
        "is a text resource that is not written as Godot writes one, so the preview cannot check it; save it in Godot, or " + AllowScriptsHint;
    private const string NamedLeadsBack = "is a text resource that leads back to itself, straight or through the files it names; " + AllowScriptsHint;
    private const string NamedTooLong = "is a text resource too long to check; " + AllowScriptsHint;
    private const string NamedClean = "[gd_resource type=\"Gradient\" format=3]\n\n[resource]\nmetadata/x = 1\n";

    // C322: a placeholder that names a network or pipe path, itself or by a .remap beside no file, is refused, and one that
    // names a missing file stays. The two rows of a .remap to a share pin what the sidecar's own judge refuses; the row of the
    // shader file that includes a script proves that a kept placeholder is judged as a kept ext_resource is.
    private static string APreviewRefusesAPlaceholderOnANetworkPath()
    {
        const string missing = OutFolder + "preview_named_missing.tres";
        const string scene = OutFolder + "preview_named_scene.tscn";
        string[] paths = ["//host/share/x.tscn", @"\\host\share\x.tscn", "pipe://x", "/UNC/host/share/x.tscn", NamedShare];
        return Failures([
            .. paths.Select(path => PlaceholderRefusedWith(path, $"{XscnPreviewReferences.LoaderPath(path)} {StrIsRemote}")),
            ShaWithFiles(
                [(scene, "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Control\"]\n"), (NamedShader, ShaCanvas + ShaIncludeEvil)],
                () =>
                {
                    string kept = PlaceholderKept(missing);
                    WriteRemap(missing, NamedShare);
                    string shared = PlaceholderRefusedWith(
                        missing,
                        $"{missing} can load {NamedShare}, for which Godot may also read {NamedShare}.remap; {AllowScriptsHint}"
                    );
                    WriteRemap(missing, NamedShader);
                    string included = PlaceholderRefusedWith(missing, ShaIncludes($"{NamedShader}, loaded in place of {missing}", ShaScriptWhy));
                    WriteRemap(missing, "//host/share/x.tscn");
                    int issues = PlaceholderStrip(missing).Issues.Length;
                    return Failures(
                        kept,
                        Labeled("a .remap to a resource on a share", shared),
                        Labeled("a .remap to a shader file that includes a script", included),
                        issues == 1 ? "" : $"a .remap to a scene on a share gave {issues} issues, not 1",
                        Labeled("a clean scene", PlaceholderStripped(scene))
                    );
                }
            ),
        ]);
    }

    // The text of a resource file with the sections before its [resource] and the property lines in it.
    private static string NamedText(string type, string lines, string sections = "") =>
        $"[gd_resource type=\"{type}\" format=3]\n\n{sections}[resource]\n{lines}";

    private static string NamedExt(string type, string path, string id = "1_e") => $"[ext_resource type=\"{type}\" path=\"{path}\" id=\"{id}\"]\n";

    private static string NamedSub(string type, string lines, string id = "S") => $"[sub_resource type=\"{type}\" id=\"{id}\"]\n{lines}\n";

    // A resource of one ext_resource, which its metadata holds.
    private static string NamedReference(string type, string path) =>
        NamedText("Resource", "metadata/e = ExtResource(\"1_e\")\n", NamedExt(type, path) + "\n");

    private static string NamedRefuses(string named, string why) => $"{named} names a file the preview cannot accept: {why}";

    // The strip of a document whose BBCode names the text as a .tres gives exactly the reasons.
    private static string NamedFailure(string what, string text, params string[] whys) =>
        ShaWithFiles([(NamedTres, text)], () => ShaImageFailure(what, NamedTres, whys));

    // C323: a text resource that Godot loads with no harm previews when a string names it.
    private static string APreviewKeepsACleanNamedResource()
    {
        const string stepped = OutFolder + "preview_named_steps.tres";
        const string xres =
            "<GradientTexture2D xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" Gradient=\"{G}\">\n  <x:Resources>\n"
            + "    <Gradient x:Key=\"G\" />\n  </x:Resources>\n</GradientTexture2D>\n";
        const string image = "user://preview_named.png";
        return Failures(
            ShaWithFiles(
                [(NamedXres, xres)],
                () =>
                {
                    using var gradient = new Gradient();
                    using var texture = new GradientTexture2D { Gradient = gradient };
                    Error saved = ResourceSaver.Save(texture, NamedTres);
                    string text = File.ReadAllText(Globalized(NamedTres));
                    File.WriteAllText(Globalized(stepped), text.Replace("\" format=", "\" load_steps=2 format=", StringComparison.Ordinal));
                    return Failures(
                        saved == Error.Ok && !text.Contains("load_steps", StringComparison.Ordinal) ? "" : $"setup: {saved}: {text}",
                        StrSafePreview("a .tres Godot saved", StrLabelPreview($"[img]{NamedTres}[/img]")),
                        StrSafePreview("load_steps", StrLabelPreview($"[img]{stepped}[/img]")),
                        StrSafePreview("a .xres", StrLabelPreview($"[img]{NamedXres}[/img]")),
                        StrSafePreview("an include", StrShaderPreview($"#include \"{NamedTres}\"")),
                        StrSafePreview("two labels", NamedTwoLabels(NamedTres)),
                        // More than the files one preview reads.
                        StrTextFailure(
                            "300 texts",
                            ReachTyped(
                                "Node",
                                string.Concat(Enumerable.Range(1, 300).Select(i => StrLine($"metadata/m{i}", $"[img]{NamedTres}[/img]")))
                            )
                        )
                    );
                }
            ),
            ShaWithImport(
                image,
                "res://.godot/imported/preview_named.ctex",
                () => NamedFailure("an imported image", NamedReference("Texture2D", image))
            ),
            ShaWithFiles(
                [
                    (NamedA, NamedClean),
                    (NamedXres, xres),
                    (NamedShader, ShaCanvas),
                    (
                        NamedTres,
                        NamedText(
                            "Resource",
                            $"metadata/r = Resource(\"{NamedA}\")\n",
                            NamedExt("Gradient", NamedA) + NamedExt("Shader", NamedShader, "2_e") + NamedExt("Texture2D", NamedXres, "3_e") + "\n"
                        )
                    ),
                ],
                () => ShaImageFailure("clean references", NamedTres)
            )
        );
    }

    private static string NamedTwoLabels(string path)
    {
        string text = $"BbcodeEnabled=\"True\" Text={StrAttribute($"[img]{path}[/img]")} />\n";
        return $"<Control Name=\"Root\">\n  <RichTextLabel Name=\"A\" {text}  <RichTextLabel Name=\"B\" {text}</Control>\n";
    }

    // C324: a text resource that holds a script, or anything else the strip would change, is refused when a string names it.
    private static string APreviewRefusesANamedResourceTheStripWouldChange()
    {
        const string scripted = "script = ExtResource(\"1_e\")\n";
        string holds = $"{NamedTres} {StrIsResource}";
        string script = NamedExt("Script", StrScript) + "\n";
        (string What, string Text, string Why)[] rows =
        [
            (
                "a script on a sub-resource",
                NamedText("Resource", "metadata/s = SubResource(\"S\")\n", script + NamedSub("Resource", scripted)),
                holds
            ),
            ("a resource with a script", NamedReference("Resource", StrResource), NamedRefuses(NamedTres, $"{StrResource} {StrIsResource}")),
            ("a resource_path", NamedText("Gradient", "resource_path = \"res://x.tres\"\n"), holds),
            ("a preview_params", NamedText("VisualShader", "preview_params/x = 1\n"), holds),
            ("a NodePath", NamedText("Resource", "metadata/p = NodePath(\"../x\")\n"), holds),
            ("a scene", NamedText("PackedScene", ""), holds),
            ("a scene inside", NamedText("Resource", "metadata/s = SubResource(\"S\")\n", NamedSub("PackedScene", "")), holds),
            ("an unknown class", NamedText("PreviewNamedNoClass", ""), holds),
            (
                "two references of one id",
                NamedText("Resource", "metadata/e = ExtResource(\"1_e\")\n", script[..^1] + NamedExt("Gradient", NamedA) + "\n"),
                holds
            ),
            (
                "an id that climbs",
                NamedText("Resource", "", NamedSub("Gradient", "", "../q")),
                $"{NamedTres} holds a sub-resource with the id \"../q\", which Godot reads as part of a path; {AllowScriptsHint}"
            ),
            ("a script by a value", NamedText("Resource", $"metadata/x = Resource(\"{StrScript}\")\n"), holds),
            ("a header field", NamedClean.Replace("format=3", $"format=3 x=Resource(\"{StrScript}\")", StringComparison.Ordinal), holds),
            (
                "load_steps on a sub-resource",
                NamedText("Resource", "", NamedSub("Gradient", "").Replace("]", " load_steps=2]", StringComparison.Ordinal)),
                holds
            ),
        ];
        return Failures([
            ShaWithFiles(
                [(NamedTres, NamedText("Resource", scripted, script))],
                () => StrRefusedPreview("a script", StrLabelPreview($"[img]{NamedTres}[/img]"), StrRootMessage("text", holds))
            ),
            .. rows.Select(row => NamedFailure(row.What, row.Text, row.Why)),
            ShaWithFiles(
                [(NamedShader, ShaCanvas + ShaIncludeEvil), (NamedTres, NamedReference("Shader", NamedShader))],
                () => ShaImageFailure("a shader file", NamedTres, NamedRefuses(NamedTres, ShaIncludes(NamedShader, ShaScriptWhy)))
            ),
            NamedXresFailure(),
        ]);
    }

    private static string NamedXresFailure()
    {
        const string open = " xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\" ";
        string holds = $"{NamedXres} {StrIsResource}";
        (string What, string Text, string Why)[] rows =
        [
            ("a script", $"<Resource{open}Script=\"{StrScript}\" />\n", holds),
            (
                "a script on a sub-resource",
                $"<GradientTexture2D{open}Gradient=\"{{G}}\">\n  <x:Resources>\n    <Gradient x:Key=\"G\" Script=\"{StrScript}\" />\n"
                    + "  </x:Resources>\n</GradientTexture2D>\n",
                holds
            ),
            (
                "a resource with a script",
                $"<AtlasTexture{open}Atlas=\"{StrResource}\" />\n",
                NamedRefuses(NamedXres, $"{StrResource} {StrIsResource}")
            ),
        ];
        return Failures([
            .. rows.Select(row => ShaWithFiles([(NamedXres, row.Text)], () => ShaImageFailure($"a .xres with {row.What}", NamedXres, row.Why))),
            ShaWithFiles(
                [(NamedXres, "<Resource")],
                () => NamedStartFailure("a .xres that does not parse", NamedXres, $"{NamedXres} is a text resource that cannot be read: ")
            ),
        ]);
    }

    // The strip of a document whose BBCode names the file gives one message, whose reason starts so.
    private static string NamedStartFailure(string what, string path, string start)
    {
        (GodotXaml.Core.Conversion.ConversionIssue[] issues, _) = StrippedIssues(
            TscnReader.Read(ReachTyped("RichTextLabel", StrLine("text", $"[img]{path}[/img]")))
        );
        return issues.Length == 1 && issues[0].Message.StartsWith(StrImageMessage(StrTarget, "text in text", start), StringComparison.Ordinal)
            ? ""
            : $"{what} gave [{IssueText([.. issues])}], not one that starts with [{start}]";
    }

    // C325: a .tres is accepted only when its bytes are the ones Godot writes, but for one load_steps in the header.
    private static string APreviewRefusesANamedResourceGodotDoesNotWrite()
    {
        const string mark = "\u00EF\u00BB\u00BF";
        (string What, string Text)[] rows =
        [
            ("CRLF", NamedClean.Replace("\n", "\r\n", StringComparison.Ordinal)),
            ("a blank line more", NamedClean + "\n"),
            ("a comment", NamedClean + "; x\n"),
            ("a 0 byte", NamedClean + "\0\n" + NamedExt("Script", StrScript)),
            ("an invalid byte", NamedClean + "metadata/y = \"\u00FF\"\n"),
            ("a byte order mark", mark + NamedClean),
            ("load_steps twice", NamedClean.Replace(" format", " load_steps=2 load_steps=2 format", StringComparison.Ordinal)),
            ("load_steps after format", NamedClean.Replace("format=3", "format=3 load_steps=2", StringComparison.Ordinal)),
            ("load_steps that is no number", NamedClean.Replace(" format", " load_steps=\"2\" format", StringComparison.Ordinal)),
            ("a header field", NamedClean.Replace(" format", $" x=Resource(\"{StrScript}\") format", StringComparison.Ordinal)),
        ];
        return Failures([
            NamedFailure("as Godot writes it", NamedClean),
            NamedFailure("one load_steps", NamedClean.Replace(" format", " load_steps=2 format", StringComparison.Ordinal)),
            .. rows.Select(row => NamedFailure(row.What, row.Text, $"{NamedTres} {NamedNotWritten}")),
            ShaWithFiles(
                [(NamedTres, "[gd_resource type=\"Gradient\" format=3]\n\n[resource\n")],
                () => NamedStartFailure("a .tres that does not parse", NamedTres, $"{NamedTres} is a text resource that cannot be read: ")
            ),
        ]);
    }

    // C330: a .tres that names a file by any path but the whole one Godot saves is refused, since Godot reads the path as it is
    // written before it resolves it. A .xres is converted first, so its relative paths stay.
    private static string APreviewRefusesANamedResourceWithoutWholePaths()
    {
        const string mark = "\u00EF\u00BB\u00BF";
        const string relative = "preview_named_a.tres";
        const string evil = OutFolder + "preview_named_evil.tres";
        const string xres =
            "<Resource xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\">\n  <x:Prop Name=\"metadata/e\" Value='Resource(\""
            + relative
            + "\")' />\n</Resource>\n";
        string uid = ResourceUid.IdToText(ResourceUid.CreateId());
        string why =
            $"{NamedTres} is a text resource with a path that is not a whole res:// path, which Godot reads differently from this tool; save it in "
            + $"Godot, or {AllowScriptsHint}";
        (string What, string Text)[] rows =
        [
            ("a byte order mark before a relative path", NamedReference("Resource", mark + "preview_named_evil.tres")),
            ("a byte order mark before a share", NamedReference("Resource", mark + NamedShare)),
            ("a relative path", NamedReference("Gradient", relative)),
            (
                "a relative path beside an unregistered uid",
                NamedReference("Gradient", relative).Replace(" path=", $" uid=\"{uid}\" path=", StringComparison.Ordinal)
            ),
            ("a path that climbs", NamedReference("Gradient", $"{OutFolder}a/../{relative}")),
        ];
        TscnDocument document = ReferencedDocument(uid, "Resource");
        document = document with { ExtResources = [document.ExtResources[0] with { Uid = uid }] };
        return Failures(
            ShaWithFiles(
                [(NamedA, NamedClean), (evil, File.ReadAllText(Globalized(StrResource))), (NamedXres, xres)],
                () =>
                    Failures([
                        .. rows.Select(row =>
                        {
                            File.WriteAllText(Globalized(NamedTres), row.Text, System.Text.Encoding.Latin1);
                            return ShaImageFailure(row.What, NamedTres, why);
                        }),
                        StrSafePreview("a .xres with a relative path", StrLabelPreview($"[img]{NamedXres}[/img]")),
                    ])
            ),
            StrDocumentFailure(
                "an unregistered uid as an ext_resource's path",
                document,
                uid,
                $"{uid} has an extension no Godot loader claims, so a project loader script could run on load; {AllowScriptsHint}"
            )
        );
    }

    // C326: a resource that leads back to itself, one past 32 inside each other and one that costs too much to load are refused.
    private static string APreviewBoundsTheNamedResourcesItFollows()
    {
        string back = $"{NamedA} {NamedLeadsBack}";
        string costly = string.Concat(Enumerable.Range(1, 200).Select(i => StrLine($"metadata/m{i}", $"#include \"{NamedShader}\"")));
        return Failures(
            ShaWithFiles(
                [(NamedA, NamedReference("Resource", NamedB)), (NamedB, NamedReference("Resource", NamedA))],
                () => ShaImageFailure("two that name each other", NamedA, NamedRefuses(NamedA, NamedRefuses(NamedB, back)))
            ),
            ShaWithFiles(
                [(NamedA, NamedText("Resource", StrLine("metadata/t", $"[img]{NamedA}[/img]")))],
                () => ShaImageFailure("one that names itself in a text", NamedA, StrImageMessage("the resource", "text in metadata/t", back, NamedA))
            ),
            ShaWithFiles(
                [(NamedA, NamedReference("Shader", NamedShader)), (NamedShader, $"{ShaCanvas}#include \"{NamedA}\"\n")],
                () => ShaImageFailure("one through a shader file", NamedA, NamedRefuses(NamedA, ShaIncludes(NamedShader, back)))
            ),
            ShaWithFiles(NamedChain(32), () => ShaImageFailure("a chain of 32", NamedLink(1))),
            ShaWithFiles(NamedChain(33), NamedChainFailure),
            ShaWithFiles(
                [(NamedShader, ShaPadding(300_000)), (NamedTres, NamedText("Resource", costly))],
                () => ShaImageFailure("a costly resource", NamedTres, $"{NamedTres} {NamedTooLong}")
            )
        );
    }

    // A chain past the limit is refused from its first link, and as well when the links after that are judged before it.
    private static string NamedChainFailure()
    {
        string whole = Enumerable.Range(1, 32).Reverse().Aggregate($"{NamedLink(33)} {NamedTooLong}", (why, i) => NamedRefuses(NamedLink(i), why));
        string lines = StrLine("metadata/a", $"[img]{NamedLink(2)}[/img]") + StrLine("metadata/b", $"[img]{NamedLink(1)}[/img]");
        return Failures(
            ShaImageFailure("a chain of 33", NamedLink(1), whole),
            StrTextFailure(
                "a chain of 33 after its second link",
                ReachTyped("Node", lines),
                StrImageMessage(StrTarget, "text in metadata/b", $"{NamedLink(1)} {NamedTooLong}")
            )
        );
    }

    private static string NamedLink(int number) => $"{OutFolder}preview_named_{number}.tres";

    // Resources that each reference the next, the last a clean one.
    private static (string Path, string Text)[] NamedChain(int count) =>
        [.. Enumerable.Range(1, count).Select(i => (NamedLink(i), i == count ? NamedClean : NamedReference("Resource", NamedLink(i + 1))))];

    // C327: what a named resource opens or includes is judged as the document's own is.
    private static string APreviewJudgesWhatANamedResourceOpens()
    {
        const string rel = "res://preview_named_rel.gd";
        const string beside = OutFolder + "preview_named_beside.gd";
        const string script = "extends RefCounted\n";
        string remote = NamedRefuses(NamedTres, $"{NamedShare} {StrIsRemote}");
        string both =
            $"[gd_scene format=3]\n\n[ext_resource type=\"Texture2D\" path=\"{StrResource}\" id=\"1_e\"]\n\n"
            + "[node name=\"Root\" type=\"Node\"]\nmetadata/e = ExtResource(\"1_e\")\n\n"
            + $"[node name=\"Target\" type=\"RichTextLabel\" parent=\".\"]\n{StrLine("text", StrImage)}";
        File.WriteAllText(Globalized(rel), script);
        try
        {
            return Failures(
                NamedFailure(
                    "a load_path",
                    NamedText("CompressedTexture2D", StrLine("load_path", OpenedShare)),
                    $"{NamedTres}: the resource has a path in load_path that Godot opens: {OpenedShare} {StrIsRemote}"
                ),
                NamedFailure(
                    "a drawing",
                    NamedText("DPITexture", StrLine("_source", "<image/>")),
                    $"{NamedTres}: the resource has a drawing in _source that holds the word image, by which Godot could open a file it names; "
                        + AllowScriptsHint
                ),
                NamedFailure(
                    "a [resource]'s relative include",
                    NamedText("Shader", StrLine("code", "#include \"preview_named_rel.gd\"")),
                    StrMessage(NamedTres, "the resource", "text in code", "#include", $"{rel} is a script; {AllowScriptsHint}")
                ),
                ShaWithFiles(
                    [
                        (beside, script),
                        (NamedTres, NamedText("Resource", "", NamedSub("Shader", StrLine("code", "#include \"preview_named_beside.gd\"")))),
                    ],
                    () =>
                        ShaImageFailure(
                            "a sub-resource's relative include",
                            NamedTres,
                            StrMessage(NamedTres, "sub-resource S", "text in code", "#include", $"{beside} is a script; {AllowScriptsHint}")
                        )
                ),
                NamedFailure("a reference to a share", NamedReference("Resource", NamedShare), remote),
                NamedFailure("a value on a share", NamedText("Resource", $"metadata/x = Resource(\"{NamedShare}\")\n"), remote),
                NamedFailure(
                    "a value with a script",
                    NamedText("Resource", $"metadata/x = Resource(\"{StrResource}\")\n"),
                    NamedRefuses(NamedTres, $"{StrResource} {StrIsResource}")
                ),
                NamedFailure(
                    "a reference of an unknown class",
                    NamedReference("PreviewNamedNoClass", PreviewPlainPath),
                    NamedRefuses(
                        NamedTres,
                        $"{PreviewPlainPath} is declared as PreviewNamedNoClass, a class neither Godot nor the addon's metadata knows, so it may be "
                            + $"a script; {AllowScriptsHint}"
                    )
                ),
                StrTextFailure(
                    "a resource an ext_resource and a string name",
                    both,
                    StrImageMessage(StrTarget, "text in text", $"{StrResource} {StrIsResource}")
                )
            );
        }
        finally
        {
            DeleteFiles(rel);
        }
    }

    // C328: a text resource with another extension, one loaded in another path's place, one with a sidecar and a scene stay
    // refused, clean or not.
    private static string APreviewRefusesAResourceNotNamedByItsOwnPath()
    {
        const string json = OutFolder + "preview_named.json";
        const string other = OutFolder + "preview_named.gdshaderinc";
        const string scene = OutFolder + "preview_named.tscn";
        return Failures(
            ShaWithFiles(
                [(NamedTres, NamedClean), (json, "{}")],
                () =>
                {
                    WriteRemap(json, NamedTres);
                    return ShaImageFailure("a .remap to it", json, $"{NamedTres}, loaded in place of {json} {StrMayHoldScript}");
                }
            ),
            ShaWithFiles(
                [(NamedTres, NamedClean), (NamedA, NamedClean)],
                () =>
                {
                    WriteRemap(NamedTres, NamedA);
                    return ShaImageFailure("a .remap beside it", NamedTres, $"{NamedTres} {StrMayHoldScript}");
                }
            ),
            ShaWithFiles(
                [(NamedTres, NamedClean), (NamedTres + ".import", ShaImport("res://.godot/imported/preview_named.ctex"))],
                () => ShaImageFailure("a .import beside it", NamedTres, $"{NamedTres} {StrMayHoldScript}")
            ),
            ShaWithFiles([(other, NamedClean)], () => ShaImageFailure("another extension", other, $"{other} {StrMayHoldScript}")),
            ShaWithFiles(
                [(scene, "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node\"]\n")],
                () => ShaImageFailure("a clean scene", scene, $"{scene} is a scene the preview cannot strip in place; {AllowScriptsHint}")
            )
        );
    }

    // C329: every .tres of the repo the judge accepts is one the strip changes nothing of, whose references it accepts too.
    private static string TheStripChangesNothingOfAnAcceptedResource()
    {
        string project = Globalized("res://");
        string[] files =
        [
            .. new[] { Path.Combine(project, "checks", "cases"), Path.Combine(project, "..", "tests", "fixtures") }
                .SelectMany(folder => Directory.EnumerateFiles(Path.GetFullPath(folder), "*.tres", SearchOption.AllDirectories))
                .Select(file => ProjectSettings.LocalizePath(file.Replace('\\', '/')))
                .Order(StringComparer.Ordinal),
        ];
        string[] accepted = [.. files.Where(file => new XscnPreviewStrings.Verdicts().Of(file).Refusal is null)];
        return Failures([
            accepted.Length >= 10 ? "" : $"{accepted.Length} of {files.Length} files are accepted",
            .. accepted.Select(NamedStripFailure),
        ]);
    }

    private static string NamedStripFailure(string file)
    {
        TscnDocument document = TscnReader.Read(Godot.FileAccess.GetFileAsString(file));
        document = document with
        {
            ExtResources = [.. document.ExtResources.Select(ext => ext with { Path = XscnLoading.Localized(file, ext.Path) })],
        };
        var verdicts = new XscnPreviewStrings.Verdicts();
        IEnumerable<string> refused = document
            .ExtResources.Select(ext => verdicts.Of(XscnPreviewReferences.ResolvedPath(ext)).Refusal)
            .OfType<string>();
        string stripped = TscnWriter.Write(XscnPreviewScene.WithoutScripts(document));
        return Failures(
            stripped == TscnWriter.Write(document) ? "" : $"the strip changes {file}",
            string.Concat(refused.Select(why => $"{file} is accepted and references a refused file: {why}"))
        );
    }
}
