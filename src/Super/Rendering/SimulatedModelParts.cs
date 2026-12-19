using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>
/// Gives each simulated emitter drawn as models the parts of its model, tinted as a placed model's are. The tinted
/// parts are kept from frame to frame, so a frame that draws the same models makes nothing new.
/// </summary>
internal sealed class SimulatedModelParts
{
    private readonly Dictionary<(int Model, Vector3? Color), (DrawItem[] From, DrawItem[] Tinted)> _kept = [];

    /// <summary>The list's simulated draws, those drawn as models given their parts.</summary>
    public ReadOnlySpan<SimulatedParticleDraw> Resolve(ParticleDrawList list, UploadedItems items, Content content)
    {
        var draws = CollectionsMarshal.AsSpan(list.Simulated);
        foreach (var (draw, model, color) in list.Models)
        {
            draws[draw] = draws[draw] with { Model = Tinted(model, color, items, content) };
        }

        return draws;
    }

    private DrawItem[] Tinted(ModelRef model, Vector3? color, UploadedItems items, Content content)
    {
        var parts = items.ModelFor(model.Index, content).Parts;
        if (_kept.TryGetValue((model.Index, color), out var kept) && kept.From == parts)
        {
            return kept.Tinted;
        }

        var tint = color ?? (model.IsBuiltIn ? DressedDraws.CubeColor : null);
        var tinted = new DrawItem[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            tinted[i] = parts[i] with { Tint = tint };
        }

        _kept[(model.Index, color)] = (parts, tinted);
        return tinted;
    }
}
