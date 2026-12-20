using Super.Materials;

public sealed class AlleyHardware : MaterialGraph
{
    public override Material Build()
    {
        var hammer = Noise.Perlin(scale: 11, octaves: 4);
        var speckle = Noise.Perlin(scale: 99, octaves: 3);
        var scratches = Noise.Directional(scale: 160, angle: 0f, stretch: 15f, octaves: 2)
            .Levels(0.74f, 0.83f);
        var oxide = hammer.Multiply(0.66f).Add(speckle.Multiply(0.34f)).Levels(0.62f, 0.81f);
        var exposed = hammer.Add(scratches.Multiply(0.2f));

        return new Material
        {
            Width = 0.61f,
            Depth = 0.00087f,
            Height = hammer.Multiply(0.29f).Add(oxide.Multiply(speckle).Multiply(0.4f))
                .Add(0.24f).Subtract(scratches.Multiply(0.135f)),
            Color = exposed.GradientMap(Ramp.Of("#646975", "#a9a9a6", "#ece6d8"))
                .Blend(speckle.GradientMap(Ramp.Of("#361e19", "#9d603d")), mask: oxide),
            Metallic = oxide.Invert(),
            Roughness = speckle.Remap(0.22f, 0.37f).Add(oxide.Multiply(0.41f)),
        };
    }
}
