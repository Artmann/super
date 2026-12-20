using Super.Materials;

public sealed class AlleyCedar : MaterialGraph
{
    public override Material Build()
    {
        // U follows the board. Displace across the grain by the value of a slow
        // field, so the fine fibres follow the bands without curling back on themselves.
        var bend = Noise.Directional(scale: 6, angle: 0f, stretch: 3f, octaves: 2, seed: 2);
        var bands = Noise.Directional(scale: 54, angle: 0f, stretch: 18f, octaves: 3, seed: 3)
            .DirectionalWarp(bend, amount: 0.024f, angle: 90f);
        var fibres = Noise.Directional(scale: 240, angle: 0f, stretch: 32f, octaves: 3, seed: 4)
            .DirectionalWarp(bend, amount: 0.024f, angle: 90f);
        var age = Noise.Directional(scale: 17, angle: 0f, stretch: 6f, octaves: 3, seed: 5);
        var checks = fibres.Levels(0.74f, 0.88f).Multiply(age.Levels(0.37f, 0.66f));
        var tone = bands.Multiply(0.34f).Add(fibres.Multiply(0.31f)).Add(age.Multiply(0.15f))
            .Add(0.1f).Subtract(checks.Multiply(0.18f));

        // Worn varnish exposes pale fibres. Moisture settles into the open grain.
        var rain = Noise.Perlin(scale: 4, octaves: 5, seed: 11);
        var wear = age.Multiply(0.47f).Add(rain.Multiply(0.36f)).Add(fibres.Multiply(0.17f))
            .Levels(0.61f, 0.73f);
        var damp = rain.Invert().Levels(0.49f, 0.73f).Multiply(bands.Remap(0.48f, 1f));

        return new Material
        {
            Width = 1.35f,
            Depth = 0.0017f,
            Height = bands.Multiply(0.22f).Add(fibres.Multiply(0.28f)).Add(0.38f)
                .Subtract(checks.Multiply(0.24f)).Subtract(wear.Multiply(0.11f)),
            Color = tone.GradientMap(Ramp.Of("#321d14", "#5a3926", "#80583e", "#a57a55", "#c79e76"))
                .Blend(fibres.GradientMap(Ramp.Of("#68564b", "#af957c", "#d2b896")), mask: wear, opacity: 0.64f)
                .Blend(Rgb.Of("#231d20"), mask: damp, opacity: 0.45f),
            Roughness = age.Remap(0.32f, 0.49f).Add(fibres.Remap(-0.04f, 0.04f)).Add(checks.Multiply(0.13f))
                .Add(wear.Multiply(0.19f)).Subtract(damp.Multiply(0.14f)),
        };
    }
}
