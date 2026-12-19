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

        return new Material
        {
            Width = 1.35f,
            Depth = 0.0017f,
            Height = bands.Multiply(0.22f).Add(fibres.Multiply(0.28f)).Add(0.38f)
                .Subtract(checks.Multiply(0.24f)),
            Color = tone.GradientMap(Ramp.Of("#321d14", "#5a3926", "#80583e", "#a57a55", "#c79e76")),
            Roughness = age.Remap(0.32f, 0.49f).Add(fibres.Remap(-0.04f, 0.04f)).Add(checks.Multiply(0.13f)),
        };
    }
}
