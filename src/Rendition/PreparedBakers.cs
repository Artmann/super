using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The baker every bake runs on, made the first time a bake is prepared, since making it waits for the GPU. A bake job
/// never makes it itself. Nothing is made on a GPU that can't trace rays.
/// </summary>
internal sealed class PreparedBakers((VulkanContext Context, VulkanGpu Gpu) device, EnvironmentMap environment, Func<Baker> makeBaker) : IDisposable
{
    private Baker? _baker;

    /// <summary>The sky a bake lights its area with, as baking reads it outside the GPU layer, and its sampler.</summary>
    public (ImageView View, Sampler Sampler) Sky => (device.Gpu.Bridge.HandleOf(environment.Sky), device.Gpu.Bridge.HandleOf(environment.Sampler));

    /// <summary>Whether the last bake still holds the baker's pages, so the next can't set up on them yet.</summary>
    public bool PagesClaimed => _baker!.Pages.Claimed;

    /// <summary>How many bake jobs are made and not yet disposed, for tests.</summary>
    public int LiveJobs => _baker?.JobPools.Live ?? 0;

    /// <summary>
    /// Makes the baker and, unless <paramref name="probes"/> is false, the probe volume a space's probes fold through.
    /// Waits for the GPU the first time; does nothing once it has run, or when the GPU can't trace rays.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The GPU can trace rays but lacks the storage image formats a bake needs, or, with <paramref name="probes"/>, what
    /// the live probes fold with.
    /// </exception>
    public void Prepare(bool probes)
    {
        if (!device.Context.CanTrace)
        {
            return;
        }

        _baker ??= makeBaker();
        if (probes)
        {
            _baker.Probes.EnsureVolume(environment.Sky);
        }
    }

    /// <summary>
    /// The baker <see cref="Prepare"/> made, with its probe volume made too when the bake has probes, for the bake of
    /// <paramref name="name"/>.
    /// </summary>
    public Baker Prepared(string name, bool probes)
    {
        if (!device.Context.CanTrace)
        {
            throw new InvalidOperationException("Baking needs a GPU that can trace rays, and this one can't.");
        }

        if (_baker is not { } baker || (probes && baker.Probes.Volume is null))
        {
            throw new InvalidOperationException(
                $"The bake of \"{name}\" can't start yet: baking isn't prepared, and preparing it waits for the GPU, which a bake job never does. Prepare baking first, outside a frame.");
        }

        return baker;
    }

    public void Dispose() => _baker?.Dispose();
}
