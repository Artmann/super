using Super.Materials;

public sealed class AlleyNoren : MaterialGraph
{
    public override Material Build()
    {
        var warp = Noise.Directional(scale: 145, angle: 90f, stretch: 28f, octaves: 2);
        var weft = Noise.Directional(scale: 111, angle: 0f, stretch: 23f, octaves: 2);
        var dye = Noise.Perlin(scale: 5, octaves: 6);
        var cloth = warp.Multiply(0.53f).Add(weft.Multiply(0.47f));
        var fade = dye.Multiply(0.63f).Add(cloth.Multiply(0.37f));

        return new Material
        {
            Width = 0.57f,
            Depth = 0.0012f,
            Height = cloth.Multiply(0.53f).Add(dye.Multiply(0.38f)),
            Color = fade.GradientMap(Ramp.Of("#101121", "#222643", "#3a3b5f", "#73708b")),
            Roughness = cloth.Remap(0.57f, 0.88f),
        };
    }
}
