using System.Collections.Immutable;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Values;
using static GodotXaml.Core.Conversion.DynamicPropertyFamilies;

namespace GodotXaml.Core.Tests.Conversion;

// Each row of the dynamic-family table states how Godot creates its entries; these check every claim against its pattern
// and the metadata, so a row cannot be added without one.
public sealed class DynamicPropertyFamiliesTests
{
    private static readonly GodotMetadata Metadata = GodotMetadata.Load(RepoFiles.PathOf("metadata", "godot-4.7.json"));

    // The class-list names a row may match in the version named here, because that version binds the name in ClassDB where a
    // later version lists it from _get_property_list; each reason says so. The key's Class is the class whose class list holds
    // the name.
    private static readonly Dictionary<(string Version, string Class, string Pattern), string> Allowances = new()
    {
        [("4.7", "AnimationNodeBlendSpace2D", @"^triangles\z")] = "4.7 binds triangles with ADD_PROPERTY; 4.8 lists it from _get_property_list.",
    };

    // The family classes a bundled version lacks, each with the reason that version has no such class.
    private static readonly Dictionary<(string Version, string Class), string> MissingClasses = new()
    {
        [("4.7", "BoneSpaceAdjuster3D")] = "Godot 4.8 added the class (scene/3d/bone_space_adjuster_3d.cpp).",
        [("4.7", "VisualShaderGroup")] = "Godot 4.8 added the class (modules/visual_shader/visual_shader_group.cpp).",
    };

    private static readonly ImmutableArray<GodotMetadata> Bundled = [.. GodotMetadata.BundledVersions.Select(GodotMetadata.LoadBundled)];

    [Fact]
    public void EveryFamilyPatternIsAnchored() => Assert.Empty(Offenders(row => !row.Family.Pattern.ToString().StartsWith('^')));

    // An index is ASCII digits only: \d would also match another script's digits, which Godot never writes.
    [Fact]
    public void NoFamilyPatternUsesDigitClass() =>
        Assert.Empty(Offenders(row => row.Family.Pattern.ToString().Contains(@"\d", StringComparison.Ordinal)));

    // The table is written once for every bundled version, so each of its class names must exist in each of them, but for the
    // classes the reviewed list says a version lacks.
    [Fact]
    public void EveryFamilyClassIsAGodotClass()
    {
        List<string> offenders =
        [
            .. MissingFamilyClasses()
                .Where(missing => !MissingClasses.ContainsKey(missing))
                .Select(missing => $"Godot {missing.Version} {missing.Class}"),
        ];

        Assert.Empty(offenders);
    }

    // A listed class its version has, or no row names, excuses nothing, so it is stale and would outlive the reason.
    [Fact]
    public void NoMissingClassIsStale()
    {
        HashSet<(string Version, string Class)> missing = MissingFamilyClasses();
        List<string> stale =
        [
            .. MissingClasses.Where(entry => !missing.Contains(entry.Key)).Select(entry => $"{entry.Key.Version} {entry.Key.Class}: {entry.Value}"),
        ];

        Assert.True(stale.Count == 0, "Stale missing classes:\n" + string.Join('\n', stale));
    }

    // A class-list name ranks by the class list before any family, so a row over one would be shadowed; no row names one in a
    // version the allowance does not name.
    [Fact]
    public void NoFamilyPatternMatchesAClassListName()
    {
        List<string> offenders =
        [
            .. OffendingClassListNames()
                .Where(row => !Allowances.ContainsKey((row.Version, row.Class, row.Pattern)))
                .Select(row => $"Godot {row.Version} {row.Class} {row.Name} {row.Declaring} {row.Pattern}"),
        ];

        Assert.Empty(offenders);
    }

    // An allowance whose row no longer matches a class-list name hides nothing, so it is stale and would outlive the reason.
    [Fact]
    public void NoAllowanceIsStale()
    {
        HashSet<(string Version, string Class, string Pattern)> offending =
        [
            .. OffendingClassListNames().Select(row => (row.Version, row.Class, row.Pattern)),
        ];
        List<string> stale =
        [
            .. Allowances
                .Where(allowance => !offending.Contains(allowance.Key))
                .Select(allowance => $"{allowance.Key.Version} {allowance.Key.Class} {allowance.Key.Pattern}: {allowance.Value}"),
        ];

        Assert.True(stale.Count == 0, "Stale allowances:\n" + string.Join('\n', stale));
    }

    // Godot writes an index in ASCII digits; \d would also match a non-ASCII digit, such as an Arabic-Indic three.
    [Fact]
    public void AFamilyIndexMatchesAsciiDigitsOnly()
    {
        (string Class, string Ascii, string NonAscii)[] cases =
        [
            ("TileMap", "layer_3/name", "layer_٣/name"),
            ("Animation", "tracks/3/type", "tracks/٣/type"),
            ("AudioEffectEQ", "band_db/3_hz", "band_db/٣_hz"),
            ("TileSetAtlasSource", "0:3/size_in_atlas", "0:٣/size_in_atlas"),
            ("Skeleton3D", "bones/3/name", "bones/٣/name"),
        ];
        foreach ((string cls, string ascii, string nonAscii) in cases)
        {
            DynamicFamily family = Assert.Single(Of(cls), row => row.Pattern.IsMatch(ascii));
            Assert.False(family.Pattern.IsMatch(nonAscii), $"{cls} matched {nonAscii}");
        }
    }

    // A family with a literal is matched by an ordinal comparison in the ranker, so that comparison and its pattern must agree.
    [Fact]
    public void ALiteralFamilyMatchesAsItsPatternDoes()
    {
        Assert.Contains(All, row => row.Family.Literal is not null);
        List<string> offenders = [];
        foreach ((string cls, DynamicFamily family) in All)
        {
            if (family.Literal is not { } literal)
            {
                continue;
            }

            string text = literal.Text;
            string different = text[..^1] + (text[^1] == 'x' ? 'y' : 'x');
            string[] names = [text, text + "x", different, string.Empty, text + "\n"];
            foreach (string name in names)
            {
                if (PropertyOrder.MatchesLiteral(literal, name) != family.Pattern.IsMatch(name))
                {
                    offenders.Add($"{cls} {family.Pattern} {name}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void AnOnKeyFamilyNamesItsEntryAndKeyOrder()
    {
        Assert.Empty(
            Offenders(row =>
                row.Family.Creation == EntryCreation.OnKey
                && (!Has(row.Family, "index") || row.Family.SizedBy is not null || IsNested(row.Family) || !HasKeyOrder(row.Family))
            )
        );
    }

    [Fact]
    public void ASizedFirstFamilyIsSizedByAPropertyRankedBeforeIt()
    {
        List<(string Class, DynamicFamily Family)> rows = [.. All];
        List<string> offenders = [];
        for (int index = 0; index < rows.Count; index++)
        {
            (string cls, DynamicFamily family) = rows[index];
            if (family.Creation == EntryCreation.SizedFirst && !IsSizedFirst(rows, index))
            {
                offenders.Add($"{cls} {family.Pattern} sized by {family.SizedBy ?? "null"}");
            }
        }

        Assert.Empty(offenders);
    }

    // Whether the row names a count property the metadata lists for its class or an ancestor, or an earlier row of its class
    // matches in full; and either has no entry order of its own, or names its entries and keys with a distinct key order.
    private static bool IsSizedFirst(List<(string Class, DynamicFamily Family)> rows, int index)
    {
        (string cls, DynamicFamily family) = rows[index];
        bool sized =
            family.SizedBy is { } sizedBy
            && (IsListed(cls, sizedBy) || rows.Take(index).Any(earlier => earlier.Class == cls && MatchesInFull(earlier.Family, sizedBy)));
        return sized && IsOrderedAsSized(family);
    }

    // A sized row with an index group names its keys with a distinct key order (and a distinct nested one); a row without
    // one has no keys, no nested entries and no orders.
    private static bool IsOrderedAsSized(DynamicFamily family) =>
        Has(family, "index")
            ? Has(family, "key") && HasKeyOrder(family) && IsDistinct(family.SubKeyOrder)
            : !Has(family, "key") && !IsNested(family) && family.KeyOrder.IsEmpty;

    // A nested entry is ordered inside its outer entry's key, so a row naming one names the outer entry and key too; a nested
    // key order needs a subkey group to read, while a row may name nested entries without keys (a list of collisions).
    [Fact]
    public void ANestedEntryNamesItsOuterEntry() =>
        Assert.Empty(
            Offenders(row =>
                ((Has(row.Family, "subindex") || Has(row.Family, "subkey")) && !(Has(row.Family, "index") && Has(row.Family, "key")))
                || (!row.Family.SubKeyOrder.IsEmpty && !Has(row.Family, "subkey"))
            )
        );

    [Fact]
    public void AnAnyOrderFamilyHasNoEntryOrder()
    {
        Assert.Empty(
            Offenders(row =>
                row.Family.Creation == EntryCreation.AnyOrder
                && (
                    Has(row.Family, "index")
                    || Has(row.Family, "key")
                    || IsNested(row.Family)
                    || !row.Family.KeyOrder.IsEmpty
                    || row.Family.SizedBy is not null
                )
            )
        );
    }

    // A by-mode family places each name by its key in the order its sibling property's value picks, so it names a key and no
    // entry, and carries a distinct order per listed value, and no other row carries a sibling or orders.
    [Fact]
    public void AByModeFamilyNamesItsKeyAndAnOrderPerMode()
    {
        Assert.Contains(All, row => row.Family.Creation == EntryCreation.ByMode);
        Assert.Empty(
            Offenders(row =>
                row.Family.Creation == EntryCreation.ByMode
                    ? !IsKeyedByMode(row.Family)
                    : row.Family.ModeBy is not null || !row.Family.ModeKeyOrders.IsEmpty
            )
        );
    }

    // A by-mode family's order is chosen by a property its class ranks before it: one the metadata lists for the class or an
    // ancestor, or one an earlier row of its class matches in full.
    [Fact]
    public void AByModeFamilyIsChosenByAPropertyRankedBeforeIt()
    {
        List<(string Class, DynamicFamily Family)> rows = [.. All];
        List<string> offenders = [];
        for (int index = 0; index < rows.Count; index++)
        {
            (string cls, DynamicFamily family) = rows[index];
            if (family.Creation == EntryCreation.ByMode && !IsRankedBefore(rows, index, family.ModeBy))
            {
                offenders.Add($"{cls} {family.Pattern} chosen by {family.ModeBy ?? "null"}");
            }
        }

        Assert.Empty(offenders);
    }

    // A ranked family places each name by its own ranker over the pattern's groups and a Godot class's list, so it carries a
    // ranker and the class it reads, and no key order, nested order, count property or sibling; no other row carries either.
    [Fact]
    public void ARankedFamilyHasARankerAndNoKeyOrders()
    {
        Assert.Contains(All, row => row.Family.Creation == EntryCreation.Ranked);
        Assert.Empty(
            Offenders(row =>
                row.Family.Creation == EntryCreation.Ranked
                    ? !IsRankedAlone(row.Family)
                    : row.Family.Ranker is not null || row.Family.ListedBy is not null
            )
        );
    }

    // A by-name family places each name by its place among the section's names of the family sorted by code point, so its
    // pattern is a literal prefix, and it carries no key order, nested order, count property, sibling or ranker.
    [Fact]
    public void AByNameFamilyIsALiteralPrefixWithNoKeyOrderSiblingOrRanker()
    {
        Assert.Contains(All, row => row.Family.Creation == EntryCreation.ByName);
        Assert.Empty(Offenders(row => row.Family.Creation == EntryCreation.ByName && !IsLiteralPrefixAlone(row.Family)));
    }

    // A by-matched-name family is sorted as a by-name one, but no literal names it, so its pattern does; it carries no key
    // order, nested order, count property, sibling or ranker.
    [Fact]
    public void AByMatchedNameFamilyIsAPatternWithNoKeyOrderSiblingOrRanker()
    {
        Assert.Contains(All, row => row.Family.Creation == EntryCreation.ByMatchedName);
        Assert.Empty(Offenders(row => row.Family.Creation == EntryCreation.ByMatchedName && !IsPatternAlone(row.Family)));
    }

    private static bool IsPatternAlone(DynamicFamily family) =>
        family.Literal is null && !Has(family, "index") && !Has(family, "key") && !IsNested(family) && HasNoOrders(family);

    // A by-path family places each name by its node path among the section's paths of the family, then by its key, so its
    // pattern is a literal prefix with no groups, and it carries a distinct key order and no nested order, count property,
    // sibling or ranker.
    [Fact]
    public void AByPathFamilyIsALiteralPrefixWithAKeyOrderAlone()
    {
        Assert.Contains(All, row => row.Family.Creation == EntryCreation.ByPath);
        Assert.Empty(Offenders(row => row.Family.Creation == EntryCreation.ByPath && !IsLiteralPrefixWithKeys(row.Family)));
    }

    private static bool IsLiteralPrefixWithKeys(DynamicFamily family) =>
        !family.KeyOrder.IsEmpty && IsDistinct(family.KeyOrder) && IsLiteralPrefixAlone(family with { KeyOrder = [] });

    private static bool IsLiteralPrefixAlone(DynamicFamily family) =>
        family.Literal is { Kind: LiteralMatch.Prefix } && !Has(family, "index") && !Has(family, "key") && !IsNested(family) && HasNoOrders(family);

    // A by-source family places each name by its place in a list read from a sibling property's value (a ShaderMaterial's
    // shader, a MeshInstance3D's mesh), so its pattern is a literal prefix, it names a sibling its class ranks before it and
    // what to read there, and carries no key order, nested order, count property, mode sibling or ranker; no other row
    // carries a source sibling.
    [Fact]
    public void ABySourceFamilyIsReadFromASiblingRankedBeforeIt()
    {
        Assert.Contains(All, row => row.Family.Creation == EntryCreation.BySource);
        List<(string Class, DynamicFamily Family)> rows = [.. All];
        List<string> offenders = [];
        for (int index = 0; index < rows.Count; index++)
        {
            (string cls, DynamicFamily family) = rows[index];
            bool fails =
                family.Creation == EntryCreation.BySource
                    ? !IsLiteralPrefixAlone(family) || family.SourceRead is null || !IsRankedBefore(rows, index, family.SourceBy)
                    : family.SourceBy is not null || family.SourceRead is not null;
            if (fails)
            {
                offenders.Add($"{cls} {family.Pattern} read from {family.SourceBy ?? "null"}");
            }
        }

        Assert.Empty(offenders);
    }

    // No key order, count property, sibling or ranker.
    private static bool HasNoOrders(DynamicFamily family) =>
        family.KeyOrder.IsEmpty && family.SizedBy is null && HasNoModeOrders(family) && family.Ranker is null && family.ListedBy is null;

    // A ranker reading a Godot class when it reads a class list at all, and no key order, nested order, count property or sibling.
    private static bool IsRankedAlone(DynamicFamily family) =>
        family.Ranker is not null
        && (family.ListedBy is not { } listedBy || Metadata.FindClass(listedBy) is not null)
        && family.KeyOrder.IsEmpty
        && family.SubKeyOrder.IsEmpty
        && family.SizedBy is null
        && HasNoModeOrders(family);

    private static bool HasNoModeOrders(DynamicFamily family) => family.ModeBy is null && family.ModeKeyOrders.IsEmpty;

    private static bool IsRankedBefore(List<(string Class, DynamicFamily Family)> rows, int index, string? property)
    {
        string cls = rows[index].Class;
        return property is not null
            && (IsListed(cls, property) || rows.Take(index).Any(earlier => earlier.Class == cls && MatchesInFull(earlier.Family, property)));
    }

    // A key group and no entry, nested level, single key order or count property.
    private static bool IsKeyedByMode(DynamicFamily family) =>
        Has(family, "key")
        && !Has(family, "index")
        && !IsNested(family)
        && family.KeyOrder.IsEmpty
        && family.SizedBy is null
        && HasModeOrders(family);

    // A sibling property, an order per value with at least one listed, each distinct, and a lookup per order.
    private static bool HasModeOrders(DynamicFamily family) =>
        family.ModeBy is not null
        && family.ModeKeyOrders.Any(order => !order.IsEmpty)
        && family.ModeKeyOrders.All(IsDistinct)
        && family.ModeKeyLookups.Length == family.ModeKeyOrders.Length;

    // Whether the row names nested entries or keys, or carries a nested key order.
    private static bool IsNested(DynamicFamily family) => Has(family, "subindex") || Has(family, "subkey") || !family.SubKeyOrder.IsEmpty;

    // A row with a key group carries a non-empty, distinct key order; a row without one carries none.
    private static bool HasKeyOrder(DynamicFamily family) =>
        Has(family, "key") ? !family.KeyOrder.IsEmpty && IsDistinct(family.KeyOrder) : family.KeyOrder.IsEmpty;

    private static bool IsDistinct(ImmutableArray<string> keys) => keys.Distinct(StringComparer.Ordinal).Count() == keys.Length;

    // Every class-list name a family row matches in each bundled version, with the class that lists it and the row's class and
    // pattern.
    private static List<(string Version, string Class, string Name, string Declaring, string Pattern)> OffendingClassListNames()
    {
        List<(string Version, string Class, string Name, string Declaring, string Pattern)> offenders = [];
        foreach (string version in GodotMetadata.BundledVersions)
        {
            var metadata = GodotMetadata.LoadBundled(version);
            foreach (GodotClassInfo cls in metadata.Classes)
            {
                List<(string Class, DynamicFamily Family)> families =
                [
                    .. metadata.ChainOf(cls).SelectMany(declaring => Of(declaring.Name).Select(family => (declaring.Name, family))),
                ];
                foreach (string name in cls.ListOrder)
                {
                    offenders.AddRange(
                        families
                            .Where(row => row.Family.Pattern.IsMatch(name))
                            .Select(row => (version, cls.Name, name, row.Class, row.Family.Pattern.ToString()))
                    );
                }
            }
        }

        return offenders;
    }

    // The rows that fail the check, each named by its class and pattern.
    private static List<string> Offenders(Func<(string Class, DynamicFamily Family), bool> fails) =>
        [.. All.Where(fails).Select(row => $"{row.Class} {row.Family.Pattern}")];

    private static bool Has(DynamicFamily family, string group) => family.Pattern.GetGroupNames().Contains(group, StringComparer.Ordinal);

    // Whether every bundled version that has the class, and at least one, lists the property for it or one of its ancestors.
    private static bool IsListed(string cls, string property)
    {
        List<GodotMetadata> having = [.. Bundled.Where(metadata => metadata.FindClass(cls) is not null)];
        return having.Count > 0 && having.All(metadata => metadata.FindProperty(metadata.FindClass(cls)!, property) is not null);
    }

    // The classes the table names that a bundled version lacks.
    private static HashSet<(string Version, string Class)> MissingFamilyClasses() =>
        [.. Bundled.SelectMany(metadata => All.Where(row => metadata.FindClass(row.Class) is null).Select(row => (metadata.Version, row.Class)))];

    private static bool MatchesInFull(DynamicFamily family, string name) =>
        family.Pattern.Match(name) is { Success: true } match && match.Value == name;
}
