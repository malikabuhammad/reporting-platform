namespace Reporting.Rendering;

/// <summary>
/// An sRGB colour with straight (non-premultiplied) alpha. A rendering primitive of its own: deliberately NOT the
/// report schema's colour type, because the output contract must not depend on the input contract. Layout maps
/// one to the other, channel by channel.
/// </summary>
public readonly record struct RenderColor(byte R, byte G, byte B, byte A = 255)
{
    public static RenderColor Black { get; } = new(0, 0, 0);

    public bool IsOpaque => A == 255;

    public override string ToString() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";
}
