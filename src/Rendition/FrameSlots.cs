using System.Numerics;
using Rendition.Passes;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>The frames that can be in flight at once, one for each slot of the <see cref="FrameRing"/>.</summary>
internal sealed unsafe class FrameSlots
{
    private readonly DescriptorKit _kit;
    private readonly GpuDevice _gpu;
    private readonly FrameSlot[] _slots = new FrameSlot[FrameRing.Count];
    private SharedSources _sources;

    public FrameSlots(DescriptorKit kit, GpuDevice gpu)
    {
        _kit = kit;
        _gpu = gpu;
        ShaderData = gpu.CreateBuffer(new BufferDescription(FrameShaderInputs.MaxDataBytes, BufferUsage.Storage | BufferUsage.CopyDestination));
        // Zeros until a frame gives its data, as an unset frame value reads.
        var zeros = new byte[64 * 1024];
        for (int offset = 0; offset < FrameShaderInputs.MaxDataBytes; offset += zeros.Length)
        {
            gpu.WriteBuffer(ShaderData, offset, zeros);
        }
        for (int i = 0; i < FrameRing.Count; i++)
        {
            _slots[i] = CreateFrame();
        }
    }

    public ref FrameSlot this[int slot] => ref _slots[slot];

    /// <summary>
    /// What the game's surface shaders read as <c>shaderFrameData</c>, in every slot's group. One buffer serves every
    /// slot, since only the GPU writes it, in the order the frames are recorded.
    /// </summary>
    public BufferId ShaderData { get; }

    /// <summary>The shadow atlas, read once with a depth comparison and once as plain depth, in every slot's group.</summary>
    public void WriteAtlas(ViewId atlas)
    {
        _sources.Atlas = atlas;
        RemakeAll();
    }

    /// <summary>The sky's projection, which relit chunks read, in every slot's group.</summary>
    public void WriteSkySh(SkySh skySh)
    {
        _sources.SkySh = skySh.Buffer;
        RemakeAll();
    }

    /// <summary>The volumetric fog's summed volume, or the texel that stands in until it's made, in every slot's group.</summary>
    public void WriteVolumetric(ViewId result)
    {
        _sources.Volumetric = result;
        RemakeAll();
    }

    /// <summary>
    /// The clouds' shadow map and their picture, or the texels that stand in until they're made, in every slot's group.
    /// </summary>
    public void WriteClouds(ViewId shadow, ViewId picture)
    {
        (_sources.CloudShadow, _sources.CloudPicture) = (shadow, picture);
        RemakeAll();
    }

    /// <summary>
    /// Empties this frame's model matrices for a frame of at most <paramref name="copies"/> draws, the first
    /// <paramref name="reserved"/> kept for placed copies, growing the buffers first if they won't fit and making the
    /// frame's group again over them. Must happen after the frame's fence and before its commands are recorded, since
    /// they bind the group.
    /// </summary>
    public void ResetInstances(ref FrameSlot frame, int copies, int reserved = 0)
    {
        if (frame.Instances.Reset(copies, reserved))
        {
            Remake(ref frame);
        }
    }

    /// <summary>
    /// Copies a frame's skin matrices to where the vertex shaders read them, and the meshes' <paramref name="morphs"/> when a mesh with them
    /// was made since the slot's last frame, growing the buffer first if they won't fit. Must happen after the frame's
    /// fence, since the buffer is written in place, and before its commands are recorded, since they bind the group.
    /// </summary>
    public void WriteBones(ref FrameSlot frame, ReadOnlySpan<Matrix4x4> bones, MorphTables morphs)
    {
        if (bones.Length > Renderer.MaxBones)
        {
            throw new ArgumentException($"A frame can have at most {Renderer.MaxBones} bone matrices, not {bones.Length}.", nameof(bones));
        }

        if (morphs.WriteTo(ref frame, _gpu))
        {
            Remake(ref frame);
        }

        frame.Bones.Write(0, bones);
    }

    public void Dispose()
    {
        foreach (ref var frame in _slots.AsSpan())
        {
            DestroyGroup(ref frame);
            _gpu.Destroy(frame.Clusters);
            frame.Dispose();
        }

        _gpu.Destroy(ShaderData);
    }

    // A buffer the CPU writes each frame, which the frame's shaders read.
    private CpuBuffer Create(long size, BufferUsage usage = BufferUsage.Storage) => CpuBuffer.Create(_gpu, size, usage);

    private FrameSlot CreateFrame()
    {
        var frame = new FrameSlot
        {
            Uniforms = Create(sizeof(FrameUniforms), BufferUsage.Uniform),
            OverheadUniforms = Create(sizeof(FrameUniforms), BufferUsage.Uniform),
            Bones = Create((long)MorphTables.First * sizeof(Matrix4x4)),
            Lights = Create(LocalLightShadows.CookieBytes + (long)LocalLight.MaxPerFrame * sizeof(GpuLocalLight)),
            ShadowTiles = Create((long)LocalLights.MaxTiles * sizeof(GpuShadowTile)),
            // Only the cluster pass writes the lists, so they stay on the GPU.
            Clusters = _gpu.CreateBuffer(new BufferDescription(LocalLights.ClusterBytes, BufferUsage.Storage)),
            Chunks = Create(ChunkRelight.HeaderBytes + (long)BakeFiles.MaxChunks * sizeof(GpuChunk)),
            ReflectionProbes = Create((long)ReflectionProbeOrder.MaxProbes * sizeof(GpuReflectionProbe)),
            Instances = new InstanceBuffer(_gpu),
        };
        return frame;
    }

    // Every slot's group, made again once all the textures it reads are known. Only while the GPU is idle, since a
    // frame in flight may still bind the old groups.
    private void RemakeAll()
    {
        if (!_sources.Complete)
        {
            return;
        }

        foreach (ref var frame in _slots.AsSpan())
        {
            Remake(ref frame);
        }
    }

    // The frame's group, as KitEntries.Frame lays it out, over the slot's buffers and the shared textures.
    private void Remake(ref FrameSlot frame)
    {
        DestroyGroup(ref frame);
        frame.Group = MakeGroup(frame, frame.Uniforms.Id, frame.Clusters);
        frame.OverheadGroup = MakeGroup(frame, frame.OverheadUniforms.Id, frame.Clusters);
        frame.GroupsMade++;
    }

    /// <summary>
    /// A frame group reading its uniforms and its light lists from the given buffers, and everything else from the slot
    /// and the shared textures. One made for another view, such as a picture camera's, is stale once the slot's
    /// <see cref="FrameSlot.GroupsMade"/> moves on.
    /// </summary>
    public BindGroupId MakeGroup(in FrameSlot frame, BufferId uniforms, BufferId clusters)
    {
        var (nearest, linear, shadow) = (_kit.Nearest, _kit.Linear, _kit.Shadow);
        return _gpu.CreateBindGroup(_kit.FrameGroup,
        [
            Bind.Buffer("frame", uniforms),
            Bind.Buffer("skin", frame.Bones.Id),
            Bind.Buffer("instances", frame.Instances.Models),
            Bind.Buffer("LocalLights", frame.Lights.Id),
            Bind.Buffer("ShadowTiles", frame.ShadowTiles.Id),
            Bind.Buffer("Clusters", clusters),
            Bind.Image("shadowAtlasCompare", _sources.Atlas, shadow),
            Bind.Image("shadowAtlasDepth", _sources.Atlas, nearest),
            Bind.Image("volumetricFogTexture", _sources.Volumetric, linear),
            Bind.Buffer("previousInstances", frame.Instances.Previous),
            Bind.Buffer("lightmapRects", frame.Instances.LightmapRects),
            Bind.Buffer("chunkData", frame.Chunks.Id),
            Bind.Buffer("skySh", _sources.SkySh),
            Bind.Buffer("ReflectionProbes", frame.ReflectionProbes.Id),
            Bind.Image("cloudShadowTexture", _sources.CloudShadow, linear),
            Bind.Image("cloudPictureTexture", _sources.CloudPicture, linear),
            Bind.Buffer("shaderData", ShaderData),
        ]);
    }

    private void DestroyGroup(ref FrameSlot frame)
    {
        if (frame.Group.Value != 0)
        {
            _gpu.Destroy(frame.Group);
            frame.Group = default;
        }

        if (frame.OverheadGroup.Value != 0)
        {
            _gpu.Destroy(frame.OverheadGroup);
            frame.OverheadGroup = default;
        }
    }

    // The textures and the buffer every slot's group shares, which the scene's lighting hands over once made.
    private struct SharedSources
    {
        public ViewId Atlas;
        public BufferId SkySh;
        public ViewId Volumetric;
        public ViewId CloudShadow;
        public ViewId CloudPicture;

        public readonly bool Complete =>
            Atlas.Value != 0 && SkySh.Value != 0 && Volumetric.Value != 0 && CloudShadow.Value != 0 && CloudPicture.Value != 0;
    }
}
