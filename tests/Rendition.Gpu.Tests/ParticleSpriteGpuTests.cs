using System.Numerics;

namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class ParticleSpriteGpuTests(GpuFixture gpu)
{
    [Fact]
    public void A_textured_particle_draws_the_selected_flipbook_cell()
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var texture = assets.CreateTexture(TextureData.FromPixels(2, 1, TextureKind.Linear, [255, 0, 0, 255, 0, 0, 255, 255]));
        Particle[] particles =
        [
            new Particle { Position = Vector3.Zero, Size = 0.8f, Color = Vector4.One, SpriteIndex = texture.Index + 1,
                SpriteUv = new Vector4(0f, 0f, 0.5f, 1f), SpriteFlags = 1 },
        ];
        var view = gpu.View(DebugView.None);
        view.Off = RenderEffects.All & ~RenderEffects.Particles;
        view.Extras.Particles = particles;
        var red = TestSky.Capture(gpu, view, [], 2, out int width);
        var first = TestPixels.Around(red, width, 0.5f, 0.5f);

        particles[0].SpriteUv.X = 0.5f;
        var blue = TestSky.Capture(gpu, view, [], 2, out width);
        var second = TestPixels.Around(blue, width, 0.5f, 0.5f);

        Assert.True(first.X > first.Z + 100f);
        Assert.True(second.Z > second.X + 100f);
        assets.DestroyTexture(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }
}
