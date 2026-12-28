using System.Collections.Immutable;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Themes;

namespace GodotXaml.Core.Tests.Themes;

// One row per case of what a project's theme type names can be.
public sealed class ThemeCheckTests
{
    private static readonly GodotMetadata Metadata = GodotMetadata.LoadBundled("4.7");

    private static ThemeTypeDeclaration Type(string name, string? baseType, int line = 1) => new(name, baseType, line, 1);

    private static ThemeTypeUse Use(string name, string? nodeClass = null, int line = 1) => new(name, nodeClass, line, 1);

    private static ThemeSource Source(string path, ThemeTypeDeclaration[] types, ThemeTypeUse[] uses, bool inAddons = false) =>
        new(path, new ThemeFacts([.. types], [.. uses], [], [], []), inAddons);

    private static ThemeSource Held(string[] classes, string[] strings) => new("h", new ThemeFacts([], [], [], [.. classes], [.. strings]), false);

    private static ImmutableArray<ThemeFinding> Check(string[] literals, params ThemeSource[] sources) =>
        ThemeCheck.Of(sources, literals.ToHashSet(StringComparer.Ordinal), Metadata);

    private static (ThemeFindingKind, string)[] Kinds(params ThemeSource[] sources) => [.. Check([], sources).Select(f => (f.Kind, f.Name))];

    private static (ThemeFindingKind, string)[] Judge(ThemeTypeDeclaration[] types, ThemeTypeUse[] uses) => Kinds(Source("a", types, uses));

    [Fact]
    public void AUseOfATypeWithABaseInAnyThemeIsKnown() =>
        Assert.Empty(Kinds(Source("t", [Type("Big", "Label")], []), Source("s", [Type("Big", null)], [Use("Big", "Label")])));

    [Fact]
    public void AUseOfADefaultVariationIsKnown() => Assert.Empty(Judge([], [Use("HeaderSmall", "Label")]));

    [Fact]
    public void AUseOfTheNodesOwnClassIsFine() => Assert.Empty(Judge([], [Use("Label", "Label")]));

    [Fact]
    public void AUseOfATypeNoThemeGivesABaseWarns() =>
        Assert.Equal([(ThemeFindingKind.VariationWithoutBase, "Big")], Judge([Type("Big", null)], [Use("Big", "Label")]));

    [Theory]
    [InlineData("Missing", "Label")]
    [InlineData("Button", "Label")]
    [InlineData("big", "Label")]
    [InlineData("Missing", null)]
    public void AUseOfATypeDeclaredNowhereIsUnknown(string name, string? nodeClass)
    {
        ImmutableArray<ThemeFinding> found = Check([name], Source("a", [Type("Big", "Label")], [Use(name, nodeClass), Use("Big")]));

        Assert.Equal([new ThemeFinding(ThemeFindingKind.UnknownVariation, "a", 1, 1, name, null)], found);
    }

    [Theory]
    [InlineData("Label")]
    [InlineData("Other")]
    [InlineData("TooltipPanel")]
    public void ABaseThatIsAClassATypeOrADefaultVariationIsKnown(string baseType) =>
        Assert.Empty(Judge([Type("Big", baseType), Type("Other", "Label")], [Use("Big"), Use("Other")]));

    [Fact]
    public void AnyOtherBaseIsUnknown()
    {
        ImmutableArray<ThemeFinding> found = Check([], Source("a", [Type("Big", "Nope")], [Use("Big")]));

        Assert.Equal([new ThemeFinding(ThemeFindingKind.UnknownBase, "a", 1, 1, "Big", "Nope")], found);
    }

    [Theory]
    [InlineData("Button")]
    [InlineData("HeaderLarge")]
    public void AClassTypeOrADefaultVariationIsNeverUnused(string name) => Assert.Empty(Judge([Type(name, null)], []));

    [Fact]
    public void AnAddonTypeIsNeverUnusedButIsKnownAndItsUsesCount()
    {
        ThemeSource addon = Source("addons/a", [Type("Addon", "Label")], [Use("Mine")], inAddons: true);
        ThemeSource mine = Source("m", [Type("Mine", "Label")], [Use("Addon")]);

        Assert.Empty(Kinds(addon, mine));
        Assert.Empty(Kinds(Source("addons/b", [Type("Idle", "Label")], [], inAddons: true)));
    }

    [Fact]
    public void ATypeNamedByAUseABaseOrALiteralIsUsed()
    {
        ThemeSource theme = Source("t", [Type("Used", "Label"), Type("Parent", "Label"), Type("Scripted", "Label")], []);
        ThemeSource other = Source("u", [Type("Child", "Parent")], [Use("Used"), Use("Child")]);

        Assert.Empty(Check(["Scripted"], theme, other));
    }

    [Fact]
    public void AnyOtherTypeIsUnusedOncePerDeclaration()
    {
        ImmutableArray<ThemeFinding> found = Check(["idle"], Source("a", [Type("Idle", "Label")], []), Source("b", [Type("Idle", null)], []));

        Assert.Equal([(ThemeFindingKind.UnusedType, "a"), (ThemeFindingKind.UnusedType, "b")], found.Select(f => (f.Kind, f.Path)));
    }

    [Fact]
    public void AnExtensionClassOfAnyNodeIsAKnownBaseAndNeverUnused() =>
        Assert.Empty(Kinds(Source("a", [Type("Big", "MyExt"), Type("MyExt", null)], [Use("Big")]), Held(["MyExt"], [])));

    [Fact]
    public void AStringADocumentHoldsMarksATypeUsedButNeverKnown()
    {
        ImmutableArray<ThemeFinding> found = Check([], Source("a", [Type("Held", "Label")], [Use("Ghost")]), Held([], ["Held", "Ghost"]));

        Assert.Equal([(ThemeFindingKind.UnknownVariation, "Ghost")], found.Select(f => (f.Kind, f.Name)));
    }

    [Fact]
    public void AScriptLiteralNeverMakesAnUnknownUseKnown()
    {
        ImmutableArray<ThemeFinding> found = Check(["Ghost"], Source("a", [], [Use("Ghost")]));

        Assert.Equal(ThemeFindingKind.UnknownVariation, Assert.Single(found).Kind);
    }

    [Fact]
    public void ATypeWhoseOnlyUserIsItsOwnBaseIsUnused() => Assert.Equal([(ThemeFindingKind.UnusedType, "Ring")], Judge([Type("Ring", "Ring")], []));

    [Fact]
    public void FindingsFollowTheSourcesThenTheLines()
    {
        ThemeSource first = Source("z", [Type("Late", "Label", line: 9)], [Use("Gone", line: 5), Use("Lost", line: 2)]);
        ThemeSource second = Source("a", [Type("Early", "Label", line: 1)], []);

        ImmutableArray<ThemeFinding> found = Check([], first, second);

        Assert.Equal([("z", 2), ("z", 5), ("z", 9), ("a", 1)], found.Select(f => (f.Path, f.Line)));
    }
}
