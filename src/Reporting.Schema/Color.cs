using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reporting.Schema;

/// <summary>
/// An sRGB colour with alpha. Serialized as "#RRGGBB", or "#RRGGBBAA" when not fully opaque
/// (the same channel order as CSS, so web tooling can use the value as is).
/// </summary>
[JsonConverter(typeof(ColorJsonConverter))]
public readonly record struct Color(byte R, byte G, byte B, byte A = 255)
{
    public static Color Black { get; } = new(0, 0, 0);

    public static bool TryParse(string? text, out Color color)
    {
        color = default;
        if (text is null || (text.Length != 7 && text.Length != 9) || text[0] != '#')
        {
            return false;
        }

        if (!uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        color = text.Length == 7
            ? new Color((byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : new Color((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    public override string ToString() =>
        A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";
}

internal sealed class ColorJsonConverter : JsonConverter<Color>
{
    public override Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && Color.TryParse(reader.GetString(), out var color))
        {
            return color;
        }

        throw new JsonException("A colour must be a string in the form \"#RRGGBB\" or \"#RRGGBBAA\".");
    }

    public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
