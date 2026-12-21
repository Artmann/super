using Super.Materials;

public sealed class AlleyGranite : MaterialGraph
{
    public override Material Build()
    {
        var mineral = Noise.Cells(scale: 85, output: CellOutput.F1);
        var quartz = Noise.Perlin(scale: 118, octaves: 3).Levels(0.56f, 0.76f);
        var stone = Noise.Perlin(scale: 6, octaves: 5);
        var wet = stone.Levels(0.31f, 0.57f);
        var grain = mineral.Multiply(0.24f).Add(stone.Multiply(0.56f)).Add(quartz.Multiply(0.2f));

        return new Material
        {
            Width = 0.75f,
            Depth = 0.004f,
            Height = grain.Multiply(0.78f),
            Color = grain.GradientMap(Ramp.Of("#2e2a2a", "#70685e", "#c5b7a3")),
            Roughness = wet.Remap(0.72f, 0.32f).Add(quartz.Multiply(0.09f)),
        };
    }
}
