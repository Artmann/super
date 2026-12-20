using Super.Materials;

public sealed class CycleTread : MaterialGraph
{
    public override Material Build()
    {
        var grit = Noise.Perlin(scale: 112, octaves: 2);
        var wet = Noise.Perlin(scale: 6, octaves: 4).Levels(0.47f, 0.71f);
        return new Material
        {
            Width = 0.28f, Depth = 0.00035f, Height = grit,
            Color = grit.GradientMap(Ramp.Of("#1e1e21", "#282629", "#413a34")),
            Roughness = wet.Remap(0.76f, 0.42f),
        };
    }
}
