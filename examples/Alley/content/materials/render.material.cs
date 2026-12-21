using Super.Materials;

public sealed class AlleyRender : MaterialGraph
{
    public override Material Build()
    {
        var floatMarks = Noise.Perlin(scale: 8, octaves: 5);
        var sand = Noise.Perlin(scale: 115, octaves: 3);
        var pits = Noise.Cells(scale: 95, output: CellOutput.F1).Levels(0.02f, 0.19f).Invert();
        var runs = Noise.Directional(scale: 37, angle: 90f, stretch: 9f, octaves: 4)
            .Multiply(floatMarks).Levels(0.28f, 0.49f);
        var lime = floatMarks.Multiply(0.62f).Add(sand.Multiply(0.38f))
            .Subtract(runs.Multiply(0.18f)).Subtract(pits.Multiply(0.21f));

        return new Material
        {
            Width = 1.2f,
            Depth = 0.005f,
            Height = lime.Multiply(0.73f).Add(Noise.White().Multiply(0.09f)),
            Color = lime.GradientMap(Ramp.Of("#635749", "#b39f86", "#e7d8bd")),
            Roughness = sand.Remap(0.62f, 0.87f).Subtract(runs.Multiply(0.18f)),
        };
    }
}
