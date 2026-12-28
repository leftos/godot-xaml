using System.Text.Json;

namespace GodotXaml.LanguageServer.Tests;

public sealed partial class CompletionTests
{
    private static readonly string[] ResourceFamilies = ["Fonts", "Icons", "Sounds", "Styles"];

    [Fact]
    public async Task AThemeRootIsOfferedXThemeType()
    {
        JsonElement result = await CompleteAsync(Theme("<|"), ResourceUri, seams: MetadataSeams.Pinned47);

        Assert.Contains("x:ThemeType", Labels(result));
    }

    [Fact]
    public async Task AThemeTableEntryIsOfferedXThemeType()
    {
        JsonElement result = await CompleteAsync(
            Root("<x:Resources>\n    <Theme x:Key=\"T\">\n      <|\n    </Theme>\n  </x:Resources>"),
            seams: MetadataSeams.Pinned47
        );

        Assert.Contains("x:ThemeType", Labels(result));
    }

    [Fact]
    public async Task AnInlineThemeIsOfferedXThemeType()
    {
        JsonElement result = await CompleteAsync(
            Root("<Control.Theme>\n    <Theme>\n      <|\n    </Theme>\n  </Control.Theme>"),
            seams: MetadataSeams.Pinned47
        );

        Assert.Contains("x:ThemeType", Labels(result));
    }

    [Fact]
    public async Task AStyleBoxIsNotOfferedXThemeType()
    {
        JsonElement result = await CompleteAsync($"<StyleBoxFlat xmlns:x=\"{FormatNamespace}\">\n  <|\n</StyleBoxFlat>\n", ResourceUri);

        Assert.DoesNotContain("x:ThemeType", Labels(result));
    }

    [Fact]
    public async Task AThemeTypeTakesThePropertyElementsOfItsResourceItemsOnly()
    {
        JsonElement result = await CompleteAsync(
            Theme("<x:ThemeType Name=\"Button\">\n    <|\n  </x:ThemeType>"),
            ResourceUri,
            seams: MetadataSeams.Pinned47
        );

        List<string> expected = [.. ResourceItems("Button").Select(i => "x:ThemeType." + i)];
        Assert.NotEmpty(expected);
        Assert.Equal([.. expected.Order(StringComparer.OrdinalIgnoreCase)], Labels(result));
    }

    [Fact]
    public async Task AnItemsPropertyElementOffersTheClassesTheItemTakes()
    {
        string inner = "<x:ThemeType Name=\"Button\">\n    <x:ThemeType.Styles.normal>\n      <|\n    </x:ThemeType.Styles.normal>\n  </x:ThemeType>";

        JsonElement result = await CompleteAsync(Theme(inner), ResourceUri, seams: MetadataSeams.Pinned47);

        List<string> labels = Labels(result);
        Assert.Contains("StyleBoxFlat", labels);
        Assert.Contains("StyleBoxEmpty", labels);
        Assert.DoesNotContain("Theme", labels);
    }

    [Fact]
    public async Task AnEmptyThemeTypeTagTakesNameAndBase()
    {
        JsonElement result = await CompleteAsync(Theme("<x:ThemeType |/>"), ResourceUri, seams: MetadataSeams.Pinned47);

        Assert.Equal(["Base", "Name"], Labels(result));
    }

    [Fact]
    public async Task ATypeNamedByAClassTakesItsItemsAsAttributes()
    {
        JsonElement result = await CompleteAsync(Theme("<x:ThemeType Name=\"Button\" |/>"), ResourceUri, seams: MetadataSeams.Pinned47);

        Assert.Equal(Expected(["Base", .. Items("Button")]), Labels(result));
        Assert.Equal("Color", Item(result, "Colors.font_color").GetProperty("detail").GetString());
    }

    [Fact]
    public async Task AClasssItemsIncludeItsAncestors()
    {
        JsonElement result = await CompleteAsync(Theme("<x:ThemeType Name=\"ConfirmationDialog\" |/>"), ResourceUri, seams: MetadataSeams.Pinned47);

        Assert.Equal(Expected(["Base", .. Items("ConfirmationDialog")]), Labels(result));
        Assert.NotEmpty(Items("ConfirmationDialog"));
    }

    [Fact]
    public async Task ItemsSetByAnAttributeOrAPropertyElementAreNotOfferedAgain()
    {
        string inner =
            "<x:ThemeType Name=\"Button\" Colors.font_color=\"1, 0, 0, 1\" |>\n    <x:ThemeType.Styles.normal>\n"
            + "      <StyleBoxFlat />\n    </x:ThemeType.Styles.normal>\n  </x:ThemeType>";

        JsonElement result = await CompleteAsync(Theme(inner), ResourceUri, seams: MetadataSeams.Pinned47);

        List<string> labels = Labels(result);
        Assert.DoesNotContain("Colors.font_color", labels);
        Assert.DoesNotContain("Styles.normal", labels);
        Assert.DoesNotContain("Name", labels);
        Assert.Contains("Styles.hover", labels);
    }

    [Fact]
    public async Task ABaseChainOfTwoTypesIsFollowedToItsClass()
    {
        string inner = "<x:ThemeType Name=\"Primary\" Base=\"Accent\" |/>\n  <x:ThemeType Name=\"Accent\" Base=\"Button\" />";

        JsonElement result = await CompleteAsync(Theme(inner), ResourceUri, seams: MetadataSeams.Pinned47);

        Assert.Equal(Expected(Items("Button")), Labels(result));
    }

    [Fact]
    public async Task ARingOfBasesHasNoItems()
    {
        string inner = "<x:ThemeType Name=\"A\" Base=\"B\" |/>\n  <x:ThemeType Name=\"B\" Base=\"A\" />";

        JsonElement result = await CompleteAsync(Theme(inner), ResourceUri, seams: MetadataSeams.Pinned47);

        Assert.Empty(Labels(result));
    }

    [Fact]
    public async Task AnUnknownNameWithoutABaseHasNoItems()
    {
        JsonElement result = await CompleteAsync(Theme("<x:ThemeType Name=\"Mine\" |/>"), ResourceUri, seams: MetadataSeams.Pinned47);

        Assert.Equal(["Base"], Labels(result));
    }

    [Fact]
    public async Task ATableEntrysAndAnInlineThemesTypesTakeItems()
    {
        JsonElement table = await CompleteAsync(
            Root("<x:Resources>\n    <Theme x:Key=\"T\">\n      <x:ThemeType Name=\"Button\" |/>\n    </Theme>\n  </x:Resources>"),
            seams: MetadataSeams.Pinned47
        );
        JsonElement inline = await CompleteAsync(
            Root("<Control.Theme>\n    <Theme>\n      <x:ThemeType Name=\"Button\" |/>\n    </Theme>\n  </Control.Theme>"),
            seams: MetadataSeams.Pinned47
        );

        Assert.Contains("Colors.font_color", Labels(table));
        Assert.Contains("Colors.font_color", Labels(inline));
    }

    [Fact]
    public async Task NameOffersTheClassesWithThemeItemsAndBaseAlsoTheOtherTypes()
    {
        string other = "\n  <x:ThemeType Name=\"Accent\" />";

        List<string> names = Labels(await CompleteAsync(Theme("<x:ThemeType Name=\"|\" />" + other), ResourceUri, seams: MetadataSeams.Pinned47));
        List<string> bases = Labels(
            await CompleteAsync(Theme("<x:ThemeType Name=\"Mine\" Base=\"|\" />" + other), ResourceUri, seams: MetadataSeams.Pinned47)
        );

        Assert.Contains("Button", names);
        Assert.Contains("ConfirmationDialog", names);
        Assert.DoesNotContain("Node2D", names);
        Assert.DoesNotContain("BaseButton", names);
        Assert.DoesNotContain("Accent", names);
        Assert.Equal(Expected([.. names, "Accent"]), bases);
    }

    [Fact]
    public async Task AResourceItemsValueOffersTheKeysAndNull()
    {
        string inner =
            "<x:Resources>\n    <StyleBoxFlat x:Key=\"Box\" />\n    <Theme x:Key=\"T\">\n"
            + "      <x:ThemeType Name=\"Button\" Styles.normal=\"|\" />\n    </Theme>\n  </x:Resources>";

        List<string> labels = Labels(await CompleteAsync(Root(inner), seams: MetadataSeams.Pinned47));

        Assert.Equal(["{Box}", "{x:Null}"], labels);
    }

    [Fact]
    public async Task AnItemsResPathOffersTheProjectsFiles()
    {
        using TempProject project = new();

        JsonElement result = await CompleteAsync(
            Theme("<x:ThemeType Name=\"Button\" Styles.normal=\"res://ui/|\" />"),
            project.UriOf("Theme.xres"),
            seams: MetadataSeams.Pinned47
        );

        Assert.Contains("icon.png", Labels(result));
    }

    [Fact]
    public async Task AColorItemsValueOffersNothing()
    {
        JsonElement result = await CompleteAsync(
            Theme("<x:ThemeType Name=\"Button\" Colors.font_color=\"|\" />"),
            ResourceUri,
            seams: MetadataSeams.Pinned47
        );

        Assert.Equal(JsonValueKind.Null, result.ValueKind);
    }

    [Fact]
    public async Task AnUnclosedTypeDoesNotTakeTheItemsALaterTypeSets()
    {
        string inner =
            "<x:ThemeType Name=\"Button\" |\n  <x:ThemeType Name=\"CheckBox\">\n    <x:ThemeType.Styles.normal>\n"
            + "      <StyleBoxFlat />\n    </x:ThemeType.Styles.normal>\n  </x:ThemeType>";

        List<string> labels = await ThemeLabelsAsync(inner);

        Assert.Contains("Styles.normal", labels);
    }

    [Theory]
    [InlineData("<x:ThemeType Name=\"Button\" Styles.normal=\"{x:Null}\">\n    <|\n  </x:ThemeType>")]
    [InlineData(
        "<x:ThemeType Name=\"Button\">\n    <x:ThemeType.Styles.normal>\n      <StyleBoxFlat />\n"
            + "    </x:ThemeType.Styles.normal>\n    <|\n  </x:ThemeType>"
    )]
    [InlineData("<x:Prop Name=\"Button/styles/normal\" Value=\"null\" />\n  <x:ThemeType Name=\"Button\">\n    <|\n  </x:ThemeType>")]
    public async Task APropertyElementOfASetItemIsNotOffered(string inner)
    {
        List<string> labels = await ThemeLabelsAsync(inner);

        Assert.DoesNotContain("x:ThemeType.Styles.normal", labels);
        Assert.Contains("x:ThemeType.Styles.hover", labels);
    }

    [Fact]
    public async Task ThePropertyElementBeingTypedIsStillOffered()
    {
        string inner = "<x:ThemeType Name=\"Button\">\n    <x:ThemeType.Styles.normal|\n  </x:ThemeType>";

        List<string> labels = await ThemeLabelsAsync(inner);

        Assert.Contains("x:ThemeType.Styles.normal", labels);
    }

    [Fact]
    public async Task AChainGoesThroughATypeSetWithXProp()
    {
        string inner = FlatBase + "\n  <x:ThemeType Name=\"Primary\" Base=\"Accent\" |/>";

        List<string> labels = await ThemeLabelsAsync(inner);

        Assert.Equal(Expected(Items("Button")), labels);
    }

    [Fact]
    public async Task ATypeSetWithXPropIsOfferedForBase()
    {
        string inner = FlatBase + "\n  <x:ThemeType Name=\"Primary\" Base=\"|\" />";

        List<string> labels = await ThemeLabelsAsync(inner);

        Assert.Contains("Accent", labels);
    }

    [Fact]
    public async Task AnItemSetWithXPropIsNotOfferedAsAnAttribute()
    {
        string inner = "<x:Prop Name=\"Button/styles/normal\" Value=\"null\" />\n  <x:ThemeType Name=\"Button\" |/>";

        List<string> labels = await ThemeLabelsAsync(inner);

        Assert.DoesNotContain("Styles.normal", labels);
        Assert.Contains("Styles.hover", labels);
    }

    [Fact]
    public async Task ABaseSetWithXPropIsNotOfferedAgain()
    {
        string inner = FlatBase + "\n  <x:ThemeType Name=\"Accent\" |/>";

        List<string> labels = await ThemeLabelsAsync(inner);

        Assert.DoesNotContain("Base", labels);
        Assert.Contains("Styles.normal", labels);
    }

    // A variation of Button written as the flat property the format's writer also reads.
    private const string FlatBase = "<x:Prop Name=\"Accent/base_type\" Value=\"&amp;&quot;Button&quot;\" />";

    private static async Task<List<string>> ThemeLabelsAsync(string inner) =>
        Labels(await CompleteAsync(Theme(inner), ResourceUri, seams: MetadataSeams.Pinned47));

    // A theme resource whose root holds the inner text, the cursor marked '|'.
    private static string Theme(string inner) => $"<Theme xmlns:x=\"{FormatNamespace}\">\n  {inner}\n</Theme>\n";

    private static List<string> Expected(IEnumerable<string> names) => [.. names.Order(StringComparer.OrdinalIgnoreCase)];

    // The class's theme items, its ancestors' included, as the format names them.
    private static List<string> Items(string godotClass) =>
        [.. Metadata.AncestorsOf(Metadata.FindClass(godotClass)!).SelectMany(c => c.ThemeOverrides).Select(t => AttributeName(t.Name)).Distinct()];

    private static IEnumerable<string> ResourceItems(string godotClass) =>
        Items(godotClass).Where(i => ResourceFamilies.Contains(i[..i.IndexOf('.', StringComparison.Ordinal)]));

    // theme_override_font_sizes/font_size is FontSizes.font_size.
    private static string AttributeName(string overrideName)
    {
        string[] parts = overrideName["theme_override_".Length..].Split('/');
        return string.Concat(parts[0].Split('_').Select(w => char.ToUpperInvariant(w[0]) + w[1..])) + "." + parts[1];
    }
}
