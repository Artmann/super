using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition.Gpu.Tests;

/// <summary>What <c>test_mesh.vert</c> reads: a position per vertex, and an offset and a colour per instance.</summary>
internal static class TestMesh
{
    public static VertexLayout[] Vertices =>
    [
        new VertexLayout(12, PerInstance: false, [new VertexAttribute(0, VertexFormat.Float32x3, 0)]),
        new VertexLayout(12, PerInstance: true,
            [new VertexAttribute(1, VertexFormat.Float32x2, 0), new VertexAttribute(2, VertexFormat.Unorm8x4, 8)]),
    ];

    /// <summary>An instance's offset in clip space, and its colour packed as Unorm8x4, red in the lowest byte.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct Instance(Vector2 offset, byte[] color)
    {
        public readonly Vector2 Offset = offset;
        public readonly uint Color = (uint)(color[0] | color[1] << 8 | color[2] << 16 | color[3] << 24);
    }
}
