using System.IO.Hashing;
using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Tells the light probes' scheduler what changed in the scene. A light that did marks the probes in its range dirty
/// (<see cref="ProbeLightTracker"/>). What the rasterized probes draw can also change in a way that marks none: a model
/// that moved, came or went, a material that was written again, a light that shifted its colour a little, or a camera
/// that turned, since only a lamp that lights the view has a shadow for the probes to see. While nothing has, refreshing
/// the probes draws the same light again. See "Refresh budget" in docs/design/probes.md.
/// </summary>
internal sealed class ProbeSceneWatch(Func<MaterialHandle, MaterialFacts> factsOf)
{
    /// <summary>
    /// How many calls go by between two looks at the scene. A look reads every draw, and refreshing every probe takes
    /// hundreds of frames, so a change seen this much later makes no difference.
    /// </summary>
    public const int LookEvery = 16;

    private readonly ProbeLightTracker _lights = new();

    // The rasterized probes' refreshes, or null for traced ones, which refresh every probe within a second at a quarter
    // of their budget.
    private ProbeBounce? _bounce;
    private ulong _seen;
    private int _calls;

    /// <summary>
    /// Forgets the lights, for probes that all start uncaptured and are <paramref name="traced"/> or rasterized, and
    /// returns what counts their refreshes.
    /// </summary>
    public ProbeBounce Restart(bool traced)
    {
        _lights.Clear();
        var bounce = new ProbeBounce(traced ? ProbeScheduler.BounceRefreshes : ProbeScheduler.RasterBounceRefreshes);
        _bounce = traced ? null : bounce;
        return bounce;
    }

    /// <summary>
    /// Tells <paramref name="scheduler"/> which lights changed, and has rasterized probes keep their full budget until
    /// their bounce has built up again when what they draw changed.
    /// </summary>
    public void Follow(ReadOnlySpan<DrawItem> draws, ReadOnlySpan<LocalLight> lights, in Matrix4x4 view, ProbeScheduler scheduler)
    {
        _lights.Follow(lights, scheduler);
        if (_bounce is { Counting: true } bounce && Changed(draws, lights, view))
        {
            bounce.Restart();
        }
    }

    /// <summary>
    /// Whether the scene differs from the last look, on the calls that look. The first look counts as a change.
    /// <paramref name="view"/> is the camera's view.
    /// </summary>
    public bool Changed(ReadOnlySpan<DrawItem> draws, ReadOnlySpan<LocalLight> lights, in Matrix4x4 view)
    {
        if (_calls++ % LookEvery != 0)
        {
            return false;
        }

        // Added up, so the order the game lists its draws in doesn't matter.
        ulong seen = 0;
        foreach (ref readonly var draw in draws)
        {
            var facts = factsOf(draw.Material);
            if (ProbeCapturePass.Captures(draw, facts.Flags))
            {
                seen += HashOf(new DrawKey(draw, facts.Writes));
            }
        }

        // What else changes in a light marks its probes dirty; see ProbeLightTracker.
        bool shadows = false;
        foreach (ref readonly var light in lights)
        {
            seen += HashOf((light.Radiance, light.Key));
            shadows |= light.CastsShadow;
        }

        if (shadows)
        {
            seen += HashOf(view);
        }

        bool changed = seen != _seen;
        _seen = seen;
        return changed;
    }

    private static ulong HashOf<T>(T key) where T : unmanaged =>
        XxHash3.HashToUInt64(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in key)));

    // What of a draw a capture shows, laid out with no padding, whose bytes aren't promised to stay the same.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DrawKey(in DrawItem draw, int materialWrites)
    {
        private readonly Matrix4x4 _transform = draw.Transform;
        private readonly Vector3 _tint = draw.Tint ?? Vector3.One;
        private readonly int _mesh = draw.Mesh.Index;
        private readonly uint _firstIndex = draw.FirstIndex;
        private readonly uint _indexCount = draw.IndexCount;
        private readonly int _material = draw.Material.Index;
        private readonly int _materialWrites = materialWrites;
        private readonly int _revision = draw.Revision;
    }
}
