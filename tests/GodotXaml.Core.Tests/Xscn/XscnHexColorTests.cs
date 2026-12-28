using GodotXaml.Core.Conversion;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Tests.Conversion;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

// Colors inside Godot value text: hex in .xscn text where it is exact, never in .tscn text.
public sealed class XscnHexColorTests
{
    private const string Colors = $"""
        <Button {BackHelpers.X} Name="Root">
          <x:Connect Signal="Pressed" Method="M" Binds="[Color(1, 0, 0, 1), 5]" />
          <x:Prop Name="metadata/a list" Value="[Color(0, 1, 0, 1)]" />
          <x:Prop Name="metadata/a lone" Value="Color(0.2, 0.4, 0.6, 1)" />
          <x:Prop Name="metadata/a packed" Value="PackedColorArray(1, 1, 1, 1)" />
          <x:Prop Name="metadata/a soft" Value="[Color(0.5, 0, 0, 1)]" />
        </Button>
        """;

    [Theory]
    [InlineData("Color(0.2, 0.4, 0.6, 1)", "#336699")]
    [InlineData("[Color(1, 0, 0, 1), Color(0, 0, 0, 0)]", "[#ff0000, #00000000]")]
    [InlineData("Array[Color]([Color(1, 0, 0, 1)])", "Array[Color]([#ff0000])")]
    [InlineData("{Color(1, 0, 0, 1): Color(0, 0, 1, 1)}", "{\n#ff0000: #0000ff\n}")]
    [InlineData("Object(Node,\"modulate\":Color(0, 0, 1, 1))", "Object(Node,\"modulate\":#0000ff)\n")]
    [InlineData("[Color(0.5, 0, 0, 1)]", "[Color(0.5, 0, 0, 1)]")]
    [InlineData("PackedColorArray(1, 0, 0, 1)", "PackedColorArray(1, 0, 0, 1)")]
    public void UntypedTextHoldsExactColorsAsHex(string godotText, string expected)
    {
        var value = new XscnScalar(GodotValueReader.Read(godotText));

        string text = Assert.IsType<XscnAttributeText>(XscnValueText.Write(value, XscnValueType.Unknown)).Text;

        Assert.Equal(expected, text);
        Assert.Equal(value, XscnValueText.Read(text, XscnValueType.Unknown));
    }

    [Fact]
    public void ADocumentHoldsHexInItsPropsAndBinds()
    {
        string written = Rewrite(Colors);

        Assert.Contains("Binds=\"[#ff0000, 5]\"", written, StringComparison.Ordinal);
        Assert.Contains("Name=\"metadata/a list\" Value=\"[#00ff00]\"", written, StringComparison.Ordinal);
        Assert.Contains("Name=\"metadata/a lone\" Value=\"#336699\"", written, StringComparison.Ordinal);
        Assert.Contains("Name=\"metadata/a packed\" Value=\"PackedColorArray(1, 1, 1, 1)\"", written, StringComparison.Ordinal);
        Assert.Contains("Name=\"metadata/a soft\" Value=\"[Color(0.5, 0, 0, 1)]\"", written, StringComparison.Ordinal);
        Assert.Equal(written, Rewrite(written));
    }

    [Fact]
    public void GodotsOwnTextOfTheSameDocumentHoldsNoHex()
    {
        string fromFloats = TscnWriter.Write(BackHelpers.Back(Colors));
        string fromHex = TscnWriter.Write(BackHelpers.Back(Rewrite(Colors)));

        Assert.Equal(fromFloats, fromHex);
        Assert.DoesNotContain("#", fromHex, StringComparison.Ordinal);
        Assert.Contains("\"metadata/a lone\" = Color(0.2, 0.4, 0.6, 1)", fromHex, StringComparison.Ordinal);
        Assert.Contains("\"metadata/a list\" = [Color(0, 1, 0, 1)]", fromHex, StringComparison.Ordinal);
        Assert.Contains("binds= [Color(1, 0, 0, 1), 5]", fromHex, StringComparison.Ordinal);
    }

    private static string Rewrite(string text)
    {
        XscnParseResult parsed = XscnParser.Parse(text, XscnDocumentKind.Scene, BackHelpers.TestMetadata);
        Assert.Empty(parsed.Diagnostics);
        return XscnWriter.Write(parsed.Document, BackHelpers.TestMetadata);
    }
}
