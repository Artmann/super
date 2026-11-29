using System.Numerics;

namespace Rendition.Gpu.Tests;

// Materials reach the shaders through the GPU layer's buffer writes, which land before the next frame runs.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class MaterialUpdateGpuTests(GpuFixture gpu)
{
    private const RenderEffects Steady = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.EnvironmentLight);

    [Fact]
    public void A_material_updated_between_frames_draws_with_its_new_colour_in_the_next_frame()
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = TestMeshes.Quad();
        var red = new Material { BaseColor = new Vector4(0.8f, 0.1f, 0.1f, 1f), Roughness = 0.8f };
        var material = gpu.Renderer.Assets.CreateMaterial(red);
        var quad = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, material);
        try
        {
            DrawItem[] scene = [quad with { Transform = Matrix4x4.CreateScale(8f) }];

            var before = Middle(Capture(scene));
            Assert.True(before.R > before.G + 40, $"The wall reads {before} before the change, which isn't red.");

            gpu.Renderer.Assets.UpdateMaterial(material, red with { BaseColor = new Vector4(0.1f, 0.8f, 0.1f, 1f) });
            var after = Middle(Capture(scene));
            Assert.True(after.G > after.R + 40, $"The wall reads {after} after the change, which isn't green.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
            gpu.Renderer.Assets.DestroyMaterial(material);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private byte[] Capture(DrawItem[] draws)
    {
        var view = gpu.View(DebugView.None);
        view.Off = Steady;
        view.Environment.Intensity = 1f;
        return gpu.Renderer.Capture(view, draws, out _, out _);
    }

    private (byte R, byte G, byte B) Middle(byte[] pixels)
    {
        var view = gpu.View(DebugView.None);
        int at = (view.Height / 2 * view.Width + view.Width / 2) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }
}
