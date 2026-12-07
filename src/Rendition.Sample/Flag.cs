using System.Numerics;
using Rendition;

/// <summary>A cloth standing in the XY plane, cut into enough squares to bend: its uv's x runs from the pole out.</summary>
internal static class Flag
{
    private const int Columns = 32;
    private const int Rows = 16;
    private const float Width = 2f;
    private const float Height = 1f;

    public static (Vertex[] Vertices, uint[] Indices) Mesh()
    {
        var vertices = new List<Vertex>();
        var indices = new List<uint>();
        for (int row = 0; row <= Rows; row++)
        {
            for (int column = 0; column <= Columns; column++)
            {
                var uv = new Vector2((float)column / Columns, (float)row / Rows);
                vertices.Add(new Vertex(new Vector3((uv.X - 0.5f) * Width, (uv.Y - 0.5f) * Height, 0f),
                    Vector3.UnitZ, new Vector4(1f, 0f, 0f, 1f), uv));
            }
        }

        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                uint corner = (uint)(row * (Columns + 1) + column);
                uint above = corner + Columns + 1;
                indices.AddRange([corner, corner + 1, above + 1, corner, above + 1, above]);
            }
        }

        return ([.. vertices], [.. indices]);
    }
}
