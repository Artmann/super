using System.Numerics;

namespace Super.Ui;

/// <summary>A wrapped edit's caret and selection geometry, in the same units as its frame.</summary>
internal sealed class UiTextLayout
{
    private readonly UiLineBreaker _lines = new();
    private readonly string _text;
    private readonly UiFontFace _face;
    private readonly TextLook _style;
    private readonly float _scale;

    public UiTextLayout(GlyphAtlas atlas, string text, in TextLook style, float width)
    {
        _text = text;
        _face = atlas.FaceFor(style);
        _style = style;
        _scale = atlas.Scale;
        _lines.Wrap(text, _face, style, width * _scale);
    }

    public int Count => _lines.Lines.Count;
    public float LineHeight => _face.LineHeight / _scale;

    public int Row(int index)
    {
        for (int row = 1; row < Count; row++)
        {
            if (index < _lines.Lines[row].Start)
            {
                return row - 1;
            }
        }

        return Count - 1;
    }

    public float X(int row, int index)
    {
        var line = _lines.Lines[row];
        float width = 0f;
        char previous = '\0';
        for (int i = line.Start; i < Math.Min(line.End, index); i++)
        {
            width += _face.Advance(_style, previous, _text[i]);
            previous = _text[i];
        }

        return width / _scale;
    }

    public int Index(Vector2 position) => Index(RowAt(position.Y), position.X);

    public int Move(int index, int direction)
    {
        int row = Row(index);
        int next = Math.Clamp(row + direction, 0, Count - 1);
        return row == next ? index : Index(next, X(row, index));
    }

    public int Edge(int row, bool end) => end ? _lines.Lines[row].End : _lines.Lines[row].Start;

    private int RowAt(float y) => Math.Clamp((int)MathF.Floor(y / LineHeight), 0, Count - 1);

    private int Index(int row, float x)
    {
        var line = _lines.Lines[row];
        float width = 0f;
        char previous = '\0';
        for (int i = line.Start; i < line.End; i++)
        {
            float advance = _face.Advance(_style, previous, _text[i]);
            if (x * _scale < width + advance * 0.5f)
            {
                return i;
            }

            width += advance;
            previous = _text[i];
        }

        return line.End;
    }
}
