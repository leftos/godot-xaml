using GodotXaml.Core.Values;

namespace GodotXaml.Core.Tests.Values;

public sealed class ColorHexTests
{
    public static TheoryData<float[], string> ExactColors =>
        new()
        {
            { [0.2f, 0.4f, 0.6f, 1f], "#336699" },
            { [0f, 0f, 0f, 1f], "#000000" },
            { [-0f, 0f, 0f, 1f], "#000000" },
            { [1f, 1f, 1f, 1f], "#ffffff" },
            { [1f, 0f, 0f, 0f], "#ff000000" },
            { [1f, 128 / 255f, 0f, 128 / 255f], "#ff800080" },
            { [14 / 255f, 21 / 255f, 28 / 255f, 235 / 255f], "#0e151ceb" },
        };

    public static TheoryData<float[]> InexactColors =>
        new(
            [0.5f, 0f, 0f, 1f],
            [0f, 0.352941f, 0f, 1f],
            [0f, 0f, 0f, 0.92f],
            [-0.1f, 0f, 0f, 1f],
            [0f, 0f, 1.5f, 1f],
            [float.NaN, 0f, 0f, 1f],
            [0f, float.PositiveInfinity, 0f, 1f],
            [0f, 0f, float.NegativeInfinity, 1f]
        );

    [Theory]
    [MemberData(nameof(ExactColors))]
    public void WritesAColorItsHexReadsBackAsExactly(float[] components, string expected)
    {
        GodotReal color = Color(components);

        Assert.Equal(expected, GodotColorHex.Write(color));
        Assert.Equal(color, GodotColorHex.Read(expected[1..]));
    }

    [Theory]
    [MemberData(nameof(InexactColors))]
    public void WritesNoHexForAColorItWouldMove(float[] components) => Assert.Null(GodotColorHex.Write(Color(components)));

    [Fact]
    public void WritesNoHexForAnotherKindOfFourComponents() =>
        Assert.Null(GodotColorHex.Write(new GodotReal(GodotRealKind.Vector4, [1f, 1f, 1f, 1f])));

    [Fact]
    public void EveryChannelValueRoundTripsBitExactly()
    {
        for (int k = 0; k <= 255; k++)
        {
            float channel = k / 255f;
            string? hex = GodotColorHex.Write(Color([channel, channel, channel, channel]));

            Assert.NotNull(hex);
            GodotReal? read = GodotColorHex.Read(hex[1..]);
            Assert.NotNull(read);
            Assert.All(read.Components, c => Assert.Equal(BitConverter.SingleToInt32Bits(channel), BitConverter.SingleToInt32Bits(c)));
        }
    }

    // color.cpp:341-359: 3, 4, 6 or 8 digits, a short form's digit over 15 and a long form's pair over 255.
    [Theory]
    [InlineData("F80", 1f, 8 / 15f, 0f, 1f)]
    [InlineData("f808", 1f, 8 / 15f, 0f, 8 / 15f)]
    [InlineData("ff80", 1f, 1f, 8 / 15f, 0f)]
    [InlineData("FF8000", 1f, 128 / 255f, 0f, 1f)]
    [InlineData("ff800080", 1f, 128 / 255f, 0f, 128 / 255f)]
    public void ReadsEachLengthGodotTakes(string digits, float r, float g, float b, float a) =>
        Assert.Equal(Color([r, g, b, a]), GodotColorHex.Read(digits));

    [Theory]
    [InlineData("")]
    [InlineData("ff")]
    [InlineData("ff800")]
    [InlineData("ff80000")]
    [InlineData("ff80000000")]
    [InlineData("gg0000")]
    [InlineData("+f0000")]
    [InlineData(" f8000")]
    [InlineData("\uff11\uff11\uff11")]
    public void ReadsNothingElse(string digits) => Assert.Null(GodotColorHex.Read(digits));

    private static GodotReal Color(float[] components) => new(GodotRealKind.Color, [.. components]);
}
