using Super.Materials;

public sealed class CyclePaint : MaterialGraph
{
    public override Material Build()
    {
        var grain = Noise.Perlin(scale: 94, octaves: 3);
        var chips = Noise.Directional(scale: 117, angle: 12f, stretch: 6f, octaves: 2)
            .Levels(0.69f, 0.79f).Multiply(grain.Levels(0.55f, 0.69f));
        var dew = grain.Levels(0.72f, 0.84f);
        return new Material
        {
            Width = 0.36f, Depth = 0.00042f,
            Height = dew.Remap(0.3f, 0.94f).Subtract(chips.Multiply(0.29f)),
            Color = grain.GradientMap(Ramp.Of("#321823", "#511e29", "#64282a"))
                .Blend(Rgb.Of("#847064"), mask: chips),
            Metallic = chips.Levels(0.35f, 0.55f),
            Roughness = grain.Remap(0.52f, 0.38f).Subtract(dew.Multiply(0.19f)),
        };
    }
}
