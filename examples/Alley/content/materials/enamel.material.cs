using Super.Materials;

public sealed class AlleyEnamel : MaterialGraph
{
    public override Material Build()
    {
        var dust = Noise.Perlin(scale: 8, octaves: 5);
        var runs = Noise.Directional(scale: 52, angle: 90f, stretch: 13f, octaves: 3)
            .Levels(0.52f, 0.79f).Multiply(dust);
        var flecks = Noise.Perlin(scale: 130, octaves: 2).Levels(0.72f, 0.88f)
            .Multiply(dust.Levels(0.48f, 0.7f));
        var paint = dust.Remap(0.7f, 0.98f).Subtract(runs.Multiply(0.26f)).Subtract(flecks.Multiply(0.55f));
        return new Material
        {
            Width = 0.78f,
            Depth = 0.0007f,
            Height = paint,
            Color = paint.GradientMap(Ramp.Of("#493d32", "#c5bdb0", "#fffefc")),
            Roughness = paint.Remap(0.8f, 0.34f),
            Metallic = flecks.Multiply(0.63f),
        };
    }
}
