using Super.Materials;

public sealed class AlleyZinc : MaterialGraph
{
    public override Material Build()
    {
        // Fine zinc spangle under a satin finish, with dull patches of oxidation.
        var grain = Noise.Cells(122).Multiply(0.55f).Add(Noise.Perlin(scale: 185, octaves: 2).Multiply(0.45f));
        var clouds = Noise.Perlin(scale: 6, octaves: 5);
        var oxide = clouds.Add(grain.Multiply(0.16f)).Levels(0.69f, 0.86f);
        var pits = Noise.Perlin(scale: 85, octaves: 3).Levels(0.67f, 0.78f).Multiply(oxide);
        return new Material
        {
            Width = 0.82f,
            Depth = 0.00028f,
            Height = grain.Multiply(0.14f).Add(0.45f).Subtract(pits.Multiply(0.39f)),
            Color = grain.GradientMap(Ramp.Of("#acb0b4", "#c5c6c5", "#d4d7d9"))
                .Blend(Rgb.Of("#847d73"), mask: pits),
            Metallic = oxide.Levels(0.54f, 0.66f).Invert(),
            Roughness = clouds.Remap(0.24f, 0.38f).Add(oxide.Multiply(0.14f)),
        };
    }
}
