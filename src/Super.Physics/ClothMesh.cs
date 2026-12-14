using System.Numerics;
using Rendition;

namespace Super.Physics;

/// <summary>
/// One sheet's triangles for drawing: where its points are this frame, and the vertices and indices made from them,
/// the front side first, then the back, then the rim joining them round the edge when the look gives the sheet a
/// thickness. A rope along its edges is a second mesh. The arrays are made once, so writing every frame allocates
/// nothing.
/// </summary>
internal sealed class ClothMesh : IDisposable
{
    private readonly int _columns;
    private readonly int _rows;
    private readonly Vector3[] _points;
    private readonly Vector3[] _normals;
    private readonly int[] _rim;
    private readonly Vertex[] _vertices;
    private readonly uint[] _indices;
    private readonly int _frontIndices;

    public ClothMesh(Cloth cloth, ClothLook look, DynamicMesh dynamic, ClothRopeMesh? rope)
    {
        Cloth = cloth;
        Look = look;
        Dynamic = dynamic;
        Rope = rope;
        _columns = cloth.Columns;
        _rows = cloth.Rows;
        int count = (_columns + 1) * (_rows + 1);
        _points = new Vector3[count];
        _normals = new Vector3[count];
        _rim = look.Thickness > 0f ? ClothMeshLayout.Perimeter(_columns, _rows) : [];
        _vertices = new Vertex[(count * 2) + (_rim.Length * 2)];
        _frontIndices = _columns * _rows * 6;
        _indices = ClothMeshLayout.Indices(_columns, _rows, _rim.Length);
    }

    /// <summary>The cloth the mesh was made for.</summary>
    public Cloth Cloth { get; }

    /// <summary>The look the mesh was made for.</summary>
    public ClothLook Look { get; }

    /// <summary>The mesh the renderer draws.</summary>
    public DynamicMesh Dynamic { get; }

    /// <summary>The rope along the sheet's edges, or none.</summary>
    public ClothRopeMesh? Rope { get; }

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

    /// <summary>Works out the vertices from the points and writes them to the mesh, and the rope's.</summary>
    public void Write()
    {
        Normals();
        int across = _columns + 1;
        int count = _points.Length;
        float half = Look.Thickness / 2f;
        for (int r = 0; r <= _rows; r++)
        {
            for (int c = 0; c <= _columns; c++)
            {
                int i = (r * across) + c;
                var normal = _normals[i];
                var along = Along(i, c);
                var tangent = Vector3.Normalize(along - (normal * Vector3.Dot(along, normal)) + (Vector3.UnitX * 1e-6f));
                var uv = new Vector2((float)c / _columns, (float)r / _rows);
                _vertices[i] = new Vertex(_points[i] + (normal * half), normal, new Vector4(tangent, 1f), uv);
                _vertices[count + i] = new Vertex(_points[i] - (normal * half), -normal, new Vector4(tangent, -1f), uv);
            }
        }

        WriteRim(count * 2);
        Dynamic.Write(_vertices, _indices);
        Rope?.Write(_points, _normals);
    }

    public void Dispose()
    {
        Dynamic.Dispose();
        Rope?.Dynamic.Dispose();
    }

    /// <summary>
    /// The rim's vertices from <paramref name="start"/>: each point round the edge twice, on the front and the back,
    /// facing out of the sheet, with the texture a quarter of a cell inside the edge it's on. Right on the edge, a
    /// texture that repeats would blend in the opposite edge, and the rim of a torn bottom would show the top's colour.
    /// </summary>
    private void WriteRim(int start)
    {
        int count = _points.Length;
        var inset = new Vector2(0.25f / _columns, 0.25f / _rows);
        for (int k = 0; k < _rim.Length; k++)
        {
            int i = _rim[k];
            var normal = _normals[i];
            var along = _points[_rim[(k + 1) % _rim.Length]] - _points[_rim[(k + _rim.Length - 1) % _rim.Length]];
            var outward = Vector3.Cross(normal, along);
            outward = outward.LengthSquared() > 1e-20f ? Vector3.Normalize(outward) : normal;
            var tangent = Vector3.Normalize(along + (Vector3.UnitX * 1e-6f));
            var uv = Vector2.Clamp(_vertices[i].Uv, inset, Vector2.One - inset);
            _vertices[start + k] = new Vertex(_vertices[i].Position, outward, new Vector4(tangent, 1f), uv);
            _vertices[start + _rim.Length + k] = new Vertex(_vertices[count + i].Position, outward, new Vector4(tangent, 1f), uv);
        }
    }

    /// <summary>The direction along a row at point <paramref name="i"/>, toward the right edge.</summary>
    private Vector3 Along(int i, int column) => column < _columns ? _points[i + 1] - _points[i] : _points[i] - _points[i - 1];

    /// <summary>Each point's normal, the sum of the facings of the triangles around it, weighted by their size.</summary>
    private void Normals()
    {
        Array.Clear(_normals);
        for (int f = 0; f < _frontIndices; f += 3)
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
}
