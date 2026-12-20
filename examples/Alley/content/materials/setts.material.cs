using System;
using Super.Materials;

public sealed class AlleySetts : MaterialGraph
{
    public override Material Build()
    {
        // Stagger the short joints between the two exposed rows at each shop.
        var face = Pixel.Gray(p =>
        {
            float x = 4f * p.Uv.X;
            float y = 2f * p.Uv.Y + 0.5f * MathF.Floor(x);
            float across = MathF.Abs(x - MathF.Round(x)) * 0.32f;
            float along = MathF.Abs(y - MathF.Round(y)) * 0.64f;
            return Math.Clamp((MathF.Min(across, along) - 0.0025f) / 0.007f, 0f, 1f);
        });
        var grit = Noise.Perlin(scale: 146, octaves: 3);
        var stone = Noise.Perlin(scale: 14, octaves: 5);
        var worn = face.DirectionalWarp(stone, amount: 0.003f, angle: 90f)
            .Subtract(grit.Remap(0f, 0.13f)).Levels(0f, 0.88f);
        var damp = Noise.Perlin(scale: 4, octaves: 4).Levels(0.36f, 0.64f);
        var tone = stone.Multiply(0.29f).Add(grit.Multiply(0.26f)).Add(worn.Multiply(0.38f))
            .Subtract(damp.Multiply(0.16f));

        var moss = damp.Multiply(worn.Remap(1f, 0f)).Multiply(grit.Levels(0.32f, 0.59f));
        return new Material
        {
            Width = 1.28f,
            Depth = 0.009f,
            Height = worn.Multiply(0.7f).Add(stone.Multiply(0.17f)).Add(grit.Multiply(0.085f)),
            Color = tone.GradientMap(Ramp.Of("#201c1c", "#60544c", "#988978", "#cac0a9")).Blend(Rgb.Of("#364128"), mask: moss),
            Roughness = damp.Remap(0.67f, 0.24f).Add(grit.Remap(-0.06f, 0.06f)),
        };
    }
}
