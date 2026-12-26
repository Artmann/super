using System.Numerics;

namespace Rendition;

/// <summary>
/// A grayscale picture a spot light shines through, such as the gaps between leaves or a window's bars: white lets the
/// light through and black stops it. It spans the spot's outer angle, so the light is dark outside the picture. Kept at
/// <see cref="Side"/> pixels square. Lights sharing one instance share its room among the <see cref="MaxPerFrame"/>.
/// </summary>
public sealed class LightCookie
{
    /// <summary>How many pixels a side it is kept at. Must match COOKIE_SIDE in Shaders/light_data.glsl.</summary>
    public const int Side = 128;

    /// <summary>The most different cookies one frame's lights can use. Must match COOKIE_SLOTS there.</summary>
    public const int MaxPerFrame = 16;

    private readonly byte[] _texels = new byte[Side * Side];

    /// <summary>
    /// From a picture of any size, one byte a pixel, row by row from the top. A byte is the share of the light it lets
    /// through, so 128 is about half; a picture painted to be looked at holds gamma-encoded greys, which let more through. A bigger one is averaged down, and one that isn't square
    /// is stretched to it.
    /// </summary>
    public LightCookie(int width, int height, ReadOnlySpan<byte> values)
    {
        if (width < 1 || height < 1 || values.Length != (long)width * height)
        {
            throw new ArgumentException($"A {width}x{height} cookie needs one byte a pixel, not {values.Length}.", nameof(values));
        }

        for (int y = 0; y < Side; y++)
        {
            int top = y * height / Side;
            int bottom = Math.Max((y + 1) * height / Side, top + 1);
            for (int x = 0; x < Side; x++)
            {
                int left = x * width / Side;
                int right = Math.Max((x + 1) * width / Side, left + 1);
                long sum = 0;
                for (int row = top; row < bottom; row++)
                {
                    for (int column = left; column < right; column++)
                    {
                        sum += values[row * width + column];
                    }
                }

                int count = (bottom - top) * (right - left);
                _texels[y * Side + x] = (byte)((sum + count / 2) / count);
            }
        }

        // Quadrants in shadeArea order (+right first, +up first), or strips from -right to +right.
        Quadrants = new Vector4(Mean(64, 0, 64, 64), Mean(64, 64, 64, 64),
            Mean(0, 0, 64, 64), Mean(0, 64, 64, 64));
        Strips = new Vector4(Mean(0, 0, 32, Side), Mean(32, 0, 32, Side),
            Mean(64, 0, 32, Side), Mean(96, 0, 32, Side));
    }

    /// <summary>Mean transmission in the top right, bottom right, top left and bottom left quarters.</summary>
    public Vector4 Quadrants { get; }

    /// <summary>Mean transmission of four equal vertical strips from left to right.</summary>
    public Vector4 Strips { get; }

    private float Mean(int left, int top, int width, int height)
    {
        int sum = 0;
        for (int y = top; y < top + height; y++)
        {
            for (int x = left; x < left + width; x++)
            {
                sum += _texels[y * Side + x];
            }
        }

        return sum / (255f * width * height);
    }

    /// <summary>The kept pixels, <see cref="Side"/> by <see cref="Side"/>, row by row.</summary>
    public ReadOnlySpan<byte> Texels => _texels;
}
