using System.Numerics;
using Rendition;

namespace Super.Physics;

/// <summary>
/// One sheet's triangles for drawing: where its points are this frame, and the vertices and indices made from them,
/// the front side first and then the back. The arrays are made once, so writing every frame allocates nothing.
/// </summary>
internal sealed class ClothMesh
{
    private readonly int _columns;
    private readonly int _rows;
    private readonly Vector3[] _points;
    private readonly Vector3[] _normals;
    private readonly Vertex[] _vertices;
    private readonly uint[] _indices;

    public ClothMesh(Cloth cloth, DynamicMesh dynamic)
    {
        Cloth = cloth;
        Dynamic = dynamic;
        _columns = cloth.Columns;
        _rows = cloth.Rows;
        int count = (_columns + 1) * (_rows + 1);
        _points = new Vector3[count];
        _normals = new Vector3[count];
        _vertices = new Vertex[count * 2];
        _indices = Indices(_columns, _rows, (uint)count);
    }

    /// <summary>The cloth the mesh was made for.</summary>
    public Cloth Cloth { get; }

    /// <summary>The mesh the renderer draws.</summary>
    public DynamicMesh Dynamic { get; }

    /// <summary>Takes the points <paramref name="blend"/> of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public void Blend(ReadOnlySpan<Vector3> from, ReadOnlySpan<Vector3> to, float blend)
    {
        for (int i = 0; i < _points.Length; i++)
        {
            _points[i] = Vector3.Lerp(from[i], to[i], blend);
        }
    }

    /// <summary>Takes the points where the sheet is at rest on an entity placed by <paramref name="world"/>.</summary>
    public void Rest(Matrix4x4 world)
    {
        int across = _columns + 1;
        for (int r = 0; r <= _rows; r++)
        {
            for (int c = 0; c <= _columns; c++)
            {
                _points[(r * across) + c] = Vector3.Transform(ClothGrid.Rest(Cloth, c, r), world);
            }
        }
    }

    /// <summary>Works out the vertices from the points and writes them to the mesh.</summary>
    public void Write()
    {
        Normals();
        int across = _columns + 1;
        int count = _points.Length;
        for (int r = 0; r <= _rows; r++)
        {
            for (int c = 0; c <= _columns; c++)
            {
                int i = (r * across) + c;
                var normal = _normals[i];
                var along = Along(i, c);
                var tangent = Vector3.Normalize(along - (normal * Vector3.Dot(along, normal)) + (Vector3.UnitX * 1e-6f));
                var uv = new Vector2((float)c / _columns, (float)r / _rows);
                _vertices[i] = new Vertex(_points[i], normal, new Vector4(tangent, 1f), uv);
                _vertices[count + i] = new Vertex(_points[i], -normal, new Vector4(tangent, -1f), uv);
            }
        }

        Dynamic.Write(_vertices, _indices);
    }

    /// <summary>The direction along a row at point <paramref name="i"/>, toward the right edge.</summary>
    private Vector3 Along(int i, int column) => column < _columns ? _points[i + 1] - _points[i] : _points[i] - _points[i - 1];

    /// <summary>Each point's normal, the sum of the facings of the triangles around it, weighted by their size.</summary>
    private void Normals()
    {
        Array.Clear(_normals);
        for (int f = 0; f < _indices.Length / 2; f += 3)
        {
            uint a = _indices[f];
            uint b = _indices[f + 1];
            uint c = _indices[f + 2];
            var facing = Vector3.Cross(_points[b] - _points[a], _points[c] - _points[a]);
            _normals[a] += facing;
            _normals[b] += facing;
            _normals[c] += facing;
        }

        for (int i = 0; i < _normals.Length; i++)
        {
            float length = _normals[i].Length();
            _normals[i] = length > 1e-12f ? _normals[i] / length : Vector3.UnitZ;
        }
    }

    /// <summary>Two triangles a cell facing +Z at rest, then the same wound the other way over the back vertices.</summary>
    private static uint[] Indices(int columns, int rows, uint back)
    {
        var faces = ClothGrid.Faces(columns, rows);
        var indices = new uint[faces.Length * 6];
        int half = faces.Length * 3;
        for (int f = 0; f < faces.Length; f++)
        {
            var face = faces[f];
            indices[(f * 3) + 0] = face.Vertex1;
            indices[(f * 3) + 1] = face.Vertex2;
            indices[(f * 3) + 2] = face.Vertex3;
            indices[half + (f * 3) + 0] = back + face.Vertex1;
            indices[half + (f * 3) + 1] = back + face.Vertex3;
            indices[half + (f * 3) + 2] = back + face.Vertex2;
        }

        return indices;
    }
}
