using System.Numerics;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Begins the passes over the G-buffer's targets, for the G-buffer's draws and the grass's blades. The layer moves the
/// targets in and back out to rest ready to sample.
/// </summary>
internal static class GBufferTargets
{
    /// <summary>
    /// Begins a pass over the G-buffer, every target <paramref name="clear"/>ed or keeping what it holds. Cleared, colour
    /// is nothing (no motion, not lightmapped), the mask is fully lit and depth is the reversed-Z far plane.
    /// </summary>
    public static void Begin(CommandList commands, GBuffer targets, bool clear)
    {
        var load = clear ? LoadOp.Clear : LoadOp.Load;
        ReadOnlySpan<RenderTarget> colors = [targets.BaseColor, targets.Normal, targets.Emissive, targets.Motion, targets.Baked, targets.Mask, targets.ReflectionSource];
        Span<ColorTarget> into = stackalloc ColorTarget[colors.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            var clearTo = ReferenceEquals(colors[i], targets.Mask) ? Vector4.One : Vector4.Zero;
            into[i] = new ColorTarget(colors[i].Id, load, clearTo);
        }

        commands.BeginRenderPass(into, new DepthTarget(targets.Depth.Id, load, 0f, ReadOnly: false));
    }
}
