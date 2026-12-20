using Super.Materials;

public sealed class AlleyGlaze : MaterialGraph
{
    public override Material Build()
    {
        var kiln = Noise.Perlin(scale: 7, octaves: 5);
        var grit = Noise.Perlin(scale: 76, octaves: 3);
        var beads = Noise.Cells(scale: 63, output: CellOutput.F1).Levels(0.04f, 0.26f).Invert()
            .Multiply(kiln.Levels(0.35f, 0.62f));
        var glaze = kiln.Multiply(0.7f).Add(grit.Multiply(0.3f));

        return new Material
        {
            Width = 0.52f,
            Depth = 0.0016f,
            Height = glaze.Multiply(0.32f).Add(beads.Multiply(0.45f)),
            Color = glaze.GradientMap(Ramp.Of("#24232b", "#393e48", "#6a7078")),
            Roughness = kiln.Remap(0.16f, 0.39f).Subtract(beads.Multiply(0.11f)),
        };
    }
}
