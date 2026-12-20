using System.Numerics;
using Super.Materials;

// The resist dye, faded hem and thread all follow the simulated sheet.
public sealed class PlumCotton : MaterialGraph
{
    public bool Emblem { get; init; } = true;

    public override Material Build()
    {
        var warp = Noise.Directional(scale: 145, angle: 90f, stretch: 28f, octaves: 2);
        var weft = Noise.Directional(scale: 111, angle: 0f, stretch: 23f, octaves: 2);
        var cloth = warp.Multiply(0.53f).Add(weft.Multiply(0.47f));
        var dye = Noise.Perlin(scale: 5, octaves: 6);
        var fade = dye.Multiply(0.63f).Add(cloth.Multiply(0.37f));
        var crest = Pixel.Gray(p => p.Rgb(0).X, Image("sake.png"));
        var hem = Pixel.Gray(p => MathF.Max(0f, (p.Uv.Y - 0.82f) * 5.55f));
        var seam = Pixel.Gray(p => p.Uv.Y > 0.974f && p.Uv.Y < 0.979f &&
            MathF.Sin(p.Uv.X * 144f * MathF.PI) > -0.5f ? 1f : 0f);
        var edge = Gradient.Linear(90f).Transform(offset: new Vector2(0f, 0.43f));
        var stripes = edge.Levels(0.96f, 0.965f).Subtract(edge.Levels(0.978f, 0.983f));
        var ink = (Emblem ? crest.Max(stripes) : stripes).Max(seam).Multiply(cloth.Remap(0.72f, 1f));
        return new Material
        {
            Width = 0.67f,
            Depth = 0.0012f,
            Height = cloth.Multiply(0.53f).Add(dye.Multiply(0.29f)).Add(seam.Multiply(0.18f)),
            Color = fade.GradientMap(Ramp.Of("#070b1f", "#101739", "#202e56", "#435882"))
                .Blend(Rgb.Of("#cbbead"), mask: ink)
                .Blend(Rgb.Of("#141528"), mask: hem.Multiply(dye), opacity: 0.7f),
            Roughness = cloth.Remap(0.57f, 0.88f).Subtract(hem.Multiply(0.19f)),
        };
    }
}
