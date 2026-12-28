using System.Globalization;
using System.Text;

namespace GodotXaml.Core.Values;

/// <summary>A color's hex text, <c>#rrggbb</c> or <c>#rrggbbaa</c>, for the colors it holds exactly.</summary>
internal static class GodotColorHex
{
    // color.cpp:341-359: the hex digits per component for each length Color::html takes.
    private static readonly Dictionary<int, int> DigitWidths = new()
    {
        [3] = 1,
        [4] = 1,
        [6] = 2,
        [8] = 2,
    };

    /// <summary>The hex text of a color whose four floats are exactly what the text reads back to.</summary>
    /// <param name="color">The value.</param>
    /// <returns><c>#rrggbb</c> for an opaque color, else <c>#rrggbbaa</c>, in lower case; null for any other value.</returns>
    public static string? Write(GodotReal color)
    {
        if (color.Kind != GodotRealKind.Color)
        {
            return null;
        }

        var text = new StringBuilder("#", 9);
        foreach (float component in color.Components)
        {
            if (Channel(component) is not { } channel)
            {
                return null;
            }

            text.Append(channel.ToString("x2", CultureInfo.InvariantCulture));
        }

        return color.Components[3] == 1f ? text.ToString(0, 7) : text.ToString();
    }

    /// <summary>The color hex digits give, as Color::html reads them (color.cpp:331-370).</summary>
    /// <param name="digits">The text after the <c>#</c>.</param>
    /// <returns>The color, or null when the text is not 3, 4, 6 or 8 ASCII hex digits.</returns>
    public static GodotReal? Read(string digits)
    {
        if (!DigitWidths.TryGetValue(digits.Length, out int width) || !digits.All(char.IsAsciiHexDigit))
        {
            return null;
        }

        float scale = width == 1 ? 15f : 255f;
        float[] components = [1f, 1f, 1f, 1f];
        for (int i = 0; i < digits.Length / width; i++)
        {
            components[i] = Convert.ToInt32(digits.Substring(i * width, width), 16) / scale;
        }

        return new GodotReal(GodotRealKind.Color, [.. components]);
    }

    // The 0 to 255 step a component is exactly, divided in float as Color::html does; null for a component between steps,
    // outside 0 to 1, or not a number.
    private static int? Channel(float component)
    {
        float step = MathF.Round(component * 255f, MidpointRounding.AwayFromZero);
        return step >= 0f && step <= 255f && step / 255f == component ? (int)step : null;
    }
}
