using Super.Materials;

public sealed class AlleySakura : MaterialGraph
{
    public override Material Build()
    {
        var tip = Pixel.Gray(p => 1f - p.Uv.Y);
        var veins = Noise.Directional(scale: 45, angle: 90f, stretch: 15f, octaves: 3);
        var tissue = Noise.Perlin(scale: 12, octaves: 4);
        var blush = tip.Multiply(0.71f).Add(veins.Multiply(0.19f)).Add(tissue.Multiply(0.1f));
        return new Material
        {
            Width = 1f,
            Depth = 0.0016f,
            Color = blush.GradientMap(Ramp.Of("#a02249", "#ee6a91", "#ffb2c8", "#fff3f4")),
            Height = veins.Multiply(0.26f).Add(tissue.Multiply(0.15f)),
            Roughness = tissue.Remap(0.5f, 0.71f),
        };
    }
}
