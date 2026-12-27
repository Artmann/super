using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// What is worked out from the G-buffer before the lighting, for the lighting to read: the screen-space reflections
/// and the local lights' shared sums. One that the frames don't use is one pixel big.
/// </summary>
internal sealed class LightingTargets : IDisposable
{
    public const GpuFormat SharedLightFormat = GpuFormat.Rgba16Float;

    /// <param name="traces">Whether a frame traces reflections, so <see cref="Traced"/> is made at its size.</param>
    /// <param name="sharesLight">Whether to make <see cref="SharedLight"/> half the scene's size, for <see cref="LocalLightResolution.Half"/>.</param>
    public LightingTargets(GpuDevice device, GpuExtent scene, ReflectionResolution reflections, bool traces, bool sharesLight)
    {
        Reflections = reflections;
        SharesLight = sharesLight;
        var pixel = new GpuExtent(1, 1);
        var half = OcclusionTargets.HalfSize(scene);
        var traced = !traces ? pixel : reflections == ReflectionResolution.Full ? scene : half;
        Traced = new RenderTarget(device, GBuffer.HdrFormat, traced, TextureUsage.RenderTarget
            | (device.Abilities.CanTrace && traces ? TextureUsage.Storage : 0));
        SharedLight = new RenderTarget(device, SharedLightFormat, sharesLight ? half : pixel, TextureUsage.RenderTarget);
    }

    /// <summary>
    /// The screen-space reflections, traced before the lighting reads them: the colour each ray found, with alpha how
    /// far to trust it, or -1 where the surface isn't traced.
    /// </summary>
    public RenderTarget Traced { get; }

    /// <summary>What <see cref="Traced"/> was sized for.</summary>
    public ReflectionResolution Reflections { get; }

    /// <summary>
    /// The point and spot lights' diffuse light, summed before the lighting for one pixel of each block of four, with
    /// alpha the share of it from lights without a shadow map, or -1 where the pixel has no sum to share.
    /// </summary>
    public RenderTarget SharedLight { get; }

    /// <summary>Whether <see cref="SharedLight"/> was sized for the lighting to share the sums between pixels.</summary>
    public bool SharesLight { get; }

    /// <summary>
    /// Whether the targets that follow these need room for the sums. The sums carry no highlight, so a frame shares
    /// them only with specular off. Their target is made when a frame first shares them, and kept until the
    /// resolution goes back to <see cref="LocalLightResolution.Full"/>.
    /// </summary>
    public bool KeepsSharedLight(LocalLightResolution resolution, RenderEffects off) =>
        resolution == LocalLightResolution.Half
        && (SharesLight || (off & (RenderEffects.Specular | RenderEffects.LocalLights)) == RenderEffects.Specular);

    public void Dispose()
    {
        Traced.Dispose();
        SharedLight.Dispose();
    }
}
