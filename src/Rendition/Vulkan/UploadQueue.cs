using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// Copies into buffers waiting to ride the next frame's command buffer, so creating a mesh during play never waits for
/// the GPU. Textures go up the same way through <see cref="Gpu.GpuDevice.WriteTexture"/>. See "Resource lifetime" in
/// docs/design.md.
/// </summary>
internal sealed unsafe class UploadQueue(VulkanContext context)
{
    private readonly record struct Pending(GpuBuffer Staging, GpuBuffer Buffer);

    private readonly List<Pending> _pending = [];

    public void Add(GpuBuffer staging, GpuBuffer target) => _pending.Add(new Pending(staging, target));

    /// <summary>
    /// Drops a buffer's waiting copy, if it has one. A buffer destroyed before its copy
    /// rides a frame must never be copied into, since it could be freed while the copy runs.
    /// </summary>
    public void Cancel(GpuBuffer target)
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var upload = _pending[i];
            if (upload.Buffer == target)
            {
                // Nothing has read the staging buffer yet, so it can go right away.
                upload.Staging.Dispose();
                _pending.RemoveAt(i);
            }
        }
    }

    /// <summary>Whether a copy into this buffer is still waiting to be recorded. Scans the queue.</summary>
    public bool IsPending(GpuBuffer target)
    {
        foreach (var upload in _pending)
        {
            if (upload.Buffer == target)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Records every waiting copy and hands the staging buffers to <paramref name="retire"/>,
    /// which must dispose them once the command buffer has run. Allocates nothing.
    /// </summary>
    public void Record(CommandBuffer cmd, List<IDisposable> retire)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        foreach (var upload in _pending)
        {
            upload.Buffer.RecordUpload(cmd, upload.Staging);
            retire.Add(upload.Staging);
        }

        RecordBufferBarrier(cmd);
        _pending.Clear();
    }

    // Makes the copied meshes' bytes visible to the draws that read them as vertices and indices.
    private void RecordBufferBarrier(CommandBuffer cmd)
    {
        var stages = PipelineStageFlags2.VertexInputBit;
        var access = AccessFlags2.VertexAttributeReadBit | AccessFlags2.IndexReadBit;

        // Where the device can trace, a mesh's bytes are also read by the build of its acceleration structure, and
        // by tracing shaders, which fetch a hit's vertices and indices through their buffer addresses.
        if (context.CanTrace)
        {
            stages |= PipelineStageFlags2.AccelerationStructureBuildBitKhr | RayTracing.TraceStages;
            access |= AccessFlags2.ShaderReadBit | AccessFlags2.ShaderStorageReadBit;
        }

        context.Api.MemoryBarrier(cmd, (PipelineStageFlags2.AllTransferBit, AccessFlags2.TransferWriteBit), (stages, access));
    }

    /// <summary>Runs every waiting copy now and waits for it. For paths that record their own work.</summary>
    public void Flush()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var retired = new List<IDisposable>();
        context.SubmitAndWait(cmd => Record(cmd, retired));
        foreach (var staging in retired)
        {
            staging.Dispose();
        }
    }

    /// <summary>Drops waiting copies without running them. For shutdown only.</summary>
    public void Discard()
    {
        foreach (var upload in _pending)
        {
            upload.Staging.Dispose();
        }

        _pending.Clear();
    }
}
