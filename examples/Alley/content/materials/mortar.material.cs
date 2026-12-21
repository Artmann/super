using Super.Materials;

public sealed class AlleyMortar : MaterialGraph
{
    public override Material Build()
    {
        var grit = Noise.Cells(scale: 66, output: CellOutput.F1);
        var silt = Noise.Perlin(scale: 10, octaves: 5);
        var fill = silt.Multiply(0.64f).Add(grit.Multiply(0.36f));
        return new Material
        {
            Width = 0.53f,
            Depth = 0.002f,
            Height = fill,
            Color = fill.GradientMap(Ramp.Of("#100f12", "#2a2523", "#574a3b")),
            Roughness = silt.Remap(0.22f, 0.52f),
        };
    }
}
