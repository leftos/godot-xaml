using System.Text.Json;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer.Tests;

// The completions that read the project's folders (res:// paths and scene tags) and x:Connect's signals.
public sealed partial class CompletionTests
{
    private static readonly CompletionContext SlashTrigger = new(2, "/");

    [Fact]
    public async Task AResPathOffersTheEntriesOfItsFolder()
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(Root("<Sprite2D Name=\"S\" Texture=\"res://ui/|\" />"), project.SceneUri);

        Assert.Equal(["a.gd", "icon.png", "Modal.xscn", "Old.tscn"], Labels(result));
        Assert.Equal(17, Item(result, "Modal.xscn").GetProperty("kind").GetInt32());
    }

    [Fact]
    public async Task AResPathOffersFoldersFirstWithASlash()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://|\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        Assert.Equal(["ui/", "project.godot"], Labels(result));
        Assert.Equal(19, Item(result, "ui/").GetProperty("kind").GetInt32());
        AssertEdit(result, "ui/", AtMarker(source), "ui/");
    }

    // A client orders a list by its sort texts, so the folders stay first only when those say so.
    [Fact]
    public async Task AResPathsSortTextsKeepTheFoldersFirst()
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(Root("<Sprite2D Name=\"S\" Texture=\"res://|\" />"), project.SceneUri);

        string folder = Item(result, "ui/").GetProperty("sortText").GetString()!;
        string file = Item(result, "project.godot").GetProperty("sortText").GetString()!;
        Assert.True(string.Compare(folder, file, StringComparison.OrdinalIgnoreCase) < 0, $"{folder} sorts after {file}");
    }

    [Fact]
    public async Task AResPathInAnotherCaseListsTheFolderAndReplacesTheLastSegment()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://UI/Mo|\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        Assert.Equal(["a.gd", "icon.png", "Modal.xscn", "Old.tscn"], Labels(result));
        AssertEdit(result, "Modal.xscn", AroundMarker(source, 2, 0), "Modal.xscn");
    }

    [Fact]
    public async Task AnInstancesSceneOffersResPaths()
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(Root("<x:Instance Name=\"I\" Scene=\"res://ui/|\" />"), project.SceneUri);

        Assert.Contains("Modal.xscn", Labels(result));
    }

    [Fact]
    public async Task AResPathOutsideAProjectOffersNothing()
    {
        using TempProject project = new();
        File.Delete(project.PathOf("project.godot"));
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://ui/|\" />");

        JsonElement outside = await CompleteAsync(source, project.SceneUri);
        JsonElement untitled = await CompleteAsync(source, "untitled:Main.xscn");

        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (outside.ValueKind, untitled.ValueKind));
    }

    [Theory]
    [InlineData("res://../|")]
    [InlineData("res://ui/../|")]
    [InlineData("res://./|")]
    [InlineData("res://ui//|")]
    [InlineData("res:///|")]
    [InlineData("res://ui\\|")]
    [InlineData("res://ui\\/|")]
    [InlineData("res://C:/|")]
    [InlineData("res://missing/|")]
    [InlineData("res://project.godot/|")]
    public async Task AResPathThatNamesNoProjectFolderOffersNothing(string value)
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(Root($"<Sprite2D Name=\"S\" Texture=\"{value}\" />"), project.SceneUri);

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Fact]
    public async Task AFolderGodotIgnoresIsNotOffered()
    {
        using TempProject project = new();
        project.Write("ui/ignored/.gdignore");
        project.Write("ui/seen/a.txt");

        JsonElement result = await CompleteAsync(Root("<Sprite2D Name=\"S\" Texture=\"res://ui/|\" />"), project.SceneUri);

        Assert.Equal(["seen/", "a.gd", "icon.png", "Modal.xscn", "Old.tscn"], Labels(result));
    }

    [Fact]
    public async Task AResPathReplacesTheSegmentsTextAfterTheCursor()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://ui/Mo|dal.png\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "icon.png", AroundMarker(source, 2, 7), "icon.png");
    }

    // The slash after the segment stays in the text, so the folder's own would double it.
    [Fact]
    public async Task AFolderBeforeLaterSegmentsIsInsertedWithoutASecondSlash()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://u|x/icon.png\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "ui/", AroundMarker(source, 1, 1), "ui");
    }

    // With its closing quote not typed yet, a value runs on into the rest of the tag.
    [Fact]
    public async Task AnUnterminatedResPathLeavesTheNextAttribute()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Texture=\"res://ui/Mo| Name=\"S\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "Modal.xscn", AroundMarker(source, 2, 0), "Modal.xscn");
    }

    [Fact]
    public async Task AnUnterminatedResPathLeavesTheTagsEndAfterASpace()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://| />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "ui/", AroundMarker(source, 0, 0), "ui/");
    }

    [Fact]
    public async Task AnUnterminatedResPathLeavesTheTagsEnd()
    {
        using TempProject project = new();
        project.Write("ui/more/a.txt");
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://ui/Mo|/>");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "Modal.xscn", AroundMarker(source, 2, 0), "Modal.xscn");
        AssertEdit(result, "more/", AroundMarker(source, 2, 0), "more/");
    }

    [Fact]
    public async Task AnUnterminatedResPathKeepsItsLaterSegments()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://u|i/Modal.xscn />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "ui/", AroundMarker(source, 1, 1), "ui");
    }

    [Fact]
    public async Task ATerminatedResPathReplacesASegmentWithASpace()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://ui/My| File.png\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "Modal.xscn", AroundMarker(source, 2, 9), "Modal.xscn");
    }

    [Fact]
    public async Task ATerminatedResPathReplacesASegmentEndingInAnEqualsSign()
    {
        using TempProject project = new();
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://ui/a=|\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "Modal.xscn", AroundMarker(source, 2, 0), "Modal.xscn");
    }

    // XML defines no such reference, so the reader keeps it as written and so does a path's folder.
    [Fact]
    public async Task AnHtmlEntityInAResPathIsNotDecoded()
    {
        using TempProject project = new();
        project.Write("caf\u00e9/c.png");

        JsonElement result = await CompleteAsync(Root("<Sprite2D Name=\"S\" Texture=\"res://caf&eacute;/|\" />"), project.SceneUri);

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Fact]
    public async Task AResPathInsertsAnEntryEscaped()
    {
        using TempProject project = new();
        project.Write("ui/a&b.png");
        string source = Root("<Sprite2D Name=\"S\" Texture=\"res://ui/|\" />");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        AssertEdit(result, "a&b.png", AtMarker(source), "a&amp;b.png");
    }

    [Fact]
    public async Task AnEscapedFolderIsListedByItsName()
    {
        using TempProject project = new();
        project.Write("a&b/c.png");

        JsonElement result = await CompleteAsync(Root("<Sprite2D Name=\"S\" Texture=\"res://a&amp;b/|\" />"), project.SceneUri);

        Assert.Equal(["c.png"], Labels(result));
    }

    [Fact]
    public async Task ASlashTypedInAResPathOffersItsFolder()
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(Root("<Sprite2D Name=\"S\" Texture=\"res://ui/|\" />"), project.SceneUri, trigger: SlashTrigger);

        Assert.Contains("icon.png", Labels(result));
    }

    [Theory]
    [InlineData("<Label Name=\"L\" /|")]
    [InlineData("<Label /|")]
    [InlineData("<Control MouseFilter=\"/|\" />")]
    public async Task ASlashTypedAnywhereElseOffersNothing(string inner)
    {
        JsonElement result = await CompleteAsync(Root(inner), trigger: SlashTrigger);

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Fact]
    public async Task AScenePrefixOffersTheScenesOfItsFolder()
    {
        using TempProject project = new();
        string source = SceneRoot("<c:|");

        JsonElement result = await CompleteAsync(source, project.SceneUri);

        Assert.Equal(["c:Modal"], Labels(result));
        AssertEdit(result, "c:Modal", AroundMarker(source, 2, 0), "c:Modal");
    }

    // A tag with no x:Uid row reads as the .xscn, so a .tscn without one would name a file that is not there.
    [Fact]
    public async Task AScenePrefixOffersATscnItsUidRowNames()
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(SceneRoot(UidRow("Old") + "<c:|"), project.SceneUri);

        Assert.Equal(["c:Modal", "c:Old"], Labels(result));
    }

    [Fact]
    public async Task ASceneInBothFormatsIsOfferedOnce()
    {
        using TempProject project = new();
        project.Write("ui/Modal.tscn");

        JsonElement result = await CompleteAsync(SceneRoot(UidRow("Modal") + "<c:|"), project.SceneUri);

        Assert.Equal(["c:Modal"], Labels(result));
    }

    [Fact]
    public async Task ASceneWhoseNameIsNoTagNameIsNotOffered()
    {
        using TempProject project = new();
        project.Write("ui/2x.xscn");
        project.Write("ui/my scene.xscn");
        project.Write("ui/a.b.xscn");

        JsonElement result = await CompleteAsync(SceneRoot("<c:|"), project.SceneUri);

        Assert.Equal(["c:Modal"], Labels(result));
    }

    [Fact]
    public async Task TheDocumentsOwnSceneIsNotOffered()
    {
        using TempProject project = new();
        project.Write("ui/Other.xscn");

        JsonElement result = await CompleteAsync(SceneRoot("<c:|"), project.UriOf("ui/Modal.xscn"));

        Assert.Equal(["c:Other"], Labels(result));
    }

    [Fact]
    public async Task AScenePrefixOffersNothingWithoutAProjectOrAFolder()
    {
        using TempProject project = new();
        JsonElement unbound = await CompleteAsync(Root("<c:|"), project.SceneUri);
        JsonElement bad = await CompleteAsync(SceneRoot("<c:|").Replace("res://ui/", "http://bad", StringComparison.Ordinal), project.SceneUri);
        File.Delete(project.PathOf("project.godot"));

        JsonElement outside = await CompleteAsync(SceneRoot("<c:|"), project.SceneUri);

        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null, JsonValueKind.Null), (unbound.ValueKind, bad.ValueKind, outside.ValueKind));
    }

    [Theory]
    [InlineData("<Button Name=\"B\">\n    <c:|\n  </Button>")]
    [InlineData("<c:Modal Name=\"M\">\n    <c:|\n  </c:Modal>")]
    [InlineData("<x:Instance Name=\"I\" Scene=\"res://ui/Modal.xscn\">\n    <c:|\n  </x:Instance>")]
    [InlineData("<x:Override Path=\"A\">\n    <c:|\n  </x:Override>")]
    public async Task ASceneTagIsOfferedWhereANodeGoes(string inner)
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(SceneRoot(inner), project.SceneUri);

        Assert.Equal(["c:Modal"], Labels(result));
    }

    [Fact]
    public async Task ASceneTagIsOfferedAsAScenesRoot()
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync($"<c:Mo| xmlns:x=\"{FormatNamespace}\" xmlns:c=\"res://ui/\" Name=\"Root\" />\n", project.SceneUri);

        Assert.Equal(["c:Modal"], Labels(result));
    }

    [Theory]
    [InlineData("<x:Resources>\n    <c:|\n  </x:Resources>")]
    [InlineData("<x:Resources>\n    <Theme x:Key=\"T\">\n      <c:|\n    </Theme>\n  </x:Resources>")]
    [InlineData("<Button Name=\"B\">\n    <Button.Theme>\n      <c:|\n    </Button.Theme>\n  </Button>")]
    public async Task ASceneTagIsNotOfferedWhereNoNodeGoes(string inner)
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(SceneRoot(inner), project.SceneUri);

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Fact]
    public async Task AConnectsSignalOffersTheSignalsOfItsNode()
    {
        string source = Root("<Button Name=\"B\">\n    <x:Connect Signal=\"Pre|x\" />\n  </Button>");
        IEnumerable<string> signals = Metadata.SignalsOf(Metadata.FindClassByCSharpName("Button")!).Select(s => s.CSharpName!);

        JsonElement result = await CompleteAsync(source);

        List<string> labels = Labels(result);
        Assert.Equal(signals.Order(StringComparer.OrdinalIgnoreCase), labels);
        Assert.Contains("Pressed", labels);
        Assert.Contains("Ready", labels);
        Assert.Equal(23, Item(result, "Pressed").GetProperty("kind").GetInt32());
        AssertEveryEdit(result, WholeValue(source));
    }

    [Fact]
    public async Task AConnectsSignalUnderTheRootOffersTheRootsSignals()
    {
        List<string> labels = Labels(await CompleteAsync(Root("<x:Connect Signal=\"|\" />")));

        Assert.Contains("Resized", labels);
        Assert.DoesNotContain("Pressed", labels);
    }

    [Theory]
    [InlineData("<x:Override Path=\"A\">\n    <x:Connect Signal=\"|\" />\n  </x:Override>")]
    [InlineData("<x:Instance Name=\"I\" Scene=\"res://ui/Modal.xscn\">\n    <x:Connect Signal=\"|\" />\n  </x:Instance>")]
    [InlineData("<c:Modal Name=\"M\">\n    <x:Connect Signal=\"|\" />\n  </c:Modal>")]
    [InlineData("<Button Name=\"B\">\n    <Button.Theme>\n      <x:Connect Signal=\"|\" />\n    </Button.Theme>\n  </Button>")]
    [InlineData("<x:Resources>\n    <Theme x:Key=\"T\">\n      <x:Connect Signal=\"|\" />\n    </Theme>\n  </x:Resources>")]
    public async Task AConnectsSignalUnderNoKnownNodeOffersNothing(string inner)
    {
        JsonElement result = await CompleteAsync(SceneRoot(inner));

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    // A scene whose root binds c to res://ui/ and holds the inner text, the cursor marked '|'.
    private static string SceneRoot(string inner) =>
        $"<Control xmlns:x=\"{FormatNamespace}\" xmlns:c=\"res://ui/\" Name=\"Root\">\n  {inner}\n</Control>\n";

    private static string UidRow(string scene) => $"<x:Uids>\n    <x:Uid Path=\"res://ui/{scene}.tscn\" Value=\"uid://b\" />\n  </x:Uids>\n  ";

    // The range from some characters before the marker to some after it.
    private static LspRange AroundMarker(string source, int before, int after)
    {
        int cursor = source.IndexOf('|', StringComparison.Ordinal);
        string text = source.Remove(cursor, 1);
        return new LspRange(PositionOf(text, cursor - before), PositionOf(text, cursor + after));
    }

    // A Godot project in a temporary folder, with the files Godot and its editor keep beside the ones a scene names.
    private sealed class TempProject : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("gxaml-ls-paths-").FullName;

        public TempProject()
        {
            Write("project.godot", "config_version=5\n\n[application]\n\nconfig/features=PackedStringArray(\"4.7\", \"C#\")\n");
            foreach (string file in (string[])["Modal.xscn", "Old.tscn", "icon.png", "icon.png.import", "a.gd", "a.gd.uid", ".hidden/a.txt"])
            {
                Write("ui/" + file);
            }

            Write(".godot/a.txt");
        }

        public string SceneUri => UriOf("Main.xscn");

        public string PathOf(string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

        public string UriOf(string relative) => new Uri(PathOf(relative)).AbsoluteUri;

        public void Write(string relative, string text = "")
        {
            string path = PathOf(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
