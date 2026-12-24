using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.AddonChecks;

// The checks of the text a preview with scripts off refuses because it makes Godot load a file that could run code
// (XscnPreviewStrings).
public partial class Checks
{
    private const string StrMarker = "preview_str_ran";
    private const string StrScript = CasesPath + "preview_str_evil.gd";
    private const string StrScene = CasesPath + "preview_str_evil.tscn";
    private const string StrResource = CasesPath + "preview_str_evil.tres";

    // Godot runs a script's static initialiser on its first load alone, so this one is named only by the first BBCode row,
    // which shows that BBCode loads a script when nothing refuses it, and by the row that allows scripts.
    private const string StrImageResource = CasesPath + "preview_str_evil_image.tres";
    private const string StrShaderInclude = CasesPath + "preview_str_safe.gdshaderinc";
    private const string StrLabelScene = CasesPath + "preview_str_label.tscn";
    private const string StrImage = "[img]" + StrResource + "[/img]";
    private const string StrInclude = "#include \"" + StrScript + "\"";
    private const string StrTarget = "node \"Target\"";
    private const string StrIsResource = "is a text resource that holds a script or something else the preview would strip; " + AllowScriptsHint;
    private const string StrMayHoldScript = "is a text resource, which may hold a script; " + AllowScriptsHint;
    private const string StrIsRemote = "is a network or pipe path; " + AllowScriptsHint;

    // C273: a shader include in every form Godot's preprocessor reads that names a script, a scene or a resource is
    // refused, and one that names nothing is not.
    private static string APreviewRefusesAShaderIncludeThatCouldRunCode()
    {
        const string script = StrScript + " is a script; " + AllowScriptsHint;
        const string absent = "#include \"" + CasesPath + "preview_str_absent.gdshaderinc\"";
        (string What, string Code, string Why)[] rows =
        [
            ("a script", StrInclude, script),
            ("no closing quote", StrInclude[..^1], script),
            ("an odd quote and a comment", "\"\n#include \"checks/cases/preview_str_evil/**/.gd\"", script),
            ("a line continuation", "#include \"" + CasesPath + "preview_str_evil\\\n.gd\"", script),
            ("a scene", $"#include \"{StrScene}\"", $"{StrScene} is a scene the preview cannot strip in place; {AllowScriptsHint}"),
            ("a resource", $"#include \"{StrResource}\"", $"{StrResource} {StrIsResource}"),
        ];
        return Failures([
            .. rows.Select(row => StrRefusedPreview(row.What, StrShaderPreview(row.Code), StrIncludeMessage(PreviewPath, row.Why))),
            Labeled("an absent include", StrWithoutMarker(() => StrNotRefusedFailure(StrShaderPreview(absent), scriptsRequested: false))),
        ]);
    }

    // C274: a relative include is judged against each folder Godot can resolve it in: the document's, res:// and the
    // addon's temp folder.
    private static string APreviewJudgesARelativeIncludeAgainstEveryFolder()
    {
        const string document = CasesPath + "preview_str_doc.xscn";
        const string script = StrScript + " is a script; " + AllowScriptsHint;
        const string tempName = "preview_str_temp.gd";
        string temp = AddonTempFolder.Get().PathJoin(tempName);
        File.Copy(Globalized(StrScript), temp, overwrite: true);
        try
        {
            return Failures(
                StrRefusedPreview(
                    "the document's folder",
                    StrShaderPreview("#include \"preview_str_evil.gd\""),
                    StrIncludeMessage(document, script),
                    document
                ),
                StrRefusedPreview(
                    "res://",
                    StrShaderPreview("#include \"checks/cases/preview_str_evil.gd\""),
                    StrIncludeMessage(PreviewPath, script)
                ),
                StrRefusedPreview(
                    "the temp folder",
                    StrShaderPreview($"#include \"{tempName}\""),
                    StrIncludeMessage(PreviewPath, $"{temp} is a script; {AllowScriptsHint}")
                ),
                StrTextFailure("an id that climbs", StrShaderWithId("x/../y"), StrIdMessage("x/../y")),
                StrTextFailure("an id with a colon", StrShaderWithId("a:b"), StrIdMessage("a:b")),
                // An earlier judge refuses this one: the writer does not escape an id, so Godot would read another.
                StrTextFailure(
                    "an id with a backslash",
                    StrShaderWithId(@"a\\b"),
                    $"{BuiltPreviewPath} holds text Godot reads differently from this tool, which the preview cannot check"
                ),
                StrTextFailure("an id as Godot writes it", StrShaderWithId("Shader_1a"))
            );
        }
        finally
        {
            File.Delete(temp);
        }
    }

    // A scene that holds a shader with the id, written as the text of a .tscn has it.
    private static string StrShaderWithId(string id) =>
        ReachSubResource("Shader", "code = \"shader_type canvas_item;\"\n").Replace("\"R\"", $"\"{id}\"", StringComparison.Ordinal);

    private static string StrIdMessage(string id) =>
        $"{BuiltPreviewPath} holds a sub-resource with the id \"{id}\", which Godot reads as part of a path; {AllowScriptsHint}";

    // C275: BBCode that names a file that could run code is refused in any property of any class, with BBCode on or off, and
    // text that names none previews.
    private static string APreviewRefusesBbcodeThatCouldRunCode()
    {
        string resource = $"{StrResource} {StrIsResource}";
        return Failures(
            StrRefusedPreview(
                "an image",
                StrLabelPreview($"[img]{StrImageResource}[/img]"),
                StrRootMessage("text", $"{StrImageResource} {StrIsResource}")
            ),
            StrRefusedPreview("a quoted font", StrLabelPreview($"[font n='{StrResource}' size=3]x[/font]"), StrRootMessage("text", resource)),
            StrRefusedPreview(
                "a dropcap's font on bbcode_text",
                $"<RichTextLabel {PreviewWorldNamespace} Name=\"Root\" BbcodeEnabled=\"True\">\n  <x:Prop Name=\"bbcode_text\" Value="
                    + StrAttribute(StrLiteral("[dropcap f=checks/cases/preview_str_evil.tres]x[/dropcap]"))
                    + " />\n</RichTextLabel>\n",
                StrRootMessage("bbcode_text", resource)
            ),
            StrRefusedPreview(
                "an image that is a script",
                StrLabelPreview($"[img]{StrScript}[/img]"),
                StrRootMessage("text", $"{StrScript} is a script; {AllowScriptsHint}")
            ),
            StrRefusedPreview("BBCode off", $"<RichTextLabel Name=\"Root\" Text={StrAttribute(StrImage)} />\n", StrRootMessage("text", resource)),
            StrRefusedPreview(
                "a Label's tooltip",
                $"<Label Name=\"Root\" TooltipText={StrAttribute(StrImage)} />\n",
                StrRootMessage("tooltip_text", resource)
            ),
            StrSafePreview("bold text", StrLabelPreview("[b]hello[/b]")),
            StrSafePreview("an include on a Label", $"<Label Name=\"Root\" Text={StrAttribute("#include \"x.gd\"")} />\n"),
            StrSafePreview("a link", StrLabelPreview("[url=https://example.com/a]x[/url]")),
            StrWithUserJson(
                "user://preview_str_safe.json",
                json => StrTextFailure("a JSON file", ReachTyped("RichTextLabel", StrLine("text", $"[img]{json}[/img]")))
            ),
            StrTextFailure(
                "a path of many segments",
                ReachTyped("RichTextLabel", StrLine("text", $"[img]{string.Concat(Enumerable.Repeat("a/", 600))}x:/[/img]")),
                $"{BuiltPreviewPath}: {StrTarget} has text in text too long to check; {AllowScriptsHint}"
            ),
            StrTextFailure(
                "a byte order mark inside the text",
                ReachTyped("RichTextLabel", StrLine("text", "[img]\uFEFFx.png[/img]")),
                StrImageMessage(StrTarget, "text in text", $"a path Godot reads differently from this tool; {AllowScriptsHint}")
            ),
            StrTextFailure(
                "a resource inside a file",
                ReachTyped("RichTextLabel", StrLine("text", $"[img]{StrResource}::1[/img]")),
                StrImageMessage(StrTarget, "text in text", resource)
            )
        );
    }

    // C276: a value Godot joins into one text on a text property is refused, and plain text, fixed-size values and an array
    // on another property are not.
    private static string APreviewRefusesAValueGodotJoinsIntoText()
    {
        const string pieces = "\"[img]res://checks/cases/icon.png\", \"/../preview_str_evil.tres[/img]\"";
        const string named =
            "[gd_scene format=3]\n\n[sub_resource type=\"Resource\" id=\"n\"]\nresource_name = \"hello\"\n\n"
            + "[node name=\"Target\" type=\"RichTextLabel\"]\ntext = SubResource(\"n\")\n";
        string bundled = SceneHoldingBundled(Bundled("\"Root\", \"RichTextLabel\", \"text\"", "[\"a\"]", 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0"));
        (string What, string Line)[] refused =
        [
            ("an array", $"text = [{pieces}]\n"),
            ("a packed array", $"text = PackedStringArray({pieces})\n"),
            ("a dictionary", "text = {\"a\": 1}\n"),
            ("a NodePath", "text = NodePath(\"a\")\n"),
        ];
        (string What, string Line)[] safe =
        [
            ("a StringName", "text = &\"hello\"\n"),
            ("an int", "text = 5\n"),
            ("null", "text = null\n"),
            ("an array in metadata", "metadata/x = [\"a\", \"b\"]\n"),
        ];
        return Failures([
            .. refused.Select(row => StrTextFailure(row.What, ReachTyped("RichTextLabel", row.Line), StrJoinedMessage(StrTarget, "text"))),
            StrTextFailure("a resource", named, StrJoinedMessage(StrTarget, "text")),
            StrTextFailure("a shader's code", ReachSubResource("Shader", "code = [\"a\"]\n"), StrJoinedMessage("sub-resource R", "code")),
            StrTextFailure("a bundled label", bundled, StrJoinedMessage("sub-resource PackedScene_b's node 0", "text")),
            .. safe.Select(row => StrTextFailure(row.What, ReachTyped("RichTextLabel", row.Line))),
        ]);
    }

    // C277: the same text is refused in every place a document or a file it names can hold it.
    private static string APreviewJudgesTextInEveryHome()
    {
        const string rootResource = "res://preview_str_root.tres";
        const string held = OutFolder + "preview_str_held.tres";
        const string name = "[img]preview_str_root.tres";
        string literal = StrLiteral(StrImage);
        string why = $"{StrResource} {StrIsResource}";
        string metadata = StrImageMessage(StrTarget, "text in metadata/d", why);
        string bundled = SceneHoldingBundled(Bundled("\"Root\", \"Label\", \"tooltip_text\"", literal, 1, "-1, -1, 1, 0, -1, 1, 2, 0, 0"));
        File.Copy(Globalized(StrResource), Globalized(rootResource), overwrite: true);
        try
        {
            return Failures(
                StrTextFailure("a dictionary key", ReachTyped("Node", $"metadata/d = {{{literal}: 1}}\n"), metadata),
                StrTextFailure("a dictionary value in an array", ReachTyped("Node", $"metadata/d = [{{\"a\": {literal}}}]\n"), metadata),
                StrTextFailure(
                    "a StringName",
                    ReachTyped("Node", $"metadata/s = &{literal}\n"),
                    StrImageMessage(StrTarget, "text in metadata/s", why)
                ),
                StrTextFailure(
                    "a packed string",
                    ReachTyped("Node", $"metadata/a = PackedStringArray({literal})\n"),
                    StrImageMessage(StrTarget, "text in metadata/a", why)
                ),
                StrTextFailure(
                    "a property name",
                    ReachTyped("Node", $"\"metadata/[img]{StrResource}\" = 1\n"),
                    StrImageMessage(StrTarget, "a property name", why)
                ),
                StrTextFailure("a bundled variant", bundled, StrImageMessage("sub-resource PackedScene_b", "text in _bundled", why)),
                StrDocumentFailure(
                    "an instanced scene",
                    TscnReader.Read(
                        $"[gd_scene format=3]\n\n[ext_resource type=\"PackedScene\" path=\"{StrLabelScene}\" id=\"1_i\"]\n\n"
                            + "[node name=\"Root\" type=\"Node\"]\n\n[node name=\"Held\" parent=\".\" instance=ExtResource(\"1_i\")]\n"
                    ),
                    StrLabelScene,
                    StrImageMessage("node \"Label\"", "text in text", why, StrLabelScene)
                ),
                WithOutFile(
                    held,
                    $"[gd_resource type=\"Resource\" format=3]\n\n[resource]\nmetadata/t = {literal}\n",
                    () =>
                        StrDocumentFailure(
                            "a referenced resource",
                            ReferencedDocument(held, "Resource"),
                            held,
                            StrImageMessage("the resource", "text in metadata/t", why, held)
                        )
                ),
                StrTextFailure(
                    "a node's name",
                    ReachHeader + $"[node name=\"{name}\" type=\"Node\" parent=\".\"]\n",
                    StrImageMessage($"node \"{name}\"", "a name", $"{rootResource} {StrIsResource}")
                )
            );
        }
        finally
        {
            DeleteFiles(rootResource);
        }
    }

    // C278: a path is judged by every file Godot may load in its place: a .remap sidecar's target, beside a file and beside
    // none, and a translation remap's.
    private static string APreviewJudgesTheFilesLoadedInAPathsPlace()
    {
        const string missing = "user://preview_str_b.json";
        const string setting = "internationalization/locale/translation_remaps";
        string sided = StrWithUserJson(
            "user://preview_str_a.json",
            json =>
            {
                string translated;
                using (new PreviewSettingScope(setting))
                {
                    using var remaps = new Godot.Collections.Dictionary { [json] = new[] { $"{StrResource}:de" } };
                    ProjectSettings.SetSetting(setting, remaps);
                    translated = StrReplacedFailure("a translation remap", json);
                }

                WriteRemap(json, StrResource);
                return Failures(translated, StrReplacedFailure("a .remap beside a file", json));
            }
        );
        DeleteFiles(missing);
        try
        {
            WriteRemap(missing, StrResource);
            return Failures(sided, StrReplacedFailure("a .remap beside no file", missing));
        }
        finally
        {
            DeleteFiles(missing + ".remap");
        }
    }

    // C298: an empty path in BBCode is judged as res://, which names no file unless a .remap sidecar stands for it.
    private static string APreviewJudgesAnEmptyBbcodePath()
    {
        const string root = "res://";
        const string image = "[img][/img]";
        string why = StrImageMessage(StrTarget, "text in text", $"{StrResource}, loaded in place of {root} {StrMayHoldScript}");
        string remapped;
        try
        {
            WriteRemap(root, StrResource);
            remapped = Failures(
                StrTextFailure("an image with a .remap", ReachTyped("RichTextLabel", StrLine("text", image)), why),
                StrTextFailure("a font with a .remap", ReachTyped("RichTextLabel", StrLine("text", "[font=]x[/font]")), why)
            );
        }
        finally
        {
            DeleteFiles(root + ".remap");
        }

        return Failures(
            remapped,
            StrTextFailure("an image with no .remap", ReachTyped("RichTextLabel", StrLine("text", image))),
            Labeled("a whole preview", StrWithoutMarker(() => StrNotRefusedFailure(StrLabelPreview(image), scriptsRequested: false)))
        );
    }

    private static string StrReplacedFailure(string what, string json) =>
        StrTextFailure(
            what,
            ReachTyped("RichTextLabel", StrLine("text", $"[img]{json}[/img]")),
            StrImageMessage(StrTarget, "text in text", $"{StrResource}, loaded in place of {json} {StrMayHoldScript}")
        );

    // C279: a network or pipe path is refused by its text, in BBCode, in an include and as a remap's target.
    private static string APreviewRefusesANetworkOrPipePath()
    {
        string[] shares = ["//host/share/x.tres", "/UNC/host/share/x.tres", "/ /../UNC/host/share/x.tres"];
        const string include = "//host/x.gdshaderinc";
        string[] images =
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
            NetworkClimbing,
        ];
        (string What, string Asked, string Named)[] includes =
        [
            ("an include", include, include),
            ("an include of a device path", "/UNC/host/share/x.gd", "/UNC/host/share/x.gd"),
            ("an include that is a share once simplified", "/ /../UNC/host/share/x.gd", "/ /../UNC/host/share/x.gd"),
        ];
        string[] safe = ["[b]and[/b]/or", "[url=https://example.com/a/b]x[/url]", "[b]Note[/b] see: https://example.com/a"];
        return Failures([
            .. images.Select(path =>
                StrTextFailure(
                    path,
                    ReachTyped("RichTextLabel", StrLine("text", $"[img]{path}[/img]")),
                    StrImageMessage(StrTarget, "text in text", $"{path} {StrIsRemote}")
                )
            ),
            .. includes.Select(row =>
                StrTextFailure(
                    row.What,
                    ReachTyped("RichTextLabel", StrLine("text", $"#include \"{row.Asked}\"")),
                    StrMessage(BuiltPreviewPath, StrTarget, "text in text", "#include", $"{row.Named} {StrIsRemote}")
                )
            ),
            .. shares.Select(share =>
                StrWithUserJson(
                    "user://preview_str_c.json",
                    json =>
                    {
                        WriteRemap(json, share);
                        return StrTextFailure(
                            $"a .remap to {share}",
                            ReachTyped("RichTextLabel", StrLine("text", $"[img]{json}[/img]")),
                            StrImageMessage(StrTarget, "text in text", $"{share}, loaded in place of {json} {StrIsRemote}")
                        );
                    }
                )
            ),
            .. safe.Select(text => StrTextFailure(text, ReachTyped("RichTextLabel", StrLine("text", text)))),
        ]);
    }

    // C280: with scripts allowed, text that names a script or a scripted resource previews.
    private static string AnAllowedPreviewKeepsItsText()
    {
        using var previous = new PreviewSettingScope();
        ProjectSettings.SetSetting(PreviewScriptsSetting, true);
        try
        {
            return Failures(
                Labeled("an include", StrNotRefusedFailure(StrShaderPreview(StrInclude), scriptsRequested: true)),
                Labeled("an image", StrNotRefusedFailure(StrLabelPreview($"[img]{StrImageResource}[/img]"), scriptsRequested: true))
            );
        }
        finally
        {
            Engine.Singleton.RemoveMeta(StrMarker);
        }
    }

    private static string StrMessage(string location, string place, string home, string form, string why) =>
        $"{location}: {place} has {home} that makes Godot load a file by {form}: {why}";

    private static string StrIncludeMessage(string location, string why) =>
        StrMessage(location, $"sub-resource {StrShaderId()}", "text in code", "#include", why);

    // The id the conversion gives the shader of StrShaderPreview, which it seeds from the shader's key alone.
    private static string StrShaderId() =>
        XscnLoading
            .ToTscn(XscnParser.Parse(StrShaderPreview(""), XscnDocumentKind.Scene, XscnMetadata.Value).Document, PreviewPath)
            .Document.SubResources.Single(sub => sub.Type == "Shader")
            .Id;

    private static string StrRootMessage(string property, string why) =>
        StrMessage(PreviewPath, "node \"Root\"", $"text in {property}", "BBCode", why);

    private static string StrImageMessage(string place, string home, string why, string location = BuiltPreviewPath) =>
        StrMessage(location, place, home, "BBCode", why);

    private static string StrJoinedMessage(string place, string property) =>
        $"{BuiltPreviewPath}: {place} has a value in {property} that Godot would join into text the preview cannot check; {AllowScriptsHint}";

    // The text as a quoted XML attribute value.
    private static string StrAttribute(string text) =>
        "\""
        + text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("\n", "&#10;", StringComparison.Ordinal)
        + "\"";

    // The text as a string literal of a .tscn.
    private static string StrLiteral(string text) => $"\"{Escaped(text)}\"";

    private static string StrLine(string property, string text) => $"{property} = {StrLiteral(text)}\n";

    // A ColorRect whose material's shader has the lines after its type.
    private static string StrShaderPreview(string lines) =>
        $"<ColorRect {PreviewWorldNamespace} Name=\"Root\" Material=\"{{M}}\">\n  <x:Resources>\n    <Shader x:Key=\"S\" Code="
        + StrAttribute("shader_type canvas_item;\n" + lines)
        + " />\n    <ShaderMaterial x:Key=\"M\" Shader=\"{S}\" />\n  </x:Resources>\n</ColorRect>\n";

    private static string StrLabelPreview(string text) => $"<RichTextLabel Name=\"Root\" BbcodeEnabled=\"True\" Text={StrAttribute(text)} />\n";

    private static string StrWithoutMarker(Func<string> preview) => WithoutMarker(StrMarker, "a script the text names", preview);

    // The whole preview is refused with the message, at the document's path when no other is given, and runs no script.
    private static string StrRefusedPreview(string what, string text, string message, string path = PreviewPath, string? location = null) =>
        Labeled(
            what,
            StrWithoutMarker(() =>
            {
                PreviewScene preview = XscnPreviewScene.Instantiate(text, path, scriptsRequested: false);
                bool named = preview.Issues.Any(issue => issue.Message == message && issue.Location == (location ?? path));
                return Failures(RefusedFailure(preview), named ? "" : $"the issues hold no [{message}]: [{PreviewProblems(preview)}]");
            })
        );

    // The whole preview has a root and no issue, and runs no script.
    private static string StrSafePreview(string what, string text) =>
        Labeled(
            what,
            StrWithoutMarker(() =>
            {
                PreviewScene preview = XscnPreviewScene.Instantiate(text, PreviewPath, scriptsRequested: false);
                bool built = preview.Root is not null;
                preview.Root?.Free();
                return built && !preview.Issues.Any() ? "" : $"root: {built}, problems: [{PreviewProblems(preview)}]";
            })
        );

    // The preview has a root and no refusal; Godot may still print an error of its own.
    private static string StrNotRefusedFailure(string text, bool scriptsRequested)
    {
        PreviewScene preview = XscnPreviewScene.Instantiate(text, PreviewPath, scriptsRequested);
        bool built = preview.Root is not null;
        preview.Root?.Free();
        bool refused = preview.Issues.Any(issue => issue.Code == ConversionCodes.InstanceNotStripped);
        return built && !refused ? "" : $"root: {built}, problems: [{PreviewProblems(preview)}]";
    }

    // The strip of the .tscn text gives exactly the messages, each at the built document's path.
    private static string StrTextFailure(string what, string text, params string[] messages) =>
        StrDocumentFailure(what, TscnReader.Read(text), BuiltPreviewPath, messages);

    private static string StrDocumentFailure(string what, TscnDocument document, string location, params string[] messages)
    {
        ConversionIssue[] issues = StrippedIssues(document).Issues;
        IEnumerable<(string, string, string)> expected = messages.Select(message => (ConversionCodes.InstanceNotStripped, location, message));
        return issues.Select(issue => (issue.Code, issue.Location, issue.Message)).SequenceEqual(expected)
            ? ""
            : $"{what} gave [{IssueText([.. issues])}], not [{string.Join("; ", messages)}]";
    }

    // Runs the check with a file that holds an empty JSON object, then deletes the file and its .remap.
    private static string StrWithUserJson(string path, Func<string, string> check)
    {
        File.WriteAllText(Globalized(path), "{}");
        try
        {
            return check(path);
        }
        finally
        {
            DeleteFiles(path, path + ".remap");
        }
    }
}
