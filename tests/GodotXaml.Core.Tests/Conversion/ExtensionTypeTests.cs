using GodotXaml.Core.Conversion;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Values;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Conversion;

// A file whose loader names the type it loads comes back with that type, from the extension alone.
public sealed class ExtensionTypeTests
{
    private const string X = "xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\"";

    private static readonly GodotMetadata Metadata = GodotMetadata.Load(RepoFiles.PathOf("metadata", "godot-4.7.json"));

    private static readonly ConversionOptions Options = new() { Seed = 7 };

    private const string PlayerRootScene = "[gd_scene format=3]\n\n[node name=\"Root\" type=\"AnimationPlayer\"]\n";

    private const string PlayerChildScene =
        "[gd_scene format=3]\n\n[node name=\"Root\" type=\"Node\"]\n\n[node name=\"Player\" type=\"AnimationPlayer\" parent=\".\"]\n";

    // A property with no declared type, so only the extension says what the file holds.
    [Theory]
    [InlineData("res://d.json", "JSON")]
    [InlineData("res://t.po", "Translation")]
    [InlineData("res://t.mo", "Translation")]
    [InlineData("res://e.gdextension", "GDExtension")]
    [InlineData("res://v.ogv", "VideoStreamTheora")]
    [InlineData("res://D.JSON", "JSON")]
    public void TheFilesExtensionNamesItsType(string path, string type)
    {
        XscnParseResult parsed = XscnParser.Parse($$"""<Node {{X}} Name="Root" shader='Resource("{{path}}")' />""", XscnDocumentKind.Scene, Metadata);
        Assert.Empty(parsed.Diagnostics);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(parsed.Document, Metadata, Options);

        Assert.Empty(back.Issues);
        Assert.Equal(type, Assert.Single(back.Document.ExtResources).Type);
    }

    // An AnimationMixer declares each libraries/<name> property as an AnimationLibrary whatever file holds it
    // (4.7.2 animation_mixer.cpp:128-136), so the file extension's PackedScene does not name it.
    [Theory]
    [InlineData("AnimationPlayer")]
    [InlineData("AnimationTree")]
    public void ALibraryOfAnAnimationMixerIsAnAnimationLibrary(string cls)
    {
        XscnParseResult parsed = XscnParser.Parse(
            $"""<{cls} {X} Name="Root"><x:Prop Name="libraries/lib" Value='Resource("res://a.glb")' /></{cls}>""",
            XscnDocumentKind.Scene,
            Metadata
        );
        Assert.Empty(parsed.Diagnostics);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(parsed.Document, Metadata, Options);

        Assert.Empty(back.Issues);
        Assert.Equal("AnimationLibrary", Assert.Single(back.Document.ExtResources).Type);
    }

    // Node2D does not inherit AnimationMixer, so the property is a script's own and the extension still names the file.
    [Fact]
    public void ALibraryPropertyOfANonMixerKeepsTheFilesExtensionType()
    {
        XscnParseResult parsed = XscnParser.Parse(
            $"""<Node2D {X} Name="Root"><x:Prop Name="libraries/lib" Value='Resource("res://a.glb")' /></Node2D>""",
            XscnDocumentKind.Scene,
            Metadata
        );
        Assert.Empty(parsed.Diagnostics);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(parsed.Document, Metadata, Options);

        Assert.Empty(back.Issues);
        Assert.Equal("PackedScene", Assert.Single(back.Document.ExtResources).Type);
    }

    // The section's class comes from the scene it comes from when the host reads it, so the library on an override or an
    // instance root is typed from the class it resolves to; a second property makes the section resolve its class.
    [Fact]
    public void ALibraryOnAnOverrideOfAnInstancedAnimationMixerIsAnAnimationLibrary()
    {
        var files = new Files(("res://player.tscn", PlayerChildScene));
        string text =
            $"""<Node {X} Name="Root">"""
            + """<x:Instance Name="Inst" Scene="res://player.tscn">"""
            + """<x:Override Path="Player" ProcessPriority="7">"""
            + """<x:Prop Name="libraries/lib" Value='Resource("res://a.glb")' />"""
            + "</x:Override></x:Instance></Node>";

        ConversionResult<TscnDocument> back = ConvertWithFiles(text, files);

        Assert.Empty(back.Issues);
        Assert.Equal("AnimationLibrary", back.Document.ExtResources.Single(ext => ext.Path == "res://a.glb").Type);
    }

    [Fact]
    public void ALibraryOnAnInstancedAnimationMixerRootIsAnAnimationLibrary()
    {
        var files = new Files(("res://mixer.tscn", PlayerRootScene));
        string text =
            $"""<Node {X} Name="Root">"""
            + """<x:Instance Name="Inst" Scene="res://mixer.tscn" ProcessPriority="7">"""
            + """<x:Prop Name="libraries/lib" Value='Resource("res://a.glb")' />"""
            + "</x:Instance></Node>";

        ConversionResult<TscnDocument> back = ConvertWithFiles(text, files);

        Assert.Empty(back.Issues);
        Assert.Equal("AnimationLibrary", back.Document.ExtResources.Single(ext => ext.Path == "res://a.glb").Type);
    }

    // The .xscn does not carry the .tscn's ext_resource types, so the way back must read the library's type from the
    // AnimationPlayer property rather than the .glb extension.
    [Fact]
    public void AnAnimationLibraryOfAnAnimationPlayerRoundTripsWithoutTheSourcesTypes()
    {
        const string text = """
            [gd_scene format=3]

            [ext_resource type="AnimationLibrary" path="res://a.glb" id="1_l1b00"]

            [node name="Root" type="AnimationPlayer"]
            libraries/lib = ExtResource("1_l1b00")

            """;
        TscnDocument source = TscnReader.Read(text);
        ConversionResult<XscnDocument> forward = TscnToXscn.Convert(source, Metadata, Options);
        Assert.Empty(forward.Issues);

        string xscn = XscnWriter.Write(forward.Document, Metadata);
        XscnParseResult parsed = XscnParser.Parse(xscn, XscnDocumentKind.Scene, Metadata);
        Assert.Empty(parsed.Diagnostics);

        ConversionResult<TscnDocument> back = XscnToTscn.Convert(parsed.Document, Metadata, Options);

        Assert.Empty(back.Issues);
        TscnExtResource ext = Assert.Single(back.Document.ExtResources);
        Assert.Equal("res://a.glb", ext.Path);
        Assert.Equal("AnimationLibrary", ext.Type);
    }

    private static ConversionResult<TscnDocument> ConvertWithFiles(string text, ISceneFiles files)
    {
        XscnParseResult parsed = XscnParser.Parse(text, XscnDocumentKind.Scene, Metadata);
        Assert.Empty(parsed.Diagnostics);
        return XscnToTscn.Convert(parsed.Document, Metadata, Options with { SceneFiles = files, SourceKey = "res://main.xscn" });
    }

    private sealed class Files : ISceneFiles
    {
        private readonly Dictionary<string, SceneFile> scenes = new(StringComparer.Ordinal);

        public Files(params (string Path, string Text)[] scenes)
        {
            foreach ((string path, string text) in scenes)
            {
                this.scenes.Add(path, new SceneFile(path, text));
            }
        }

        public SceneFile? Read(string referrer, string reference, string? uid) => scenes.GetValueOrDefault(reference);
    }
}
