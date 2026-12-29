using System.Numerics;
using static Rendition.Gpu.Tests.TestPixels;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

// Fog scattering blurs what's seen through the fog. A dark wall 20 metres off has a lamp in its middle, so with
// scattering the wall beside the lamp brightens and the lamp dims, while a card close to the camera stays as it was.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class FogScatteringGpuTests(GpuFixture gpu, ITestOutputHelper output)
{
    private const int Size = 256;

    // Two captures of the same frame differ by a step or two at most.
    private const float SameTolerance = 2f;

    // At 20 metres this fog turns aside 1 - e^-1, or 63%, of the light. At 1 metre it is 5%.
    private const float Density = 0.05f;

    [Fact]
    public void Scattering_spreads_a_far_lamp_into_the_fog_round_it()
    {
        WithScene(scene =>
        {
            var sharp = Render(scene.Lamp, scattering: 0f);
            var soft = Render(scene.Lamp, scattering: 1f);
            var (lampSharp, lampSoft) = (Mean(sharp, Size, 128, 128, 4), Mean(soft, Size, 128, 128, 4));
            var (besideSharp, besideSoft) = (Mean(sharp, Size, 160, 128, 4), Mean(soft, Size, 160, 128, 4));
            output.WriteLine($"Lamp {Show(lampSharp)} to {Show(lampSoft)}, beside it {Show(besideSharp)} to {Show(besideSoft)}.");

            Assert.True(
                Brightness(besideSoft) > Brightness(besideSharp) + 10f,
                $"Scattering took the wall beside the lamp from {Show(besideSharp)} to {Show(besideSoft)}, so the lamp doesn't glow.");
            Assert.True(
                Brightness(lampSoft) < Brightness(lampSharp) - 5f,
                $"Scattering took the lamp from {Show(lampSharp)} to {Show(lampSoft)}, so it lost no light to its glow.");
        });
    }

    [Fact]
    public void Scattering_leaves_a_card_close_to_the_camera_as_it_was()
    {
        WithScene(scene =>
        {
            // The card covers the left half of the picture, beside the lamp.
            DrawItem[] draws = [.. scene.Lamp, scene.Card];
            var sharp = Render(draws, scattering: 0f);
            var soft = Render(draws, scattering: 1f);
            var (cardSharp, cardSoft) = (Mean(sharp, Size, 90, 128, 6), Mean(soft, Size, 90, 128, 6));
            var (wallSharp, wallSoft) = (Mean(sharp, Size, 160, 128, 4), Mean(soft, Size, 160, 128, 4));
            output.WriteLine($"Card {Show(cardSharp)} to {Show(cardSoft)}, wall {Show(wallSharp)} to {Show(wallSoft)}.");

            float cardChange = MathF.Abs(Brightness(cardSoft) - Brightness(cardSharp));
            float wallChange = MathF.Abs(Brightness(wallSoft) - Brightness(wallSharp));
            Assert.True(wallChange > 10f, $"The wall behind changed by only {wallChange:F1}, so the check proves nothing.");
            Assert.True(
                cardChange < wallChange * 0.3f,
                $"The close card changed by {cardChange:F1} and the far wall by {wallChange:F1}, so the glow lies over the card.");
        });
    }

    [Fact]
    public void Scattering_keeps_the_brightness_of_an_even_wall()
    {
        WithScene(scene =>
        {
            var sharp = Mean(Render([scene.EvenWall], scattering: 0f), Size, 128, 128, 40);
            var soft = Mean(Render([scene.EvenWall], scattering: 1f), Size, 128, 128, 40);
            output.WriteLine($"Even wall {Show(sharp)} to {Show(soft)}.");

            Assert.True(Brightness(sharp) is > 40f and < 230f, $"The wall is {Show(sharp)}, too near black or white to show a change.");
            AssertNear(sharp, soft, SameTolerance, "An even wall seen through scattering fog");
        });
    }

    [Fact]
    public void Scattering_does_nothing_with_the_fog_off()
    {
        WithScene(scene =>
        {
            var beside = (byte[] pixels) => Mean(pixels, Size, 160, 128, 4);
            var sharp = beside(Render(scene.Lamp, scattering: 0f));
            var soft = beside(Render(scene.Lamp, scattering: 1f));
            var clear = beside(Render(scene.Lamp, scattering: 0f, RenderEffects.Fog));
            var clearSoft = beside(Render(scene.Lamp, scattering: 1f, RenderEffects.Fog));

            Assert.True(Vector3.Distance(sharp, soft) > 10f, "Scattering changed nothing, so the check proves nothing.");
            AssertNear(clear, clearSoft, SameTolerance, "The wall with the fog off");
        });
    }

    // Runs the body with the scene's draws, then destroys them and checks the validation errors did not grow.
    private void WithScene(Action<Scene> body)
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var quad = TestMeshes.Quad();
        var materials = new List<MaterialHandle>();

        DrawItem Glowing(float glow, Matrix4x4 at)
        {
            var material = assets.CreateMaterial(new Material { BaseColor = new Vector4(0f, 0f, 0f, 1f), Roughness = 1f, Emissive = new Vector3(glow) });
            materials.Add(material);
            return assets.CreateDrawItem(quad.Vertices, quad.Indices, material) with { Transform = at };
        }

        // The camera is at z 3, so the wall is 20 metres off and the card 1.
        var wallAt = Matrix4x4.CreateScale(60f) * Matrix4x4.CreateTranslation(0f, 0f, -17f);
        var dark = Glowing(0f, wallAt);
        var lamp = Glowing(4f, Matrix4x4.CreateScale(2f) * Matrix4x4.CreateTranslation(0f, 0f, -16.9f));
        var even = Glowing(0.4f, wallAt);
        var card = Glowing(0f, Matrix4x4.CreateScale(1f) * Matrix4x4.CreateTranslation(-0.6f, 0f, 2f));
        try
        {
            body(new Scene([dark, lamp], card, even));
        }
        finally
        {
            foreach (var draw in new[] { dark, lamp, even, card })
            {
                assets.DestroyMesh(draw.Mesh);
            }

            foreach (var material in materials)
            {
                assets.DestroyMaterial(material);
            }
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private byte[] Render(DrawItem[] draws, float scattering, RenderEffects off = RenderEffects.None)
    {
        var view = gpu.View(DebugView.None);
        view.Off = off | RenderEffects.AntiAliasing | RenderEffects.Reflections | RenderEffects.LightProbes
            | RenderEffects.AutoExposure | RenderEffects.Bloom | RenderEffects.VolumetricFog;
        view.Weather.Fog = new FogSettings(Density) { Scattering = scattering };
        gpu.Renderer.Render(view, draws);
        return gpu.Renderer.Capture(view, draws, out _, out _);
    }

    private sealed record Scene(DrawItem[] Lamp, DrawItem Card, DrawItem EvenWall);
}
