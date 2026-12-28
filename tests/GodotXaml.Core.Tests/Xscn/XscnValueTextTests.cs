using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Values;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

public sealed class XscnValueTextTests
{
    private static readonly GodotMetadata Real = GodotMetadata.Load(RepoFiles.PathOf("metadata", "godot-4.7.json"));
    private static readonly XscnPropertyNames Names = new(Real);

    [Fact]
    public void AVectorIsItsComponents()
    {
        XscnValueType type = TypeOf("Label", "CustomMinimumSize");

        Assert.Equal(new XscnScalar(new GodotReal(GodotRealKind.Vector2, [640, 0])), XscnValueText.Read("640, 0", type));
        Assert.Equal("640, 0", Text(new XscnScalar(new GodotReal(GodotRealKind.Vector2, [640, 0])), type));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("640", type));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("640, x", type));
    }

    [Fact]
    public void AnIntVectorIsItsIntegerComponents()
    {
        XscnValueType type = new("Vector2i", null);

        Assert.Equal(new XscnScalar(new GodotInts(GodotIntKind.Vector2I, [3, -4])), XscnValueText.Read("3, -4", type));
        Assert.Equal("3, -4", Text(new XscnScalar(new GodotInts(GodotIntKind.Vector2I, [3, -4])), type));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("3.5, 4", type));
    }

    [Fact]
    public void AColorIsExactlyFourComponents()
    {
        XscnValueType type = TypeOf("Label", "Modulate");
        var halfWhite = new XscnScalar(new GodotReal(GodotRealKind.Color, [1, 1, 1, 0.5f]));

        Assert.Equal(halfWhite, XscnValueText.Read("1, 1, 1, 0.5", type));
        Assert.Equal("1, 1, 1, 0.5", Text(halfWhite, type));
        XscnInvalid invalid = Assert.IsType<XscnInvalid>(XscnValueText.Read("1, 1, 1", type));
        Assert.Equal("1, 1, 1", invalid.Text);
        Assert.Contains("4", invalid.Message, StringComparison.Ordinal);
    }

    public static TheoryData<float[], string> HexColors =>
        new()
        {
            { [0.2f, 0.4f, 0.6f, 1f], "#336699" },
            { [0f, 0f, 0f, 1f], "#000000" },
            { [1f, 128 / 255f, 0f, 128 / 255f], "#ff800080" },
            { [14 / 255f, 21 / 255f, 28 / 255f, 235 / 255f], "#0e151ceb" },
        };

    [Theory]
    [MemberData(nameof(HexColors))]
    public void AColorHexHoldsExactlyIsWrittenAsHex(float[] components, string expected)
    {
        XscnValueType type = TypeOf("Label", "Modulate");
        var color = new XscnScalar(new GodotReal(GodotRealKind.Color, [.. components]));

        Assert.Equal(expected, Text(color, type));
        Assert.Equal(color, XscnValueText.Read(expected, type));
        Assert.Equal(color, XscnValueText.Read(expected, XscnValueType.Unknown));
    }

    [Theory]
    [InlineData(0.5f, 0f, 0f, 1f, "0.5, 0, 0, 1")]
    [InlineData(0f, 0.352941f, 0f, 1f, "0, 0.352941, 0, 1")]
    [InlineData(0f, 0f, 0f, 0.92f, "0, 0, 0, 0.92")]
    [InlineData(-0.1f, 0f, 0f, 1f, "-0.1, 0, 0, 1")]
    [InlineData(0f, 0f, 1.5f, 1f, "0, 0, 1.5, 1")]
    [InlineData(float.NaN, 0f, 0f, 1f, "nan, 0, 0, 1")]
    [InlineData(0f, float.PositiveInfinity, 0f, 1f, "0, inf, 0, 1")]
    public void AColorHexWouldMoveStaysFourNumbers(float r, float g, float b, float a, string expected)
    {
        XscnValueType type = TypeOf("Label", "Modulate");
        var color = new XscnScalar(new GodotReal(GodotRealKind.Color, [r, g, b, a]));

        Assert.Equal(expected, Text(color, type));
        Assert.Equal($"Color({expected})", Text(color, XscnValueType.Unknown));
        Assert.Equal(color, XscnValueText.Read(expected, type));
    }

    [Theory]
    [InlineData("#F80", 1f, 8 / 15f, 0f, 1f)]
    [InlineData("#f808", 1f, 8 / 15f, 0f, 8 / 15f)]
    [InlineData("#ff80", 1f, 1f, 8 / 15f, 0f)]
    [InlineData("#FF8000", 1f, 128 / 255f, 0f, 1f)]
    [InlineData("#ff800080", 1f, 128 / 255f, 0f, 128 / 255f)]
    [InlineData(" #ff8000 ", 1f, 128 / 255f, 0f, 1f)]
    public void AHexColorReadsTypedAndUntyped(string text, float r, float g, float b, float a)
    {
        var color = new XscnScalar(new GodotReal(GodotRealKind.Color, [r, g, b, a]));

        Assert.Equal(color, XscnValueText.Read(text, TypeOf("Label", "Modulate")));
        Assert.Equal(color, XscnValueText.Read(text, XscnValueType.Unknown));
    }

    [Theory]
    [InlineData("#")]
    [InlineData("#ff")]
    [InlineData("#ff800")]
    [InlineData("#ff80000")]
    [InlineData("#ff80000000")]
    [InlineData("#gg0000")]
    public void ABadHexColorIsInvalidTypedAndUntyped(string text)
    {
        XscnInvalid typed = Assert.IsType<XscnInvalid>(XscnValueText.Read(text, TypeOf("Label", "Modulate")));

        Assert.Equal(text, typed.Text);
        Assert.Equal("Expected 4 numbers separated by commas, or a hex color such as #ff8000 or #ff800080.", typed.Message);
        Assert.IsType<XscnInvalid>(XscnValueText.Read(text, XscnValueType.Unknown));
    }

    // Godot's tokenizer reads a code of a wrong length as black once another character follows it (color.cpp:331-370).
    [Theory]
    [InlineData("#ff800 ")]
    [InlineData(" #gg0000 ")]
    [InlineData("#ff8000 junk")]
    public void UntypedTextThatStartsAsAHexColorIsAColorOrInvalid(string text)
    {
        XscnInvalid invalid = Assert.IsType<XscnInvalid>(XscnValueText.Read(text, XscnValueType.Unknown));

        Assert.Equal(text, invalid.Text);
        Assert.Equal("Expected 4 numbers separated by commas, or a hex color such as #ff8000 or #ff800080.", invalid.Message);
    }

    [Fact]
    public void AFloatKeepsItsDigitsAndHasNoTrailingZero()
    {
        XscnValueType type = TypeOf("Control", "AnchorRight");

        XscnValue read = XscnValueText.Read("0.078431375", type);

        Assert.Equal(new XscnScalar(new GodotFloat(0.078431375)), read);
        Assert.Equal("0.078431375", Text(read, type));
        Assert.Equal("1", Text(new XscnScalar(new GodotFloat(1.0)), type));
        Assert.Equal(new XscnScalar(new GodotFloat(1.0)), XscnValueText.Read("1", type));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("one", type));
    }

    [Fact]
    public void ABoolIsTrueOrFalseInEitherCase()
    {
        XscnValueType type = TypeOf("Label", "Visible");

        Assert.Equal(new XscnScalar(new GodotBool(false)), XscnValueText.Read("False", type));
        Assert.Equal(new XscnScalar(new GodotBool(false)), XscnValueText.Read("false", type));
        Assert.Equal("False", Text(new XscnScalar(new GodotBool(false)), type));
        Assert.Equal("True", Text(new XscnScalar(new GodotBool(true)), type));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("yes", type));
    }

    [Fact]
    public void AnEnumIntIsWrittenByName()
    {
        XscnValueType type = TypeOf("Control", "MouseFilter");

        Assert.Equal(new XscnScalar(new GodotInt(2)), XscnValueText.Read("Ignore", type));
        Assert.Equal("Ignore", Text(new XscnScalar(new GodotInt(2)), type));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("Nope", type));
        Assert.Equal("7", Text(new XscnScalar(new GodotInt(7)), TypeOf("Control", "ZIndex")));
    }

    [Theory]
    [InlineData("[b]Bold[/b]")]
    [InlineData("{0} items")]
    [InlineData("\"quoted\"")]
    [InlineData("#ff8000")]
    public void AStringIsLiteralWhateverItsFirstCharacter(string text)
    {
        XscnValueType type = TypeOf("Label", "Text");

        Assert.Equal(new XscnScalar(new GodotString(text)), XscnValueText.Read(text, type));
        Assert.Equal(text, Text(new XscnScalar(new GodotString(text)), type));
    }

    [Fact]
    public void AStringPropertyWithAStringNameDefaultReadsAStringName()
    {
        XscnValueType type = TypeOf("Label", "ThemeTypeVariation");

        Assert.Equal(new XscnScalar(new GodotStringName("DialogShell")), XscnValueText.Read("DialogShell", type));
        Assert.Equal("DialogShell", Text(new XscnScalar(new GodotStringName("DialogShell")), type));
    }

    // Declared StringName; the getters return String, which Godot writes.
    [Theory]
    [InlineData("VisualShaderNodeFloatParameter", "ParameterName")]
    [InlineData("SpringBoneCollisionSphere3D", "BoneName")]
    public void AStringNamePropertyWhoseClassDefaultIsAStringReadsAString(string className, string attributeName)
    {
        XscnValueType type = TypeOf(className, attributeName);

        Assert.Equal(new XscnScalar(new GodotString("Hips")), XscnValueText.Read("Hips", type));
        Assert.Equal("Hips", Text(new XscnScalar(new GodotString("Hips")), type));
    }

    // Declared float; get_oversampling returns int.
    [Fact]
    public void AFloatPropertyWhoseDefaultIsAnIntReadsAnInt()
    {
        XscnValueType type = TypeOf("AudioEffectPitchShift", "Oversampling");

        Assert.Equal(new XscnScalar(new GodotInt(8)), XscnValueText.Read("8", type));
        Assert.Equal("8", Text(new XscnScalar(new GodotInt(8)), type));
    }

    // Godot's loader takes a float for oversampling and set_oversampling converts it, so the declared type still reads.
    [Fact]
    public void AValueOfTheDeclaredTypeStillReads()
    {
        XscnValueType type = TypeOf("AudioEffectPitchShift", "Oversampling");

        Assert.Equal(new XscnScalar(new GodotFloat(8.5)), XscnValueText.Read("8.5", type));
        Assert.Equal("8.5", Text(new XscnScalar(new GodotFloat(8.5)), type));
    }

    // With no class known, a property is typed by its own default: oversampling's is an int. The C# name Oversampling is
    // shared by classes whose types disagree, so this is the typing XscnPropertyNames gives the property itself.
    [Fact]
    public void APropertyOfNoKnownClassIsTypedByItsOwnDefault()
    {
        GodotPropertyInfo property = Real.FindProperty(Real.FindClass("AudioEffectPitchShift")!, "oversampling")!;

        Assert.Equal("int", XscnValueText.TypeOf(Real, property).VariantType);
    }

    // Declared StringName; get_bone_name returns String. SpringBoneCollision3D keeps no defaults, so only the getter type
    // the metadata records types it.
    [Fact]
    public void AMisdeclaredPropertyOfAClassWithNoDefaultsIsTypedByItsGetter()
    {
        XscnValueType type = TypeOf("SpringBoneCollision3D", "BoneName");

        Assert.Equal("String", type.VariantType);
        Assert.Equal(new XscnScalar(new GodotString("Hips")), XscnValueText.Read("Hips", type));
        Assert.Equal("Hips", Text(new XscnScalar(new GodotString("Hips")), type));
    }

    // Declared StringName with no default of its own (VisualShaderNodeVarying cannot be instantiated); get_varying_name
    // returns String. With no class known, an instance's or override's attribute is typed by that getter too.
    [Fact]
    public void AMisdeclaredPropertyOfNoKnownClassIsTypedByItsGetter()
    {
        XscnValueType type = Names.Resolve(null, "VaryingName").Type;

        Assert.Equal("String", type.VariantType);
        Assert.Equal(new XscnScalar(new GodotString("v")), XscnValueText.Read("v", type));
        Assert.Equal("v", Text(new XscnScalar(new GodotString("v")), type));
    }

    // Declared String; the getter returns a Vector3.
    [Fact]
    public void AStringPropertyWhoseDefaultIsAVectorReadsAVector()
    {
        XscnValueType type = TypeOf("XRPose", "LinearVelocity");

        Assert.Equal(new XscnScalar(new GodotReal(GodotRealKind.Vector3, [1, 2, 3])), XscnValueText.Read("1, 2, 3", type));
        Assert.Equal("1, 2, 3", Text(new XscnScalar(new GodotReal(GodotRealKind.Vector3, [1, 2, 3])), type));
    }

    [Fact]
    public void ANodePathIsTheBarePath()
    {
        XscnValueType type = new("NodePath", null);

        XscnValue read = XscnValueText.Read("../Panel", type);

        Assert.Equal("../Panel", Assert.IsType<GodotNodePath>(Assert.IsType<XscnScalar>(read).Value).Path);
        Assert.Equal("../Panel", Text(read, type));
    }

    [Fact]
    public void AnUnknownTypeIsGodotValueText()
    {
        XscnValueType type = Names.Resolve(Real.FindClass("Node"), "Target").Type;

        XscnValue path = XscnValueText.Read("NodePath(\"../..\")", type);
        XscnValue title = XscnValueText.Read("\"[Esc] to close\"", type);

        Assert.Equal("../..", Assert.IsType<GodotNodePath>(Assert.IsType<XscnScalar>(path).Value).Path);
        Assert.Equal(new XscnScalar(new GodotString("[Esc] to close")), title);
        Assert.Equal("\"[Esc] to close\"", Text(title, type));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("[Esc] to close", type));
    }

    [Fact]
    public void AnObjectIsAFileAKeyOrNull()
    {
        XscnValueType texture = TypeOf("TextureRect", "Texture");
        XscnValueType theme = TypeOf("Control", "Theme");

        Assert.Equal(new XscnFile("res://a.png"), XscnValueText.Read("res://a.png", texture));
        Assert.Equal(new XscnKeyRef("Card"), XscnValueText.Read("{Card}", theme));
        Assert.Equal(new XscnScalar(GodotNull.Instance), XscnValueText.Read("{x:Null}", theme));
        Assert.Equal("res://a.png", Text(new XscnFile("res://a.png"), texture));
        Assert.Equal("{Card}", Text(new XscnKeyRef("Card"), theme));
        Assert.Equal("{x:Null}", Text(new XscnScalar(GodotNull.Instance), theme));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("a.png", texture));
        Assert.IsType<XscnInvalid>(XscnValueText.Read("{}", theme));
    }

    [Fact]
    public void ATransformIsGodotValueText()
    {
        XscnValueType type = TypeOf("Node3D", "Transform");
        const string text = "Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, 2, 3, 4)";

        XscnValue read = XscnValueText.Read(text, type);

        Assert.IsType<GodotReal>(Assert.IsType<XscnScalar>(read).Value);
        Assert.Equal(text, Text(read, type));
    }

    [Fact]
    public void AFileInsideGodotValueTextIsAResourceAndExtResourceIsRejected()
    {
        XscnValue resource = XscnValueText.Read("[Resource(\"res://a.png\")]", XscnValueType.Unknown);
        XscnValue external = XscnValueText.Read("[ExtResource(\"1\")]", XscnValueType.Unknown);

        Assert.IsType<XscnScalar>(resource);
        XscnInvalid invalid = Assert.IsType<XscnInvalid>(external);
        Assert.Contains("ExtResource", invalid.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInvalidValueWritesItsTextBack() =>
        Assert.Equal("1, 1, 1", Text(new XscnInvalid("1, 1, 1", "expected four"), TypeOf("Label", "Modulate")));

    [Fact]
    public void AValueThatDoesNotFitItsCompactFormNeedsXProp()
    {
        AssertNeedsProp(TypeOf("Label", "Text"), new GodotInt(5), "5");
        AssertNeedsProp(TypeOf("Label", "CustomMinimumSize"), new GodotInts(GodotIntKind.Vector2I, [1, 2]), "Vector2i(1, 2)");
        AssertNeedsProp(TypeOf("Control", "AnchorRight"), new GodotInt(1), "1");
        AssertNeedsProp(TypeOf("Label", "ThemeTypeVariation"), new GodotString("Plain"), "\"Plain\"");
        AssertNeedsProp(TypeOf("Control", "Theme"), new GodotInt(3), "3");
    }

    [Fact]
    public void EveryValueThatFitsItsCompactFormRoundTrips()
    {
        (XscnValueType Type, XscnValue Value)[] cases =
        [
            (TypeOf("Label", "Text"), new XscnScalar(new GodotString("a, b"))),
            (TypeOf("Label", "ThemeTypeVariation"), new XscnScalar(new GodotStringName("Title"))),
            (TypeOf("Control", "AnchorRight"), new XscnScalar(new GodotFloat(0.1))),
            (TypeOf("Control", "AnchorRight"), new XscnScalar(new GodotFloat(double.NegativeInfinity))),
            (TypeOf("Label", "Visible"), new XscnScalar(new GodotBool(true))),
            (TypeOf("Control", "SizeFlagsHorizontal"), new XscnScalar(new GodotInt(5))),
            (TypeOf("Control", "AnchorsPreset"), new XscnScalar(new GodotInt(-1))),
            (new XscnValueType("NodePath", null), new XscnScalar(new GodotNodePath("../a:b"))),
            (TypeOf("Label", "CustomMinimumSize"), new XscnScalar(new GodotReal(GodotRealKind.Vector2, [0.1f, -3]))),
            (TypeOf("Label", "Modulate"), new XscnScalar(new GodotReal(GodotRealKind.Color, [0.2f, 0.4f, 0.6f, 1]))),
            (new XscnValueType("Vector3i", null), new XscnScalar(new GodotInts(GodotIntKind.Vector3I, [1, 2, 3]))),
            (TypeOf("Control", "Theme"), new XscnScalar(GodotNull.Instance)),
            (TypeOf("Control", "Theme"), new XscnFile("res://t.tres")),
            (TypeOf("Control", "Theme"), new XscnKeyRef("Card")),
            (TypeOf("Node3D", "Transform"), new XscnScalar(new GodotReal(GodotRealKind.Transform3D, [1, 0, 0, 0, 1, 0, 0, 0, 1, 2, 3, 4]))),
            (XscnValueType.Unknown, new XscnScalar(new GodotArray([new GodotInt(1), new GodotString("a")], null))),
        ];

        foreach ((XscnValueType type, XscnValue value) in cases)
        {
            Assert.Equal(value, XscnValueText.Read(Text(value, type), type));
        }
    }

    [Fact]
    public void AnIntOnTextOfAnUnknownClassNeedsXPropAndReadsBack()
    {
        XscnValueType type = Names.Resolve(null, Names.AttributeName(null, "text")!).Type;

        XscnNeedsProp prop = Assert.IsType<XscnNeedsProp>(XscnValueText.Write(new XscnScalar(new GodotInt(5)), type));

        Assert.Equal(new XscnScalar(new GodotInt(5)), XscnValueText.Read(prop.GodotText, XscnValueType.Unknown));
    }

    [Fact]
    public void AReferenceOnAnUntypedPropertyRoundTrips()
    {
        Assert.Equal("Resource(\"res://a.png\")", Text(new XscnFile("res://a.png"), XscnValueType.Unknown));
        Assert.Equal("{Card}", Text(new XscnKeyRef("Card"), XscnValueType.Unknown));
        Assert.Equal(new XscnFile("res://a.png"), XscnValueText.Read("Resource(\"res://a.png\")", XscnValueType.Unknown));
        Assert.Equal(new XscnKeyRef("Card"), XscnValueText.Read("{Card}", XscnValueType.Unknown));
        Assert.Equal(new XscnScalar(new GodotDictionary([], null, null)), XscnValueText.Read("{}", XscnValueType.Unknown));
    }

    private static void AssertNeedsProp(XscnValueType type, GodotValue value, string godotText)
    {
        XscnNeedsProp prop = Assert.IsType<XscnNeedsProp>(XscnValueText.Write(new XscnScalar(value), type));
        Assert.Equal(godotText, prop.GodotText);
        Assert.Equal(value, GodotValueReader.Read(prop.GodotText));
    }

    private static string Text(XscnValue value, XscnValueType type) => Assert.IsType<XscnAttributeText>(XscnValueText.Write(value, type)).Text;

    private static XscnValueType TypeOf(string className, string attributeName) => Names.Resolve(Real.FindClass(className)!, attributeName).Type;
}
