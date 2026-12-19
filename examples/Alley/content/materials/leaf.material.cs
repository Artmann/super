using System;
using Super.Materials;

public sealed class AlleyLeaf : MaterialGraph
{
    public override Material Build()
    {
        // Each blade spans a single UV square. The midrib is also the mesh fold.
        var rib = Pixel.Gray(p => MathF.Max(0f, 1f - 39f * MathF.Abs(p.Uv.X - 0.5f)));
        var veins = Pixel.Gray(p =>
        {
            float x = MathF.Abs(p.Uv.X - 0.5f);
            float phase = (p.Uv.Y + x * (0.25f + x * 0.35f)) * 9f;
            return MathF.Max(0f, 1f - 14f * MathF.Abs(phase - MathF.Round(phase))) * (1f - 1.8f * x);
        });
        var wax = Noise.Perlin(scale: 9, octaves: 5);
        var cells = Noise.Cells(scale: 76, output: CellOutput.F1);
        var network = rib.Max(veins.Multiply(0.65f));
        var tone = wax.Multiply(0.55f).Add(cells.Multiply(0.13f)).Add(network.Multiply(0.33f)).Add(0.16f);
        return new Material
        {
            Width = 1f,
            Depth = 0.003f,
            Color = tone.GradientMap(Ramp.Of("#192610", "#335225", "#577432", "#90a44b", "#bbbd68")),
            Height = network.Multiply(0.49f).Add(wax.Multiply(0.29f)).Add(cells.Multiply(0.08f)),
            Roughness = wax.Remap(0.36f, 0.54f).Add(network.Multiply(0.12f)),
        };
    }
}
