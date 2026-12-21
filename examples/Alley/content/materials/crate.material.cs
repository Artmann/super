using Super.Materials;

public sealed class AlleyCrate : MaterialGraph
{
    public bool Red { get; init; }

    public override Material Build()
    {
        // The two pigments share a fine mould texture and irregular glossy wet areas.
        var pigment = Red ? Ramp.Of("#9d140c", "#bf2918", "#d24222")
                          : Ramp.Of("#d17e0c", "#efaa16", "#f7b935");
        var grain = Noise.Perlin(scale: 213, octaves: 2);
        var wet = Noise.Perlin(scale: 9, octaves: 5).Levels(0.37f, 0.6f);
        var scuffs = Noise.Directional(scale: 140, angle: 17f, stretch: 5f, octaves: 2)
            .Levels(0.71f, 0.82f).Multiply(wet.Invert());
        return new Material
        {
            Width = 0.54f,
            Depth = 0.00012f,
            Height = grain.Multiply(0.32f).Add(0.45f).Subtract(scuffs.Multiply(0.24f)),
            Color = grain.GradientMap(pigment).Blend(Rgb.Of("#ecc899"), mask: scuffs, opacity: 0.38f),
            Metallic = Gray.Of(0f),
            Roughness = wet.Remap(0.33f, 0.17f).Add(scuffs.Multiply(0.26f)),
        };
    }
}
