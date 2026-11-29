using System.Numerics;

namespace Rendition.Gpu.Tests;

// Each frame in flight binds one group over its buffers. A WebGPU group can't be changed, so when a frame's instance
// buffers grow its group is made again over the new ones.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class FrameGroupGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    [Fact]
    public void A_frame_of_more_draws_than_its_instance_buffers_hold_grows_them_and_draws_like_a_small_one()
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = TestMeshes.Cube();
        var cube = gpu.Renderer.Assets.CreateMesh(vertices, indices);
        try
        {
            gpu.RenderOneFrame(); // Uploads the mesh.
            var centre = Draw(cube, indices.Length, Matrix4x4.CreateTranslation(0f, 0f, 0f));
            var alone = TestPixels.Around(gpu.CaptureOneFrame([centre]), Size, 0.5f, 0.5f);

            // Tiny cubes up in a corner, more of them than any frame's buffers hold, and the one at the centre last, so
            // its copy lands past the end of the old buffers.
            var stores = gpu.Renderer.FrameParts.SceneStores;
            int most = Enumerable.Range(0, FrameRing.Count).Max(slot => stores.Frames[slot].Instances.Capacity);
            var filler = Matrix4x4.CreateScale(0.01f) * Matrix4x4.CreateTranslation(-0.9f, 0.9f, -1f);
            DrawItem[] draws = [.. Enumerable.Repeat(Draw(cube, indices.Length, filler), most), centre];

            // Every slot grows, one frame each, and each of them draws the centre cube as the small frame did.
            for (int slot = 0; slot < FrameRing.Count; slot++)
            {
                var crowded = TestPixels.Around(gpu.CaptureOneFrame(draws), Size, 0.5f, 0.5f);
                TestPixels.AssertNear(alone, crowded, 2f, $"the centre cube in crowded frame {slot}");
            }

            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(cube);
        }
    }

    private DrawItem Draw(MeshHandle mesh, int indexCount, Matrix4x4 transform) => new()
    {
        Mesh = mesh,
        IndexCount = (uint)indexCount,
        Material = gpu.Matte,
        Transform = transform,
    };
}
