using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using GodotXaml.Addon;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Tscn;

namespace GodotXaml.AddonChecks;

// The checks that a preview with scripts off asks the disk nothing about a network or pipe path, and that a .image file cannot
// make Godot open one (XscnPreviewReferences, GodotSceneFiles). A path such as //?/C:/x.tscn is a network path by its text and
// a local file for Windows, so a preview that reads the file before it refuses the path answers otherwise than one that does not.
public partial class Checks
{
    private const string NetworkScene = OutFolder + "preview_network.tscn";
    private const string NetworkTres = OutFolder + "preview_network.tres";
    private const string NetworkJson = OutFolder + "preview_network.json";
    private const string NetworkScript = OutFolder + "preview_network.gd";
    private const string NetworkTexture = OutFolder + "preview_network.ctex";
    private const string NetworkImage = OutFolder + "preview_network.image";
    private const string NetworkImported = "res://.godot/imported/preview_network.image";

    // Godot simplifies it to UNC/host/share/x.tscn, which Windows opens as a share.
    private const string NetworkClimbing = "!/a:/../../UNC/host/share/x.tscn";
    private const string NetworkCleanScene = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Control\"]\n";
    private const string NetworkNamesAFile = "holds an SVG drawing with the word image, by which Godot could open a file it names";
    private const string NetworkUnknownFormat = "holds an image in a format this tool does not know";

    // C336: a network path to a file that is there is refused, by an ext_resource and by a Resource() value, and the reference
    // is not pointed at a copy.
    private static string APreviewRefusesANetworkPathUnread() =>
        Failures(
            NetworkRefused("//host/share/x.tscn"),
            WithNetworkFiles(() =>
                Failures([
                    .. new[] { NetworkScene, NetworkTres, NetworkJson, NetworkScript }
                        .Select(NetworkPath)
                        .Select(path => Failures(NetworkRefused(path), NetworkValueRefused(path), NetworkUnread(path))),
                ])
            )
        );

    // C337: the same reference in a file the document references is refused, the message naming the network path.
    private static string APreviewRefusesANetworkPathInAReferencedFile()
    {
        const string scene = OutFolder + "preview_network_holder.tscn";
        const string resource = OutFolder + "preview_network_holder.tres";
        const string xscn = OutFolder + "preview_network_holder.xscn";
        return WithNetworkFiles(() =>
        {
            string path = NetworkPath(NetworkScene);
            string ext = $"[ext_resource type=\"PackedScene\" path=\"{path}\" id=\"1_e\"]\n\n";
            (string Holder, string Text)[] rows =
            [
                (scene, $"[gd_scene format=3]\n\n{ext}[node name=\"Root\" type=\"Control\"]\nmetadata/e = ExtResource(\"1_e\")\n"),
                (resource, $"[gd_resource type=\"Resource\" format=3]\n\n{ext}[resource]\nmetadata/e = ExtResource(\"1_e\")\n"),
                (xscn, InstancingScene(path)),
            ];
            return Failures([
                .. rows.Select(row =>
                {
                    File.WriteAllText(Globalized(row.Holder), row.Text);
                    return Labeled(row.Holder, RefusedWith(row.Holder, $"{path} {StrIsRemote}"));
                }),
            ]);
        });
    }

    // C338: a uid registered to a network path is refused as the path is, whatever path stands beside it.
    private static string APreviewRefusesAUidOfANetworkPath() =>
        WithNetworkFiles(() =>
        {
            string path = NetworkPath(NetworkScene);
            return WithRegisteredUid(
                path,
                uid =>
                {
                    TscnDocument document = ReferencedDocument(NetworkScene, "PackedScene");
                    document = document with { ExtResources = [document.ExtResources[0] with { Uid = uid }] };
                    return StrDocumentFailure("an ext_resource's uid", document, path, $"{path} {StrIsRemote}");
                }
            );
        });

    // C339: a .remap and an .import sidecar that name a network path are refused before the file there, or its own sidecar, is
    // looked at.
    private static string APreviewRefusesASidecarThatNamesANetworkPath() =>
        WithNetworkFiles(() =>
            WithOpenedImport(() =>
            {
                string json = NetworkPath(NetworkJson);
                string texture = NetworkPath(NetworkTexture);
                WriteRemap(OpenedA, json);
                File.WriteAllText(Globalized(OpenedPng), "not an image\n");
                File.WriteAllText(Globalized(OpenedPng + ".import"), ShaImport(texture));
                return Failures(
                    Labeled("a .remap", RefusedWith(OpenedA, $"{OpenedA} is remapped to {json}, which could carry a script: {json} {StrIsRemote}")),
                    Labeled("an .import", RefusedWith(OpenedPng, $"{OpenedPng} is imported to {texture}, a network or pipe path; {AllowScriptsHint}"))
                );
            })
        );

    // C340: the conversion of .xscn text reads no file by a network path, named by the reference or by its uid, and reads the
    // same file by its plain path.
    private static string AConversionReadsNoNetworkPath() =>
        WithNetworkFiles(() =>
        {
            string path = NetworkPath(NetworkScene);
            string plain = Globalized(NetworkScene);
            return Failures(
                GodotSceneFiles.Instance.Read(PreviewPath, path, uid: null) is null ? "" : $"{path} was read",
                WithRegisteredUid(path, uid => GodotSceneFiles.Instance.Read(PreviewPath, NetworkScene, uid) is null ? "" : "the file was read"),
                GodotSceneFiles.Instance.Read(PreviewPath, plain, uid: null)?.Text == NetworkCleanScene ? "" : $"{plain} was not read"
            );
        });

    // C341: a whole preview of .xscn text that instances a scene by a network path is refused.
    private static string APreviewOfTextThatInstancesANetworkPathIsRefused() =>
        WithNetworkFiles(() =>
        {
            string path = NetworkPath(NetworkScene);
            return StrRefusedPreview("an instance", InstancingScene(path), $"{path} {StrIsRemote}", location: path);
        });

    // C342: a .image file that holds a bitmap, a drawing that names no file, or nothing Godot reads as an image is kept.
    private static string APreviewKeepsAnImageFileThatNamesNoFile() =>
        WithNetworkImage(() =>
            Failures(
                NetworkImageFailure("a png", NetworkImageBytes("png", "<image"), why: null),
                NetworkImageFailure("a WebP", NetworkImageBytes("WebP", "<image"), why: null),
                NetworkImageFailure("a plain drawing", NetworkImageBytes("svg", OpenedDrawing), why: null),
                NetworkImageFailure("a file that is no image", Encoding.Latin1.GetBytes("svg <image"), why: null)
            )
        );

    // C343: a .image file whose drawing holds the word image, or whose format is unknown or cannot be read, is refused.
    private static string APreviewRefusesAnImageFileThatMayNameAFile() =>
        WithNetworkImage(() =>
            Failures(
                NetworkImageFailure("a drawing with an image", NetworkImageBytes("svg", "<image href=\"C:/x.png\"/>"), NetworkNamesAFile),
                NetworkImageFailure("the same in capitals", NetworkImageBytes("SVG", "<IMAGE"), NetworkNamesAFile),
                NetworkImageFailure("a ktx", NetworkImageBytes("ktx", ""), NetworkUnknownFormat),
                NetworkImageFailure("a length past the end", NetworkImageBytes("png", "", length: 4), NetworkUnknownFormat),
                NetworkImageFailure("the magic alone", "GDIM"u8.ToArray(), NetworkUnknownFormat)
            )
        );

    // C344: whether a path is a network or pipe path is told by its text: one that is absolute as it is written and leaves a bare
    // first word once simplified is one, and no path of the project, of a drive or of the addon's temp folder is.
    private static string ANetworkPathIsToldByItsText()
    {
        string[] remote = [NetworkClimbing, NetworkClimbing.Replace('/', '\\'), "!/a:/../../pipe/x", "a b/c:/../../UNC/h/s/x"];
        string[] local =
        [
            "res://a.tscn",
            "res://a/../b.tscn",
            "user://a.png",
            "uid://abc",
            "C:/a/b.png",
            "C:/a/../b.png",
            "a/b.png",
            "../a.png",
            "",
            AddonTempFolder.Get().TrimEnd('/') + "/a.tres",
            // As written it keeps its drive, and simplified it is relative.
            new string('a', 301) + @":\..\checks\cases\x.tres",
        ];
        return Failures([
            .. remote.Select(path => XscnPreviewStrings.IsRemotePath(path) ? "" : $"[{path}] is not told as a network path"),
            .. local.Select(path => XscnPreviewStrings.IsRemotePath(path) ? $"[{path}] is told as a network path" : ""),
        ]);
    }

    // C345: a path that is a network path only once simplified is refused as a .remap's target and as the file a resource opens,
    // and the conversion does not read it.
    private static string APreviewRefusesAPathThatClimbsToAShare() =>
        Failures(
            StrWithUserJson(
                OpenedA,
                path =>
                {
                    WriteRemap(path, NetworkClimbing);
                    string why = $"{path} is remapped to {NetworkClimbing}, which could carry a script: {NetworkClimbing} {StrIsRemote}";
                    return Labeled("a .remap", RefusedWith(path, why));
                }
            ),
            OpenedFailure("CompressedTexture2D", StrLine("load_path", NetworkClimbing), OpenedPathMessage("load_path", NetworkClimbing)),
            GodotSceneFiles.Instance.Read(PreviewPath, NetworkClimbing, uid: null) is null ? "" : $"{NetworkClimbing} was read"
        );

    // The path of the file that is a network path by its text and that Windows opens as the local file.
    private static string NetworkPath(string path) => "//?/" + Globalized(path);

    // Runs the check with the files its paths name, where such a path opens a local file: on Windows alone.
    private static string WithNetworkFiles(Func<string> check) =>
        OperatingSystem.IsWindows()
            ? ShaWithFiles(
                [
                    (NetworkScene, NetworkCleanScene),
                    (NetworkTres, NamedClean),
                    (NetworkJson, "{}"),
                    // Read, it refuses the file for the type.
                    (NetworkJson + ".import", "[remap]\n\nimporter=\"gxaml\"\ntype=\"GxNoSuchClass\"\n"),
                    (NetworkScript, "extends Node\n"),
                    (NetworkTexture + ".import", ShaImport(NetworkTexture)),
                ],
                () =>
                {
                    string path = NetworkPath(NetworkScene);
                    return Godot.FileAccess.FileExists(path) ? check() : $"setup: Godot does not open {path}";
                }
            )
            : "";

    private static string NetworkRefused(string path) =>
        Labeled(
            $"an ext_resource to {path}",
            Failures(RefusedWith(path, $"{path} {StrIsRemote}"), StrippedReference(path).Kept ? "" : "the reference was not left as written")
        );

    // With no .remap followed, which would refuse the path as well, the reason is the path's and not its .import sidecar's.
    private static string NetworkUnread(string path)
    {
        string? reason = XscnPreviewReferences.ClassificationInPlace(path).Reason;
        return reason == $"{path} is a network or pipe path" ? "" : $"{path} by itself is refused for [{reason}]";
    }

    private static string NetworkValueRefused(string path)
    {
        string text = $"[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node\"]\nmetadata/r = Resource(\"{path}\")\n";
        return StrDocumentFailure($"a Resource() value of {path}", TscnReader.Read(text), path, $"{path} {StrIsRemote}");
    }

    // The bytes of a .image file: the magic, the format's name after its length, or after the one given, and the image.
    private static byte[] NetworkImageBytes(string format, string image, int? length = null)
    {
        byte[] size = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(size, length ?? format.Length);
        return [.. "GDIM"u8, .. size, .. Encoding.Latin1.GetBytes(format + image)];
    }

    // Runs the check with an image whose .import sidecar names a .image file as the importer's output, then deletes all of them.
    private static string WithNetworkImage(Func<string> check) =>
        ShaWithFiles(
            [(OpenedPng, "not an image\n"), (OpenedPng + ".import", $"[remap]\n\nimporter=\"image\"\ntype=\"Image\"\npath=\"{NetworkImported}\"\n")],
            () =>
            {
                Directory.CreateDirectory(Globalized("res://.godot/imported"));
                try
                {
                    return check();
                }
                finally
                {
                    DeleteFiles(OpenedPng, OpenedPng + ".import", NetworkImported);
                }
            }
        );

    // The .image file with the bytes is refused for the reason, or kept with none, by an ext_resource and as the importer's
    // output for a source.
    private static string NetworkImageFailure(string what, byte[] bytes, string? why)
    {
        File.WriteAllBytes(Globalized(NetworkImage), bytes);
        File.WriteAllBytes(Globalized(NetworkImported), bytes);
        string named = why is null ? OpenedKept("named", NetworkImage) : RefusedWith(NetworkImage, $"{NetworkImage} {why}; {AllowScriptsHint}");
        string imported = why is null
            ? OpenedKept("imported", OpenedPng)
            : RefusedWith(OpenedPng, $"{OpenedPng} is imported to {NetworkImported}: {NetworkImported} {why}; {AllowScriptsHint}");
        return Labeled(what, Failures(named, imported));
    }
}
