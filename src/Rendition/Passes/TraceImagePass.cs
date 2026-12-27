using Rendition.Gpu;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Main-view ray queries. A frame either replaces lighting with the trace debug view or fills missing
/// screen reflections. These mutually exclusive dispatches share the same per-frame sets and pipeline layout.
/// </summary>
internal sealed unsafe class TraceImagePass : IDisposable
{
    private const uint GroupSize = 8;

    private readonly VulkanContext _context;
    private readonly RayTracing _tracing;
    private readonly DescriptorSetLayout _setLayout;
    private readonly DescriptorPool _pool;
    private readonly DescriptorSet[] _sets;
    private readonly PipelineLayout _pipelineLayout;
    private readonly LivePipeline _pipeline;
    private readonly LivePipeline _reflections;
    private readonly DescriptorKit _kit;
    private readonly ProbeVolume _volume;

    /// <param name="tracing">Builds the structures the pass traces.</param>
    /// <param name="framesInFlight">One set is kept per frame in flight, since each frame traces its own structure.</param>
    /// <param name="inputs">Frame layout, samplers and current probe atlases.</param>
    /// <param name="resourceLayout">Set 2: the resource table's textures and materials.</param>
    public TraceImagePass(
        VulkanContext context, RayTracing tracing, int framesInFlight, (DescriptorKit Kit, ProbeVolume Volume) inputs, DescriptorSetLayout resourceLayout)
    {
        (_kit, _volume) = inputs;
        _context = context;
        _tracing = tracing;

        // The scene's top-level structure, the geometry table its instances index, and the target written.
        _setLayout = context.CreateSetLayout(
        [
            new(0, DescriptorType.AccelerationStructureKhr, 1, ShaderStageFlags.ComputeBit),
            new(1, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit),
            new(2, DescriptorType.StorageImage, 1, ShaderStageFlags.ComputeBit),
            new(3, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.ComputeBit),
            new(4, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.ComputeBit),
            new(5, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.ComputeBit),
            new(11, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.ComputeBit),
            new(12, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.ComputeBit),
        ]);
        _pool = context.CreateDescriptorPool(
            (uint)framesInFlight,
            new DescriptorPoolSize(DescriptorType.AccelerationStructureKhr, (uint)framesInFlight),
            new DescriptorPoolSize(DescriptorType.StorageBuffer, (uint)framesInFlight),
            new DescriptorPoolSize(DescriptorType.CombinedImageSampler, 5u * (uint)framesInFlight),
            new DescriptorPoolSize(DescriptorType.StorageImage, (uint)framesInFlight));

        _sets = new DescriptorSet[framesInFlight];
        context.AllocateSets(_pool, _setLayout, _sets);

        _pipelineLayout = context.CreatePipelineLayout([_kit.FrameSetLayout(), _setLayout, resourceLayout]);
        _reflections = PipelineFactory.CreateCompute(context, "trace_reflections.comp", _pipelineLayout);
        _pipeline = PipelineFactory.CreateCompute(context, "trace_debug.comp", _pipelineLayout);
    }

    /// <summary>
    /// Traces <paramref name="scene"/> into <paramref name="target"/>, which must have been made with storage use, and
    /// leaves it ready to sample as the lighting pass would, with the frame's and the resource table's sets. The pass's
    /// ray tracing built the scene earlier in <paramref name="cmd"/>; the frame in flight's set is rewritten, so only
    /// call it once that frame's last use is done.
    /// </summary>
    public void Record(
        CommandBuffer cmd, int frameIndex, in TopLevelStructure scene, (DescriptorSet Frame, DescriptorSet Resources) tables,
        (GBuffer Buffer, bool Reflections) target)
    {
        var api = _context.Api;
        var set = _sets[frameIndex];
        var output = target.Reflections ? target.Buffer.Lighting.Traced : target.Buffer.Hdr;
        var extent = output.Extent;
        WriteSet(set, scene, output.View());
        if (target.Reflections)
        {
            WriteInputs(set, target.Buffer);
        }

        _tracing.ReadyToTrace(cmd);

        // Preserve the raster pass's colour and confidence for the reflection fallback.
        var source = target.Reflections ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.Undefined;
        api.Transition(cmd, new ImageTransition(output.Image(), ImageAspectFlags.ColorBit,
            source, ImageLayout.General),
            (PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.CopyBit
                | PipelineStageFlags2.ColorAttachmentOutputBit, AccessFlags2.ColorAttachmentWriteBit),
            (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageReadBit | AccessFlags2.ShaderStorageWriteBit));

        var sets = stackalloc DescriptorSet[] { tables.Frame, set, tables.Resources };
        api.CmdBindPipeline(cmd, PipelineBindPoint.Compute, target.Reflections ? _reflections : _pipeline);
        api.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, _pipelineLayout, 0, 3, sets, 0, null);
        api.CmdDispatch(cmd, (extent.Width + GroupSize - 1) / GroupSize, (extent.Height + GroupSize - 1) / GroupSize, 1);

        api.Transition(cmd, new ImageTransition(output.Image(), ImageAspectFlags.ColorBit,
            ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal),
            (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageWriteBit),
            (PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderSampledReadBit));
    }

    private void WriteSet(DescriptorSet set, in TopLevelStructure scene, ImageView target)
    {
        var handle = scene.Handle;
        var structureInfo = new WriteDescriptorSetAccelerationStructureKHR
        {
            SType = StructureType.WriteDescriptorSetAccelerationStructureKhr,
            AccelerationStructureCount = 1,
            PAccelerationStructures = &handle,
        };
        var tableInfo = new DescriptorBufferInfo(scene.GeometryTable.Handle, 0, Vk.WholeSize);
        var imageInfo = new DescriptorImageInfo(default, target, ImageLayout.General);
        var writes = stackalloc WriteDescriptorSet[]
        {
            Descriptors.StructureWrite(set, 0, &structureInfo),
            Descriptors.BufferWrite(set, 1, &tableInfo),
            Descriptors.ImageWrite(set, 2, DescriptorType.StorageImage, &imageInfo),
        };
        _context.Api.UpdateDescriptorSets(_context.Device, 3, writes, 0, null);
    }

    private void WriteInputs(DescriptorSet set, GBuffer buffer)
    {
        var nearest = _kit.Raw(_kit.Nearest);
        var linear = _kit.Raw(_kit.Linear);
        var atlases = _volume.Atlases;
        var depth = new DescriptorImageInfo(nearest, buffer.Depth.View(), ImageLayout.ShaderReadOnlyOptimal);
        var normal = new DescriptorImageInfo(nearest, buffer.Normal.View(), ImageLayout.ShaderReadOnlyOptimal);
        var coat = new DescriptorImageInfo(nearest, buffer.Emissive.View(), ImageLayout.ShaderReadOnlyOptimal);
        var light = new DescriptorImageInfo(linear, _kit.Raw(atlases.IrradianceView), ImageLayout.General);
        var moments = new DescriptorImageInfo(linear, _kit.Raw(atlases.DepthView), ImageLayout.General);
        const DescriptorType Sampled = DescriptorType.CombinedImageSampler;
        var writes = stackalloc WriteDescriptorSet[]
        {
            Descriptors.ImageWrite(set, 3, Sampled, &depth),
            Descriptors.ImageWrite(set, 4, Sampled, &normal),
            Descriptors.ImageWrite(set, 5, Sampled, &coat),
            Descriptors.ImageWrite(set, 11, Sampled, &light),
            Descriptors.ImageWrite(set, 12, Sampled, &moments),
        };
        _context.Api.UpdateDescriptorSets(_context.Device, 5, writes, 0, null);
    }

    public void Dispose()
    {
        var api = _context.Api;
        _reflections.Destroy();
        _pipeline.Destroy();
        api.DestroyPipelineLayout(_context.Device, _pipelineLayout, null);
        api.DestroyDescriptorPool(_context.Device, _pool, null);
        api.DestroyDescriptorSetLayout(_context.Device, _setLayout, null);
    }
}
