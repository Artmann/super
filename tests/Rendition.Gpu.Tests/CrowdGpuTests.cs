using System.Numerics;

namespace Rendition.Gpu.Tests;

[Collection(GpuAloneCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class CrowdGpuTests
{
    [Fact]
    public void Two_copies_of_one_mesh_follow_different_bone_palettes_in_one_draw()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (vertices, indices) = TestMeshes.Cube();
        foreach (ref var vertex in vertices.AsSpan())
        {
            vertex.SetSkin([(0, 1f)]);
        }

        var red = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.1f, 0.1f, 1f), Roughness = 0.8f });
        var cube = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, red);
        var view = gpu.View(DebugView.None);
        view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.EnvironmentLight);
        view.Environment.Intensity = 1f;
        view.Bones = new Matrix4x4[]
        {
            Matrix4x4.CreateScale(0.4f) * Matrix4x4.CreateTranslation(-0.7f, 0, 0),
            Matrix4x4.CreateScale(0.4f) * Matrix4x4.CreateTranslation(0.7f, 0, 0),
        };
        gpu.Renderer.Settings.MeasureGpu = true;
        DrawItem[] draws = [cube with { Bones = new BoneRange(0, 1) }, cube with { Bones = new BoneRange(1, 1) }];
        var pixels = gpu.Renderer.Capture(view, draws, out _, out _);
        var left = gpu.Pixel(pixels, 0.22f, 0.5f);
        var right = gpu.Pixel(pixels, 0.78f, 0.5f);
        Assert.True(left.R > left.G + 40, $"Left pose gave {left}.");
        Assert.True(right.R > right.G + 40, $"Right pose gave {right}.");
        Assert.Equal(1, gpu.Renderer.Stats.DrawCalls);
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }
}
