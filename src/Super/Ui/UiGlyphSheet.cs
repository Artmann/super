using System.Numerics;

namespace Super.Ui;

/// <summary>
/// The one image every character is drawn into: white everywhere, with the shapes in alpha.
/// Characters are packed in rows, left to right. A small solid block in the corner is for
/// drawing plain rectangles.
/// </summary>
internal sealed class UiGlyphSheet
{
    /// <summary>The image's width and height at first. It doubles when a character doesn't fit.</summary>
    public const int StartSize = 1024;

    /// <summary>The most it grows to, which every GPU can hold. Characters that don't fit then are measured but not drawn.</summary>
    public const int MaxSize = 4096;

    private const int Padding = 1;

    // Big enough that SolidUv is inside it at every size.
    private const int SolidBlock = 16;

    private int _shelfX = SolidBlock + Padding;
    private int _shelfY;
    private int _shelfHeight = SolidBlock;

    private readonly Action<float>? _grew;

    /// <param name="grew">Called when the image grew, with its old size as a share of the new one. What was drawn from it has to scale its places by that.</param>
    public UiGlyphSheet(Action<float>? grew = null)
    {
        _grew = grew;
        for (int y = 0; y < SolidBlock; y++)
        {
            for (int x = 0; x < SolidBlock; x++)
            {
                SetPixel(x, y, 255);
            }
        }

        Version = 1;
    }

    /// <summary>A spot that's solid at every size of the image, for drawing plain rectangles.</summary>
    public static Vector2 SolidUv { get; } = new Vector2(SolidBlock / 2f) / MaxSize;

    /// <summary>The image's width and height now.</summary>
    public int Size { get; private set; } = StartSize;

    /// <summary>Goes up whenever <see cref="Pixels"/> changes.</summary>
    public int Version { get; private set; }

    public byte[] Pixels { get; private set; } = new byte[StartSize * StartSize * 4];

    /// <summary>Finds room on the current row, starts a new row when it's full, and grows the image when there's no room for one.</summary>
    public bool TryReserve(int width, int height, out int x, out int y)
    {
        // Checked first, so a character too big for any size doesn't grow the image for nothing.
        if (width + Padding > MaxSize || height > MaxSize)
        {
            (x, y) = (0, 0);
            return false;
        }

        while (true)
        {
            bool newRow = _shelfX + width + Padding > Size;
            (x, y) = newRow ? (0, _shelfY + _shelfHeight + Padding) : (_shelfX, _shelfY);
            if (x + width + Padding <= Size && y + height <= Size)
            {
                _shelfX = x + width + Padding;
                _shelfY = y;
                _shelfHeight = newRow ? height : Math.Max(_shelfHeight, height);
                return true;
            }

            if (Size == MaxSize)
            {
                return false;
            }

            Grow();
        }
    }

    /// <summary>Copies a character's coverage, one byte a pixel, into the room reserved at x and y.</summary>
    public void Write(int x, int y, int width, byte[] coverage)
    {
        int height = coverage.Length / width;
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
            {
                SetPixel(x + column, y + row, coverage[row * width + column]);
            }
        }

        Version++;
    }

    // Doubles the image. Everything in it keeps its place in pixels.
    private void Grow()
    {
        int before = Size;
        byte[] old = Pixels;
        Size *= 2;
        Pixels = new byte[Size * Size * 4];
        for (int y = 0; y < before; y++)
        {
            old.AsSpan(y * before * 4, before * 4).CopyTo(Pixels.AsSpan(y * Size * 4));
        }

        Version++;
        _grew?.Invoke((float)before / Size);
    }

    private void SetPixel(int x, int y, byte alpha)
    {
        int index = (y * Size + x) * 4;
        Pixels[index] = 255;
        Pixels[index + 1] = 255;
        Pixels[index + 2] = 255;
        Pixels[index + 3] = alpha;
    }
}
