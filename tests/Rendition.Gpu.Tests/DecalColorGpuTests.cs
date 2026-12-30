using System.Numerics;

namespace Rendition.Gpu.Tests;

// Decals that lay only their colour draw through a pipeline of their own, which reads the normals in place of a copy.
// One decal more that changes the normals, off to the side of the picture, puts the frame back on the whole pipeline.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class DecalColorGpuTests(GpuFixture gpu)
{
    [Fact]
    public void Decals_of_colour_alone_look_the_same_as_when_drawn_with_ones_that_change_the_normals()
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var red = assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.05f, 0.05f, 0.7f) });
        var (vertices, indices) = TestMeshes.Cube();
        var cube = assets.CreateDrawItem(vertices, indices, gpu.Matte) with { Transform = Matrix4x4.CreateRotationY(0.6f) };

        // Turned to lie across two of the cube's faces, so the angle fade, which reads the normals, shows.
        var colour = new DecalDraw(
            Matrix4x4.CreateScale(0.9f, 1.5f, 0.9f) * Matrix4x4.CreateRotationX(1.2f), red, new DecalBlend(1f, 0f, 0f, 0.3f));
        var aside = new DecalDraw(Matrix4x4.CreateTranslation(500f, 0f, 0f), red, new DecalBlend());

        var plain = Capture(cube);
        var alone = Capture(cube, colour);
        var together = Capture(cube, colour, aside);

        Assert.NotEqual(plain, alone);
        Assert.Equal(together, alone);
        Assert.Equal(errors, gpu.ValidationErrors);
        assets.DestroyMesh(cube.Mesh);
        assets.DestroyMaterial(red);
    }

    private byte[] Capture(DrawItem cube, params DecalDraw[] decals)
    {
        var view = gpu.View(DebugView.None);
        view.Lights = new[] { new DirectionalLight { Direction = Vector3.Normalize(new Vector3(0.3f, 0.5f, 0.8f)), Radiance = new Vector3(3f) } };
        view.Off = RenderEffects.All & ~(RenderEffects.Decals | RenderEffects.Materials);
        view.Extras.Decals = decals;
        return TestSky.Capture(gpu, view, [cube], 1, out _);
    }
}
