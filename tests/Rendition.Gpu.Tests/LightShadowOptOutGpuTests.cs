using System.Numerics;

namespace Rendition.Gpu.Tests;

// A material can stay out of the point and spot lights' shadows, or out of every shadow. A light to the left of a wall shines across a card
// that stands between it and the wall's middle.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class LightShadowOptOutGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    [Fact]
    public void A_card_that_casts_no_light_shadows_leaves_the_wall_behind_it_lit()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var casting = gpu.Renderer.Assets.CreateMaterial(new Material());
        var optedOut = gpu.Renderer.Assets.CreateMaterial(new Material { Flags = MaterialFlags.NoLightShadows });
        try
        {
            float open = Brightness(wall.Draws);
            float shadowed = Brightness([.. wall.Draws, Card(wall, casting)]);
            float lit = Brightness([.. wall.Draws, Card(wall, optedOut)]);

            Assert.True(open - shadowed > 10f, $"The card should shadow the wall: {shadowed:F0} against {open:F0} without it.");
            Assert.True(MathF.Abs(open - lit) <= 2f, $"A card that casts no light shadows should leave the wall lit: {lit:F0} against {open:F0}.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(casting);
            gpu.Renderer.Assets.DestroyMaterial(optedOut);
        }
    }

    [Fact]
    public void A_card_that_casts_no_shadows_leaves_the_wall_behind_it_lit_by_a_light()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var casting = gpu.Renderer.Assets.CreateMaterial(new Material());
        var optedOut = gpu.Renderer.Assets.CreateMaterial(new Material { Flags = MaterialFlags.NoShadows });
        try
        {
            float open = Brightness(wall.Draws);
            float shadowed = Brightness([.. wall.Draws, Card(wall, casting)]);
            float lit = Brightness([.. wall.Draws, Card(wall, optedOut)]);

            Assert.True(open - shadowed > 10f, $"The card should shadow the wall: {shadowed:F0} against {open:F0} without it.");
            Assert.True(MathF.Abs(open - lit) <= 2f, $"A card that casts no shadows should leave the wall lit: {lit:F0} against {open:F0}.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(casting);
            gpu.Renderer.Assets.DestroyMaterial(optedOut);
        }
    }

    // The sun shines from the left along the line the light's rays took, so the card's shadow falls on the same place.
    [Fact]
    public void A_card_that_casts_no_shadows_leaves_the_wall_behind_it_lit_by_the_sun()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var casting = gpu.Renderer.Assets.CreateMaterial(new Material());
        var lightsOnly = gpu.Renderer.Assets.CreateMaterial(new Material { Flags = MaterialFlags.NoLightShadows });
        var optedOut = gpu.Renderer.Assets.CreateMaterial(new Material { Flags = MaterialFlags.NoShadows });
        try
        {
            float open = SunBrightness(wall.Draws);
            float shadowed = SunBrightness([.. wall.Draws, Card(wall, casting)]);
            float stillShadowed = SunBrightness([.. wall.Draws, Card(wall, lightsOnly)]);
            float lit = SunBrightness([.. wall.Draws, Card(wall, optedOut)]);

            Assert.True(open - shadowed > 10f, $"The card should shadow the wall: {shadowed:F0} against {open:F0} without it.");
            Assert.True(MathF.Abs(shadowed - stillShadowed) <= 2f, $"A card that casts no light shadows should still cast the sun's: {stillShadowed:F0} against {shadowed:F0}.");
            Assert.True(MathF.Abs(open - lit) <= 2f, $"A card that casts no shadows should leave the wall lit: {lit:F0} against {open:F0}.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(casting);
            gpu.Renderer.Assets.DestroyMaterial(lightsOnly);
            gpu.Renderer.Assets.DestroyMaterial(optedOut);
        }
    }

    private static DrawItem Card(TestWall wall, MaterialHandle material) => wall.Draws[0] with
    {
        Material = material,
        Transform = Matrix4x4.CreateScale(0.4f, 0.4f, 0.02f) * Matrix4x4.CreateTranslation(-0.5f, 0f, -0.75f),
    };

    // How bright the middle of the wall is under a sun that casts a shadow, and no other light.
    private float SunBrightness(DrawItem[] draws)
    {
        DirectionalLight[] sun =
        [
            new() { Direction = Vector3.Normalize(new Vector3(-1f, 0f, 0.5f)), Radiance = new Vector3(3f), CastsShadow = true },
        ];
        return TestPixels.BrightnessAround(TestWall.Shade(gpu, draws, [], view =>
        {
            view.Lights = sun;
            view.Shadows = new ShadowSettings { Radius = 4f, LightAngle = 0.01f };
            return view;
        }), Size, 0.5f);
    }

    // How bright the middle of the wall is under the light.
    private float Brightness(DrawItem[] draws)
    {
        LocalLight[] lights =
        [
            new() { Key = 3401, Position = new Vector3(-1f, 0f, -0.5f), Radiance = new Vector3(4f), Range = 4f, CastsShadow = true },
        ];
        return TestPixels.BrightnessAround(TestWall.Shade(gpu, draws, lights), Size, 0.5f);
    }
}
