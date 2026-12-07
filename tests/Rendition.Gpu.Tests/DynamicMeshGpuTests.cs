using System.Numerics;

namespace Rendition.Gpu.Tests;

// A dynamic draw's writes go through the GPU layer's buffer writes, which land before the next frame draws.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class DynamicMeshGpuTests(GpuFixture gpu)
{
    private const RenderEffects Steady = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.EnvironmentLight);

    [Fact]
    public void A_dynamic_draw_shows_nothing_until_written_then_each_write_and_grows_past_its_room()
    {
        int errors = gpu.ValidationErrors;
        var (quad, quadIndices) = TestMeshes.Quad();
        var material = gpu.Renderer.Assets.CreateMaterial(
            new Material { BaseColor = new Vector4(0.8f, 0.1f, 0.1f, 1f), Roughness = 0.8f });
        var draw = gpu.Renderer.Assets.CreateDynamicDrawItem(material, quad.Length, quadIndices.Length);
        try
        {
            Assert.False(IsRed(Middle(Capture(draw))), "The draw shows something before its first write.");

            gpu.Renderer.Assets.WriteDynamicDrawItem(ref draw, quad, quadIndices);
            Assert.True(IsRed(Middle(Capture(draw))), "The quad written first doesn't cover the middle.");

            // The same quad moved well off to the side, written into the same buffers.
            var moved = quad.Select(v => v with { Position = v.Position + new Vector3(3f, 0f, 0f) }).ToArray();
            gpu.Renderer.Assets.WriteDynamicDrawItem(ref draw, moved, quadIndices);
            Assert.False(IsRed(Middle(Capture(draw))), "The middle is still red after the quad was written somewhere else.");

            // Both quads, twice what it was made with room for, so it moves to bigger buffers; written into the old ones
            // it would run past their end.
            Vertex[] both = [.. quad, .. moved];
            uint[] bothIndices = [.. quadIndices, .. quadIndices.Select(i => i + (uint)quad.Length)];
            gpu.Renderer.Assets.WriteDynamicDrawItem(ref draw, both, bothIndices);
            Assert.Equal((uint)bothIndices.Length, draw.IndexCount);
            Assert.Equal(4, draw.Revision);
            Assert.True(IsRed(Middle(Capture(draw))), "The two quads written past the draw's room don't cover the middle.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(draw.Mesh);
            gpu.Renderer.Assets.DestroyMaterial(material);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_draw_not_made_dynamic_cannot_be_written()
    {
        var (vertices, indices) = TestMeshes.Quad();
        var material = gpu.Renderer.Assets.CreateMaterial(new Material());
        var draw = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, material);
        try
        {
            var problem = Assert.Throws<ArgumentException>(() => gpu.Renderer.Assets.WriteDynamicDrawItem(ref draw, vertices, indices));

            Assert.StartsWith("Only a draw made by CreateDynamicDrawItem can be written.", problem.Message);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(draw.Mesh);
            gpu.Renderer.Assets.DestroyMaterial(material);
        }
    }

    [Fact]
    public void A_write_with_indices_that_are_not_triangles_of_its_vertices_is_explained()
    {
        var (vertices, indices) = TestMeshes.Quad();
        var material = gpu.Renderer.Assets.CreateMaterial(new Material());
        var draw = gpu.Renderer.Assets.CreateDynamicDrawItem(material, vertices.Length, indices.Length);
        try
        {
            var partial = Assert.Throws<ArgumentException>(() => gpu.Renderer.Assets.WriteDynamicDrawItem(ref draw, vertices, [0, 1]));
            var past = Assert.Throws<ArgumentException>(() => gpu.Renderer.Assets.WriteDynamicDrawItem(ref draw, vertices, [0, 1, 4]));

            Assert.StartsWith("A mesh's indices are whole triangles, three each, not 2.", partial.Message);
            Assert.StartsWith("Index 4 is past the last of the 4 vertices.", past.Message);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(draw.Mesh);
            gpu.Renderer.Assets.DestroyMaterial(material);
        }
    }

    [Fact]
    public void A_revision_that_wraps_skips_zero_and_an_empty_write_to_a_draw_with_channels_is_taken()
    {
        var (vertices, indices) = TestMeshes.Quad();
        var material = gpu.Renderer.Assets.CreateMaterial(new Material());
        var draw = gpu.Renderer.Assets.CreateDynamicDrawItem(material, vertices.Length, indices.Length, channels: true);
        try
        {
            draw.Revision = int.MaxValue;
            gpu.Renderer.Assets.WriteDynamicDrawItem(ref draw, [], []);

            Assert.Equal(1, draw.Revision);
            Assert.Equal(0u, draw.IndexCount);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(draw.Mesh);
            gpu.Renderer.Assets.DestroyMaterial(material);
        }
    }

    private static bool IsRed((byte R, byte G, byte B) pixel) => pixel.R > pixel.G + 40;

    private byte[] Capture(DrawItem draw)
    {
        var view = gpu.View(DebugView.None);
        view.Off = Steady;
        view.Environment.Intensity = 1f;
        return gpu.Renderer.Capture(view, [draw with { Transform = Matrix4x4.CreateScale(8f) }], out _, out _);
    }

    private (byte R, byte G, byte B) Middle(byte[] pixels)
    {
        var view = gpu.View(DebugView.None);
        int at = (view.Height / 2 * view.Width + view.Width / 2) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }
}
