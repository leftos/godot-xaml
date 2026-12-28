using System.Globalization;
using GodotXaml.Core.Conversion;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

// What a Theme's x:ThemeType elements hold, and that the conversion and the writer agree on it for any Theme.
public sealed class XscnThemeLayoutTests
{
    private static readonly GodotMetadata Metadata = GodotMetadata.LoadBundled("4.7");

    private static readonly GodotMetadata Metadata48 = GodotMetadata.LoadBundled("4.8");

    private static readonly GodotValue Red = new GodotReal(GodotRealKind.Color, [1, 0, 0, 1]);

    [Fact]
    public void OnlyAThemesClassIsATheme()
    {
        Assert.True(XscnThemeLayout.IsTheme(Metadata, new XscnClassType(Metadata.FindClass("Theme")!)));
        Assert.False(XscnThemeLayout.IsTheme(Metadata, new XscnClassType(Metadata.FindClass("StyleBoxFlat")!)));
        Assert.False(XscnThemeLayout.IsTheme(Metadata, new XscnUnknownType("MyTheme")));
        Assert.False(XscnThemeLayout.IsTheme(Metadata, (GodotClassInfo?)null));
        // A class only a later Godot has.
        Assert.False(XscnThemeLayout.IsTheme(Metadata, Metadata48.FindClass("Trail3D")));
    }

    [Fact]
    public void ARepeatedNameIsOneSetMoreThanOnce() =>
        Assert.Equal(["a", "c"], XscnThemeLayout.RepeatedNames(["a", "b", "a", "c", "c", "A", "a"]).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("T/styles/x", false, true)]
    [InlineData("T/fonts/x", false, true)]
    [InlineData("T/icons/x", false, true)]
    [InlineData("T/sounds/x", false, true)]
    [InlineData("T/styles/x", true, false)]
    [InlineData("T/styles/a.b", false, false)]
    [InlineData("T/colors/x", false, false)]
    [InlineData("T/constants/x", false, false)]
    [InlineData("T/font_sizes/x", false, false)]
    [InlineData("T/base_type", false, false)]
    [InlineData("default_font", false, false)]
    public void AnObjectItemCanHoldAResourceInPlace(string godotName, bool repeated, bool expected)
    {
        Assert.Equal(expected, XscnThemeLayout.CanHoldInline(godotName, repeated));
        var resource = new XscnResource { Type = new XscnClassType(Metadata.FindClass("StyleBoxFlat")!) };
        // Comments have a place around a property element.
        var property = new XscnProperty(godotName, new XscnInline(resource)) { LeadingComments = ["a"], TrailingComments = ["b"] };
        Assert.Equal(expected, XscnThemeLayout.IsGrouped(property, repeated));
    }

    public static TheoryData<string, XscnValue, bool> Values =>
        new()
        {
            { "T/colors/x", new XscnScalar(Red), true },
            { "T/colors/x", new XscnScalar(new GodotInt(5)), false },
            { "T/colors/x", new XscnScalar(GodotNull.Instance), false },
            { "T/constants/x", new XscnScalar(new GodotInt(5)), true },
            { "T/constants/x", new XscnScalar(new GodotFloat(5)), false },
            { "T/base_type", new XscnScalar(new GodotStringName("Label")), true },
            { "T/base_type", new XscnScalar(new GodotStringName("")), true },
            { "T/base_type", new XscnScalar(new GodotStringName("a\u0001")), false },
            { "T/base_type", new XscnScalar(new GodotString("Label")), false },
            { "T/base_type", new XscnKeyRef("K"), false },
            { "T/styles/x", new XscnScalar(GodotNull.Instance), true },
            { "T/styles/x", new XscnKeyRef("K"), true },
            { "T/styles/x", new XscnFile("res://a.tres"), true },
            { "T/styles/x", new XscnScalar(new GodotPathRef(null, "a.tres")), false },
            { "T/styles/x", new XscnInvalid("5", "Expected a resource."), false },
            { "T/odd/x", new XscnScalar(new GodotInt(5)), false },
            { "default_font", new XscnFile("res://a.ttf"), false },
        };

    [Theory]
    [MemberData(nameof(Values))]
    public void AnItemOfItsKindsTypeIsGrouped(string godotName, XscnValue value, bool expected)
    {
        var property = new XscnProperty(godotName, value);

        Assert.Equal(expected, XscnThemeLayout.IsGrouped(property, repeated: false));
        Assert.False(XscnThemeLayout.IsGrouped(property, repeated: true));
        Assert.False(XscnThemeLayout.IsGrouped(property with { LeadingComments = ["a"] }, repeated: false));
        Assert.False(XscnThemeLayout.IsGrouped(property with { TrailingComments = ["a"] }, repeated: false));
    }

    // The conversion puts a resource in place by predicting what the writer does; a wrong prediction makes Write throw or the
    // way back differ.
    [Fact]
    public void AnyThemeSurvivesTheConversionTheTextAndTheWayBack()
    {
        for (int seed = 0; seed < 600; seed++)
        {
            TscnDocument source = new RandomTheme(new Random(seed)).Document();
            string context = $"seed {seed.ToString(CultureInfo.InvariantCulture)}:\n{TscnWriter.Write(source)}";

            ConversionResult<XscnDocument> forward = TscnToXscn.Convert(source, Metadata, new ConversionOptions());
            Assert.True(forward.Issues.All(issue => issue.Code == ConversionCodes.UnusedSubResource), context);
            Assert.False(forward.Document.Resources.Any(entry => entry.Key!.Contains('.', StringComparison.Ordinal)), context);
            string text = XscnWriter.Write(forward.Document, Metadata);
            Assert.False(text.Contains(".base_type", StringComparison.Ordinal), context + text);
            Assert.True(
                text.Replace("x:Godot=\"4.7\"", "x:Godot=\"4.8\"", StringComparison.Ordinal) == XscnWriter.Write(forward.Document, Metadata48),
                context
            );

            XscnParseResult parsed = XscnParser.Parse(text, XscnDocumentKind.Resource, Metadata48);
            Assert.True(parsed.Diagnostics.IsEmpty, context + text + string.Join("\n", parsed.Diagnostics));
            Assert.True(text == XscnWriter.Write(parsed.Document, Metadata), context + text);
            TscnDocument back = XscnToTscn.Convert(parsed.Document, Metadata48, new ConversionOptions()).Document;
            Assert.True(Described(source).SequenceEqual(Described(back)), context + text + TscnWriter.Write(back));
        }
    }

    // Each of the Theme's properties in its order, each sub_resource and file in its value as what it holds rather than its id.
    // A kind Godot has not is in no order of Godot's, so those come last, by name.
    private static string[] Described(TscnDocument document)
    {
        var subs = document.SubResources.ToDictionary(sub => sub.Id, StringComparer.Ordinal);
        var files = document.ExtResources.ToDictionary(ext => ext.Id, ext => ext.Path, StringComparer.Ordinal);
        ILookup<bool, TscnProperty> known = document.ResourceProperties.ToLookup(property =>
            !property.Name.Contains("/odd/", StringComparison.Ordinal)
        );
        return Lines(known[true].Concat(known[false].OrderBy(property => property.Name, StringComparer.Ordinal)));

        string[] Lines(IEnumerable<TscnProperty> properties) => [.. properties.Select(property => $"{property.Name} = {Text(property.Value)}")];

        string Text(GodotValue value) =>
            GodotValueWriter.Write(
                ValueReferences.Map(
                    value,
                    reference =>
                        reference switch
                        {
                            GodotResourceRef { Kind: GodotRefKind.External } ext => new GodotString(files[ext.Id]),
                            GodotResourceRef sub => new GodotString($"{subs[sub.Id].Type}: {string.Join("; ", Lines(subs[sub.Id].Properties))}"),
                            _ => reference,
                        }
                ),
                ValueWriteOptions.Default
            );
    }

    /// <summary>A Theme as Godot lists one, its items in ordinal order of their names, with random names, values and uses.</summary>
    private sealed class RandomTheme(Random random)
    {
        private static readonly string[] Types = ["Button", "T", "T-", "0x", "A B", "a.b", "é", "", "my_type", "label", "default_font"];

        private static readonly string[] Kinds = ["colors", "constants", "font_sizes", "fonts", "icons", "styles", "sounds", "odd"];

        private static readonly string[] Items = ["a", "font_color", "0x", "a.b", "a b", "a/y", "", "é", "a:b", "a-b"];

        private static readonly string[] Names = ["", "Named", "a.b", "my box", "StyleBoxFlat1"];

        private readonly int resources = random.Next(5);

        public TscnDocument Document()
        {
            List<TscnProperty> properties = [];
            int count = random.Next(1, 16);
            for (int i = 0; i < count; i++)
            {
                string name = properties.Count > 0 && random.Next(8) == 0 ? properties[random.Next(properties.Count)].Name : Name();
                properties.Add(new TscnProperty(name, Value(name)));
            }

            return new TscnDocument
            {
                Kind = TscnKind.Resource,
                Header = new TscnHeader { Type = "Theme" },
                ExtResources = UsesFile(properties)
                    ?
                    [
                        new TscnExtResource
                        {
                            Type = "Texture2D",
                            Path = "res://a.png",
                            Id = "1_a",
                        },
                    ]
                    : [],
                SubResources = [.. Enumerable.Range(0, resources).Select(SubResource)],
                ResourceProperties = [.. properties.OrderBy(property => property.Name, StringComparer.Ordinal)],
            };
        }

        private static bool UsesFile(List<TscnProperty> properties) =>
            properties.Any(property => property.Value is GodotResourceRef { Kind: GodotRefKind.External });

        // The color tells the resources apart; some take a name that may or may not be a key, and some hold the one before.
        private TscnSubResource SubResource(int index)
        {
            List<TscnProperty> properties = [];
            string name = Pick(Names);
            if (name.Length > 0)
            {
                properties.Add(new TscnProperty("resource_name", new GodotString(name)));
            }

            properties.Add(new TscnProperty("bg_color", new GodotReal(GodotRealKind.Color, [index, 0, 0, 1])));
            if (index > 0 && random.Next(4) == 0)
            {
                properties.Add(new TscnProperty("metadata/inner", Sub(index - 1)));
            }

            return new TscnSubResource
            {
                Type = "StyleBoxFlat",
                Id = Id(index),
                Properties = [.. properties],
            };
        }

        private string Name() =>
            random.Next(5) switch
            {
                0 => Pick(Types) + "/base_type",
                _ => $"{Pick(Types)}/{Pick(Kinds)}/{Pick(Items)}",
            };

        // Mostly a value of the kind's type, else one of any type.
        private GodotValue Value(string name)
        {
            string kind = random.Next(5) == 0 ? "" : name.Split('/')[1];
            return kind switch
            {
                "colors" => new GodotReal(GodotRealKind.Color, [random.NextSingle(), 0.905882f, 0, 1]),
                "constants" or "font_sizes" => new GodotInt(random.Next(-9, 99)),
                "base_type" => random.Next(2) == 0 ? AnyValue() : new GodotStringName(Pick(Types)),
                "fonts" or "icons" or "styles" or "sounds" => ObjectValue(),
                _ => AnyValue(),
            };
        }

        private GodotValue ObjectValue() =>
            random.Next(6) switch
            {
                0 => GodotNull.Instance,
                1 => new GodotResourceRef(GodotRefKind.External, "1_a"),
                _ => AnySub(),
            };

        private GodotValue AnyValue() =>
            random.Next(7) switch
            {
                0 => new GodotFloat(1.5),
                1 => new GodotString("Label"),
                2 => new GodotStringName("Label"),
                3 => GodotNull.Instance,
                4 => new GodotArray([AnySub()], null),
                5 => new GodotInt(3),
                _ => AnySub(),
            };

        private GodotValue AnySub() => resources == 0 ? GodotNull.Instance : Sub(random.Next(resources));

        private static GodotResourceRef Sub(int index) => new(GodotRefKind.Sub, Id(index));

        private static string Id(int index) => "StyleBoxFlat_" + index.ToString(CultureInfo.InvariantCulture);

        private string Pick(string[] from) => from[random.Next(from.Length)];
    }
}
