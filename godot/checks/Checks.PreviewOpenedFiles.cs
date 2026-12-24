using System;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Tscn;

namespace GodotXaml.AddonChecks;

// The checks of the files Godot opens by a resource's property, or by a sidecar of the file it loads, in a preview with
// scripts off (XscnPreviewStrings.OpenedRefusals, XscnPreviewReferences).
public partial class Checks
{
    private const string OpenedPlace = "sub-resource R";
    private const string OpenedShare = "//host/x";
    private const string OpenedDrawing = "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"4\" height=\"4\"/></svg>";
    private const string OpenedTranslations = "internationalization/locale/translation_remaps";
    private const string OpenedA = "user://preview_opened_a.json";
    private const string OpenedB = "user://preview_opened_b.json";
    private const string OpenedC = "user://preview_opened_c.json";
    private const string OpenedPng = "user://preview_opened_number.png";
    private const string OpenedImported = "res://.godot/imported/preview_opened.res";
    private const string OpenedRootImport = "res://.import";
    private const string OpenedRootRemap = "res://.remap";

    // C312: a path Godot opens as it sets a texture's load_path or a video stream's file is refused when it is a network or
    // pipe path, is too long to check or is no plain text, on any class that may be one, and stays when it is local.
    private static string APreviewJudgesThePathAResourceOpens()
    {
        string[] remote =
        [
            "//host/share/x.png",
            @"\\host\share\x.png",
            "pipe://x",
            "PIPE://x",
            "/UNC/host/share/x.tres",
            @"\UNC\host\x.png",
            "/pipe/x",
            "UNC/host/x:/y.gd",
            @"foo bar\..\UNC\host\share\x:/y.tres",
        ];
        (string Type, string Property)[] classes =
        [
            ("CompressedTexture3D", "load_path"),
            ("CompressedTexture2DArray", "load_path"),
            ("VideoStreamTheora", "file"),
        ];
        // 4.7 does not know the second, and neither version the first.
        string[] oldOrNew = ["StreamTexture", "StreamedTexture2D"];
        (string Type, string Line)[] kept =
        [
            ("CompressedTexture2D", "load_path = \"res://a.ctex\"\n"),
            ("CompressedTexture2D", "load_path = \"user://a.ctex\"\n"),
            ("CompressedTexture2D", "load_path = \"\"\n"),
            ("CompressedTexture2D", "load_path = null\n"),
            ("VideoStreamTheora", "file = \"res://a.ogv\"\n"),
            ("Gradient", StrLine("load_path", OpenedShare)),
            ("CompressedTexture2D", StrLine("metadata/load_path", OpenedShare)),
        ];
        return Failures([
            .. remote.Select(path => OpenedFailure("CompressedTexture2D", StrLine("load_path", path), OpenedPathMessage("load_path", path))),
            .. classes.Select(row => OpenedFailure(row.Type, StrLine(row.Property, OpenedShare), OpenedPathMessage(row.Property, OpenedShare))),
            .. oldOrNew.Select(type => OpenedByNameFailure(type, StrLine("load_path", OpenedShare), OpenedPathMessage("load_path", OpenedShare))),
            .. kept.Select(row => OpenedFailure(row.Type, row.Line)),
            StrTextFailure("file on a node", ReachTyped("Node", StrLine("file", OpenedShare))),
            OpenedFailure(
                "CompressedTexture2D",
                StrLine("load_path", "res://" + new string('a', 4994)),
                $"{OpenedPlace} has a path in load_path that is too long to check; {AllowScriptsHint}"
            ),
            OpenedFailure("CompressedTexture2D", $"load_path = &\"{OpenedShare}\"\n", OpenedPathMessage("load_path", OpenedShare)),
            OpenedFailure("CompressedTexture2D", $"load_path = [\"{OpenedShare}\"]\n", OpenedJoined("load_path")),
            OpenedFailure("CompressedTexture2D", $"load_path = NodePath(\"{OpenedShare}\")\n", OpenedJoined("load_path")),
            StrTextFailure(
                "load_path = a sub-resource",
                "[gd_scene format=3]\n\n[sub_resource type=\"Gradient\" id=\"G\"]\n\n[sub_resource type=\"CompressedTexture2D\" id=\"R\"]\n"
                    + "load_path = SubResource(\"G\")\n\n[node name=\"Root\" type=\"Node\"]\nmetadata/r = SubResource(\"R\")\n",
                StrJoinedMessage(OpenedPlace, "load_path")
            ),
        ]);
    }

    // C313: a uid is judged by the file it is registered to, which Godot opens, and one Godot reads no id in is refused.
    private static string APreviewJudgesTheFileAnOpenedUidNames()
    {
        const string share = "//host/share/x.ctex";
        const string unreadable = "uid://./x";
        return Failures(
            WithRegisteredUid(share, uid => OpenedFailure("CompressedTexture2D", StrLine("load_path", uid), OpenedPathMessage("load_path", share))),
            WithRegisteredUid("res://a.ctex", uid => OpenedFailure("CompressedTexture2D", StrLine("load_path", uid))),
            OpenedFailure("CompressedTexture2D", StrLine("load_path", ResourceUid.IdToText(ResourceUid.CreateId()))),
            OpenedFailure(
                "CompressedTexture2D",
                StrLine("load_path", unreadable),
                $"{OpenedPlace} has a path in load_path that Godot opens: a path Godot reads differently from this tool; {AllowScriptsHint}"
            )
        );
    }

    // C314: a drawing that holds the word image, by which an SVG names a file, is refused in any letter case.
    private static string APreviewRefusesADrawingThatNamesAnImage()
    {
        const string message =
            OpenedPlace + " has a drawing in _source that holds the word image, by which Godot could open a file it names; " + AllowScriptsHint;
        string[] refused = ["<image href=\"C:/x.png\"/>", "<IMAGE", "<svg:image", "<rect id=\"myImage\"/>"];
        return Failures([
            .. refused.Select(text => OpenedFailure("DPITexture", StrLine("_source", text), message)),
            .. refused.Select(text => OpenedFailure("DPITexture", $"_source = &{StrLiteral(text)}\n", message)),
            OpenedFailure("DPITexture", "_source = [\"<image/>\"]\n", OpenedJoined("_source")),
            OpenedByNameFailure("OldSvg", StrLine("_source", "<image"), message),
            OpenedFailure("Gradient", StrLine("_source", "<image")),
            OpenedFailure("DPITexture", StrLine("_source", OpenedDrawing)),
            OpenedFailure("DPITexture", "_source = \"\"\n"),
            OpenedFailure("DPITexture", "_source = null\n"),
        ]);
    }

    // C315: a font whose bytes may hold SVG glyphs, plain, compressed, as hex or at an offset, is refused, and so is a font
    // that is no packed byte array, which Godot converts to one.
    private static string APreviewRefusesAFontThatMayHoldDrawings()
    {
        const string message =
            OpenedPlace + " has a font in data that may hold SVG glyphs, by which Godot could open a file they name; " + AllowScriptsHint;
        string unpacked = $"{OpenedPlace} has a font in data that is not a packed byte array; {AllowScriptsHint}";
        string[] marks = ["SVG ", "wOFF", "wOF2", "/sfnts"];
        string[] refused = [.. marks.SelectMany(mark => new[] { mark + "\0abc", "\0ab" + mark + "cd", "\0abc" + mark })];
        string[] kept = ["", "\0\u0001OS/2glyf", "svg abc", "abcSVG"];
        return Failures([
            .. refused.Select(text => OpenedFailure("FontFile", OpenedData(text), message)),
            .. refused.Select(text => OpenedByNameFailure("DynamicFontData", OpenedData(text), message)),
            .. kept.Select(text => OpenedFailure("FontFile", OpenedData(text))),
            OpenedFailure("FontFile", "data = [83, 86, 71, 32]\n", unpacked),
            OpenedFailure("FontFile", "data = null\n"),
            OpenedFailure("AudioStreamWAV", OpenedData("SVG ")),
        ]);
    }

    // C316: a referenced resource and a referenced scene are judged the same, the message naming the file.
    private static string APreviewJudgesTheOpenedPathsOfAReferencedFile()
    {
        const string resource = OutFolder + "opened.tres";
        const string scene = OutFolder + "opened.tscn";
        const string why = "has a path in load_path that Godot opens: " + OpenedShare + " " + StrIsRemote;
        string line = StrLine("load_path", OpenedShare);
        return Failures(
            Labeled(
                "a .tres",
                WithOutFile(
                    resource,
                    "[gd_resource type=\"CompressedTexture2D\" format=3]\n\n[resource]\n" + line,
                    () => RefusedWith(resource, $"{resource}: the resource {why}")
                )
            ),
            Labeled(
                "a .tscn",
                WithOutFile(scene, ReachSubResource("CompressedTexture2D", line), () => RefusedWith(scene, $"{scene}: {OpenedPlace} {why}"))
            )
        );
    }

    // C317: Godot may read the .remap of the file it loads in a path's place, and of that file's translations, so one that
    // is there refuses the path, however the document names it.
    private static string APreviewRefusesASidecarOfAFileLoadedInAPathsPlace()
    {
        const string share = "//host/share/x.tres";
        return WithOpenedJson(() =>
        {
            WriteRemap(OpenedA, OpenedB);
            string plain = Failures(OpenedKept("a .remap to a file with none", OpenedA), OpenedTextFailure("a .remap to a file with none"));
            WriteRemap(OpenedB, OpenedB);
            string clean = OpenedSidecarFailure("a clean .remap of the target", OpenedB, OpenedB);
            File.WriteAllText(Globalized(OpenedB + ".remap"), "");
            string empty = OpenedSidecarFailure("an empty .remap of the target", OpenedB, OpenedB);
            WriteRemap(OpenedA, OpenedA);
            string itself = Failures(OpenedKept("a .remap to the file itself", OpenedA), OpenedTextFailure("a .remap to the file itself"));
            WriteRemap(OpenedA, share);
            string remote = OpenedTextFailure("a .remap to a share", $"{share}, loaded in place of {OpenedA} {StrIsRemote}");
            DeleteFiles(OpenedA + ".remap", OpenedB + ".remap");
            WriteRemap(OpenedC, OpenedC);
            string translated = WithTranslations(
                () => OpenedSidecarFailure("a translation of a translation", OpenedB, OpenedC),
                (OpenedA, OpenedB),
                (OpenedB, OpenedC)
            );
            return Failures(plain, clean, empty, itself, remote, translated);
        });
    }

    // C318: the same for the file an importer loads for a source.
    private static string APreviewRefusesASidecarOfAnImportTarget()
    {
        const string source = "user://preview_opened.png";
        const string target = "res://.godot/imported/preview_opened.res";
        const string other = "res://.godot/imported/preview_opened_de.res";
        Directory.CreateDirectory(Globalized("res://.godot/imported"));
        File.WriteAllText(Globalized(source), "not an image\n");
        File.WriteAllText(Globalized(source + ".import"), $"[remap]\n\nimporter=\"gxaml\"\ntype=\"Resource\"\npath=\"{target}\"\n");
        using var box = new StyleBoxFlat();
        try
        {
            Error saved = ResourceSaver.Save(box, target);
            if (saved != Error.Ok)
            {
                return $"setup: saving {target} gave {saved}";
            }

            string plain = OpenedKept("a target with no .remap", source);
            WriteRemap(target, target);
            string sided = RefusedWith(source, OpenedImportMessage(source, target, target));
            DeleteFiles(target + ".remap");
            WriteRemap(other, other);
            string translated = WithTranslations(() => RefusedWith(source, OpenedImportMessage(source, target, other)), (target, other));
            return Failures(plain, Labeled("a target with a .remap", sided), Labeled("a target's translation with a .remap", translated));
        }
        finally
        {
            DeleteFiles(source, source + ".import", target, target + ".remap", other + ".remap");
        }
    }

    // C319: a font_path, by which Godot 3's font named its file, is refused whatever file it names, since Godot reads that
    // file as the font and nothing judges its bytes.
    private static string APreviewRefusesAFontFilesPath()
    {
        const string message =
            OpenedPlace + " has a font file in font_path, whose SVG glyphs could make Godot open a file they name; " + AllowScriptsHint;
        // A class nothing knows may be a visual shader's node as well, which has a rule of its own for a list.
        const string inShader =
            OpenedPlace
            + " has a value in font_path that a visual shader would join into code the preview cannot check: it holds text or a resource inside "
            + "a list or dictionary; "
            + AllowScriptsHint;
        string[] refused = ["font_path = \"//host/x.ttf\"\n", "font_path = \"res://a.ttf\"\n", "font_path = [\"res://a.ttf\"]\n"];
        string[] kept = ["font_path = \"\"\n", "font_path = null\n"];
        return Failures([
            .. refused.Select(line => OpenedFailure("FontFile", line, message)),
            .. refused[..2].Select(line => OpenedByNameFailure("DynamicFontData", line, message)),
            OpenedByNameFailure("DynamicFontData", refused[2], message, inShader),
            .. kept.Select(line => OpenedFailure("FontFile", line)),
            .. kept.Select(line => OpenedByNameFailure("DynamicFontData", line)),
            OpenedFailure("Gradient", refused[0]),
        ]);
    }

    // C320: an .import sidecar with no plain path can give the importer an empty path, for which Godot reads the files named
    // .import and .remap in the project's root: one that is there refuses the source, and with neither it is kept.
    private static string APreviewRefusesAnImportSidecarThatMayNameNoFile()
    {
        const string untyped = "[remap]\n\nimporter=\"gxaml\"\n";
        const string typed = untyped + "type=\"Resource\"\n";
        return WithOpenedImport(() =>
        {
            string neither = OpenedUnnamedFailure("a type alone and no root file", typed);
            WriteOpenedRootImport();
            string sided = Failures(
                Godot.FileAccess.FileExists(".import") ? "" : "setup: Godot does not see the root .import",
                OpenedUnnamedFailure("a type alone and a root .import", typed, ".import"),
                OpenedUnnamedFailure("a feature's path and a root .import", $"{typed}path.nosuchfeature=\"{OpenedB}\"\n", ".import"),
                OpenedUnnamedFailure("no type, no path and a root .import", untyped, ".import"),
                OpenedUnnamedFailure("a path and a root .import", $"{typed}path=\"{OpenedImported}\"\n")
            );
            DeleteFiles(OpenedRootImport);
            WriteRemap("res://", OpenedB);
            return Failures(neither, sided, OpenedUnnamedFailure("a type alone and a root .remap", typed, ".remap"));
        });
    }

    // C321: a number in a sidecar ends where Godot ends it, and the character that ends it starts the next key or tag.
    private static string APreviewEndsASidecarsNumberWhereGodotDoes()
    {
        const string typed = "[remap]\n\ntype=\"Resource\"\n";
        const string honest = "a=1\nb=-1.5\nc=1e-05\nd=2.5E+3\ne=[1, 2.0, -3e2]\nf=1.\n";
        return WithOpenedImport(() =>
        {
            string value = OpenedNumberFailure(
                "a value after a number",
                $"{typed}x=1ee[y=Resource(\"{StrScript}\")]\n",
                $"{OpenedPng}'s .import sidecar holds a Resource() or Object() value, which Godot loads as it reads the sidecar; {AllowScriptsHint}"
            );
            string target = OpenedNumberFailure(
                "a path after a number and a bracket",
                $"{typed}x=1ee[deps]\ny=\"\"\npath=\"{StrResource}\"\n",
                $"{OpenedPng} is imported to {StrResource}, a text resource the preview cannot strip in place; {AllowScriptsHint}"
            );
            WriteOpenedRootImport();
            string[] joined = ["1eepath", "1.2.path", "1e5.path"];
            string unnamed = Failures([
                .. joined.Select(key => OpenedUnnamedFailure($"{key} is no path", $"{typed}importer={key}=\"{OpenedImported}\"\n", ".import")),
                OpenedUnnamedFailure("the numbers Godot writes", $"{typed}{honest}path=\"{OpenedImported}\"\n"),
            ]);
            DeleteFiles(OpenedRootImport, OpenedA + ".import");
            File.WriteAllText(Globalized(OpenedA + ".remap"), $"[remap]\n\nx=1eepath=\"{OpenedB}\"\npath=\"{StrResource}\"\n");
            string remap = Failures(
                OpenedKept("a .remap that starts with a number", OpenedA),
                OpenedTextFailure("a .remap that starts with a number")
            );
            return Failures(value, target, unnamed, remap);
        });
    }

    // An image, which only the importer loads, with the .import sidecar is refused with the message by an ext_resource and by
    // a whole preview, which runs no script.
    private static string OpenedNumberFailure(string what, string sidecar, string message)
    {
        File.WriteAllText(Globalized(OpenedPng), "not an image\n");
        File.WriteAllText(Globalized(OpenedPng + ".import"), sidecar);
        return Failures(
            Labeled($"{what}, by an ext_resource", RefusedWith(OpenedPng, message)),
            StrRefusedPreview($"{what}, by a whole preview", ReferencingResource(OpenedPng), message, location: OpenedPng)
        );
    }

    // Runs the check with the JSON files, an importer's output and no .import or .remap in the project's root, then deletes
    // what it may have written.
    private static string WithOpenedImport(Func<string> check) =>
        WithOpenedJson(() =>
        {
            DeleteFiles(OpenedRootImport, OpenedRootRemap);
            Directory.CreateDirectory(Globalized("res://.godot/imported"));
            using var box = new StyleBoxFlat();
            try
            {
                Error saved = ResourceSaver.Save(box, OpenedImported);
                return saved == Error.Ok ? check() : $"setup: saving {OpenedImported} gave {saved}";
            }
            finally
            {
                DeleteFiles(OpenedRootImport, OpenedRootRemap, OpenedImported, OpenedA + ".import", OpenedPng, OpenedPng + ".import");
            }
        });

    // The root's .import names a kept file, so that res://, which it stands for as well, is not refused for it.
    private static void WriteOpenedRootImport() =>
        File.WriteAllText(Globalized(OpenedRootImport), $"[remap]\n\nimporter=\"gxaml\"\ntype=\"Resource\"\npath=\"{OpenedImported}\"\n");

    // The first JSON file with the .import sidecar is refused for the root's file by an ext_resource and BBCode, or kept when
    // none is given.
    private static string OpenedUnnamedFailure(string what, string sidecar, string? read = null)
    {
        File.WriteAllText(Globalized(OpenedA + ".import"), sidecar);
        if (read is null)
        {
            return Failures(OpenedKept(what, OpenedA), OpenedTextFailure(what));
        }

        string why = $"{OpenedA}'s .import sidecar may name no file, and Godot then reads the project's own {read}; {AllowScriptsHint}";
        return Failures(Labeled($"{what}, by an ext_resource", RefusedWith(OpenedA, why)), OpenedTextFailure(what, why));
    }

    // The strip of a scene that holds the one sub-resource R of the class with the lines gives exactly the messages.
    private static string OpenedFailure(string type, string lines, params string[] messages) =>
        StrTextFailure(
            $"{type} with {Escaped(lines)}",
            ReachSubResource(type, lines),
            [.. messages.Select(message => $"{BuiltPreviewPath}: {message}")]
        );

    // The same of the judge of the strings alone, for a class name the engine may not know: the strip refuses a document with
    // one before it asks that judge.
    private static string OpenedByNameFailure(string type, string lines, params string[] messages)
    {
        TscnDocument document = TscnReader.Read(ReachSubResource(type, lines));
        string[] found = [.. XscnPreviewStrings.Refusals(document, BuiltPreviewPath, new XscnPreviewStrings.Verdicts())];
        return found.SequenceEqual(messages.Select(message => $"{BuiltPreviewPath}: {message}"), StringComparer.Ordinal)
            ? ""
            : $"{type} with {Escaped(lines)} was judged [{string.Join("; ", found)}], not [{string.Join("; ", messages)}]";
    }

    private static string OpenedPathMessage(string property, string path) =>
        $"{OpenedPlace} has a path in {property} that Godot opens: {path} {StrIsRemote}";

    private static string OpenedJoined(string property) => StrJoinedMessage(OpenedPlace, property)[(BuiltPreviewPath.Length + 2)..];

    // A data line of the bytes of the text, each character one byte.
    private static string OpenedData(string text) => $"data = PackedByteArray({string.Join(", ", Encoding.Latin1.GetBytes(text))})\n";

    private static string OpenedImportMessage(string source, string target, string sided) =>
        $"{source} is imported to {target}, for which Godot may also read {sided}.remap; {AllowScriptsHint}";

    // Runs the check with a new uid registered to the path.
    private static string WithRegisteredUid(string path, Func<string, string> check)
    {
        long id = ResourceUid.CreateId();
        ResourceUid.AddId(id, path);
        try
        {
            return Labeled($"a uid of {path}", check(ResourceUid.IdToText(id)));
        }
        finally
        {
            ResourceUid.RemoveId(id);
        }
    }

    // Runs the check with each path's one translation.
    private static string WithTranslations(Func<string> check, params (string Path, string Target)[] translations)
    {
        using var previous = new PreviewSettingScope(OpenedTranslations);
        using var remaps = new Godot.Collections.Dictionary();
        foreach ((string path, string target) in translations)
        {
            remaps[path] = new[] { $"{target}:de" };
        }

        ProjectSettings.SetSetting(OpenedTranslations, remaps);
        return check();
    }

    // Runs the check with the three JSON files, then deletes them and their .remap sidecars.
    private static string WithOpenedJson(Func<string> check) =>
        StrWithUserJson(OpenedA, _ => StrWithUserJson(OpenedB, _ => StrWithUserJson(OpenedC, _ => check())));

    private static string OpenedKept(string what, string path)
    {
        (string[] messages, bool kept) = StrippedReference(path);
        return Labeled(what, KeptFailure(messages, kept));
    }

    // An [img] of the first JSON file is refused for the reasons, or not at all.
    private static string OpenedTextFailure(string what, params string[] whys) =>
        StrTextFailure(
            $"{what}, by BBCode",
            ReachTyped("RichTextLabel", StrLine("text", $"[img]{OpenedA}[/img]")),
            [.. whys.Select(why => StrImageMessage(StrTarget, "text in text", why))]
        );

    // The first JSON file is refused for the sidecar by an ext_resource, a Resource() value and BBCode.
    private static string OpenedSidecarFailure(string what, string loaded, string sided)
    {
        string why = $"{OpenedA} can load {loaded}, for which Godot may also read {sided}.remap; {AllowScriptsHint}";
        TscnDocument valued = TscnReader.Read($"[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node\"]\nmetadata/r = Resource(\"{OpenedA}\")\n");
        ConversionIssue[] issues = StrippedIssues(valued).Issues;
        return Failures(
            Labeled($"{what}, by an ext_resource", RefusedWith(OpenedA, why)),
            issues.Select(issue => issue.Message).SequenceEqual([why], StringComparer.Ordinal)
                ? ""
                : $"{what}, by a Resource() value, gave [{IssueText([.. issues])}], not [{why}]",
            OpenedTextFailure(what, why)
        );
    }
}
