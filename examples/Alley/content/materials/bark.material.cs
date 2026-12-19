using Super.Materials;

public sealed class AlleyBark : MaterialGraph
{
    public override Material Build()
    {
        var bark = Noise.Directional(scale: 32, angle: 90f, stretch: 5f, octaves: 5);
        var pores = Noise.Directional(scale: 98, angle: 0f, stretch: 11f, octaves: 3).Levels(0.68f, 0.82f);
        var tone = bark.Multiply(0.74f).Add(pores.Multiply(0.35f));
        return new Material
        {
            Width = 1f,
            Depth = 0.006f,
            Color = tone.GradientMap(Ramp.Of("#20131a", "#58322c", "#916455", "#ba9680")),
            Height = tone,
            Roughness = bark.Remap(0.43f, 0.75f),
        };
    }
}
