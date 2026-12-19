using Super.Materials;

public sealed class AlleyBasalt : MaterialGraph
{
    public override Material Build()
    {
        // The slab edges are real geometry. The relief here is the worn face
        // inside them, with enough variation for the waterline to cross a slab.
        var hollows = Noise.Perlin(scale: 5, octaves: 4, seed: 2);
        var cleft = Noise.Directional(scale: 29, angle: 0f, stretch: 3f, octaves: 4, seed: 3)
            .Warp(Noise.Perlin(scale: 7, octaves: 3), amount: 0.003f);
        var grains = Noise.Perlin(scale: 255, octaves: 3, seed: 4);
        var pores = Noise.Cells(scale: 156, output: CellOutput.F1).Levels(0.06f, 0.26f).Invert();
        var fissures = Noise.Cells(scale: 6, output: CellOutput.Edge)
            .Warp(Noise.Perlin(scale: 17, octaves: 4), amount: 0.002f)
            .Levels(0.002f, 0.024f).Invert().Multiply(hollows.Levels(0.52f, 0.73f));
        var mineral = grains.Multiply(0.4f).Add(cleft.Multiply(0.32f)).Add(hollows.Multiply(0.28f))
            .Subtract(pores.Multiply(0.19f)).Subtract(fissures.Multiply(0.25f));

        return new Material
        {
            Width = 2.4f,
            Depth = 0.008f,
            Height = hollows.Multiply(0.62f).Add(cleft.Multiply(0.22f)).Add(grains.Multiply(0.048f))
                .Add(0.105f).Subtract(pores.Multiply(0.046f)).Subtract(fissures.Multiply(0.12f)),
            Color = mineral.GradientMap(Ramp.Of("#39383d", "#64626a", "#929093", "#b6ada2")),
            Roughness = cleft.Remap(0.21f, 0.58f).Add(grains.Remap(-0.06f, 0.06f)),
        };
    }
}
