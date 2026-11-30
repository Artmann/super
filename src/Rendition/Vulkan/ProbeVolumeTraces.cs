using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// What the ray-traced probes and the bake do to a <see cref="ProbeVolume"/> with raw command buffers, as they run
/// outside the GPU layer and stay Vulkan-only: the frame's probe work is all on the layer.
/// </summary>
internal static unsafe class ProbeVolumeTraces
{
    /// <summary>
    /// Makes the staging slots safe for <see cref="Passes.ProbeTracePass"/> to write, which runs outside the GPU layer:
    /// the last blend or read-back may still be reading them. The folds need no such call, as the layer orders them.
    /// </summary>
    public static void BeginTraces(this ProbeVolume volume, CommandBuffer cmd) =>
        ((VulkanGpu)volume.Device).Bridge.Context.Api.MemoryBarrier(cmd,
            (PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.CopyBit, AccessFlags2.ShaderStorageReadBit | AccessFlags2.TransferReadBit),
            (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageWriteBit));

    /// <summary>Folds the first <paramref name="count"/> slots as the frame does, into a command buffer of its own, for the bake.</summary>
    public static void RecordFold(this ProbeVolume volume, CommandBuffer cmd, int count, float spacing, float environmentIntensity)
    {
        var list = volume.Scratch();
        volume.RecordFold(list, 0, count, spacing, environmentIntensity);
        ((VulkanGpu)volume.Device).Bridge.Play(list, cmd);
    }

    /// <summary>
    /// Copies the first <paramref name="slots"/> staging slots, as the folds recorded before it wrote them, into
    /// <paramref name="buffer"/>, <see cref="ProbeVolume.StagedTileBytes"/> each. The baker folds its traced faces this
    /// way and writes the tiles into its own atlases.
    /// </summary>
    public static void RecordStagingReadBack(this ProbeVolume volume, CommandBuffer cmd, GpuBuffer buffer, int slots)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slots);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slots, volume.Atlases.StagingSlots);
        var gpu = (VulkanGpu)volume.Device;
        var context = gpu.Bridge.Context;
        context.Api.MemoryBarrier(cmd,
            (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageWriteBit),
            (PipelineStageFlags2.CopyBit, AccessFlags2.TransferReadBit));
        var region = new BufferCopy(0, 0, (ulong)slots * ProbeVolume.StagedTileBytes);
        context.Api.CmdCopyBuffer(cmd, gpu.Bridge.BufferOf(volume.Atlases.Staging).Handle, buffer.Handle, 1, &region);
    }

    /// <summary>
    /// Points <paramref name="pass"/> at the volume's atlases and staging slots, and at the sky it misses into, for the
    /// atlases <see cref="ProbeVolume.EnsureStorage"/> just made.
    /// </summary>
    public static void WriteSet(this ProbeTracePass pass, ProbeVolume volume, DescriptorKit kit, EnvironmentMap environment)
    {
        var irradiance = new DescriptorImageInfo(kit.Raw(kit.Linear), kit.Raw(volume.Atlases.IrradianceView), ImageLayout.General);
        var depth = new DescriptorImageInfo(kit.Raw(kit.Linear), kit.Raw(volume.Atlases.DepthView), ImageLayout.General);
        var sky = new DescriptorImageInfo(kit.Raw(environment.Sampler), kit.Raw(environment.Sky), ImageLayout.ShaderReadOnlyOptimal);
        pass.WriteSet(irradiance, depth, ((VulkanGpu)volume.Device).Bridge.BufferOf(volume.Atlases.Staging).Handle, sky);
    }

    /// <summary>
    /// Traces <paramref name="probes"/> through the tracer's scene into the staging slots, in the middle of
    /// <paramref name="list"/>, after making the slots safe to write and the scene ready to trace. The caller blends them
    /// after.
    /// </summary>
    public static void RecordTraces(this ProbeVolume volume, CommandList list,
        (ProbeTracePass Pass, RayTracing Tracing, TopLevelStructure Scene) tracer, in TracedProbes probes, (int Index, BindGroupId Set) frame)
    {
        var gpu = (VulkanGpu)volume.Device;
        var cmd = gpu.Native(list);
        volume.BeginTraces(cmd);
        tracer.Tracing.ReadyToTrace(cmd);
        tracer.Pass.Record(cmd, tracer.Scene, probes, (frame.Index, gpu.Bridge.HandleOf(frame.Set)));
    }
}
