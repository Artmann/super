using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The renderer's materials and surface shaders: checked before they're made or changed, and let go of two frames
/// after they're destroyed, along with the structures rays are traced through that name them. Part of
/// <see cref="RendererAssets"/>.
/// </summary>
internal sealed class MaterialAssets(
    SceneStores stores,
    Action<Func<BakeJob, bool>> stopBakesThat,
    (GBufferPass Opaque, TransparentPass Glass, FrameComputeStage? Compute, ShadowPass Shadows, PlanarStage Planar) shaders,
    TextureAssets textures,
    BackendHistory? history)
{
    /// <summary>See <see cref="RendererAssets.CreateMaterial"/>.</summary>
    public MaterialHandle Create(in Material material)
    {
        MaterialChecks.Check(material, stores.Resources, shaders.Opaque.ShaderCount, shaders.Glass.Shaders.Count);
        return stores.Resources.Materials.Add(material);
    }

    /// <summary>See <see cref="RendererAssets.UpdateMaterial"/>.</summary>
    public void Update(MaterialHandle handle, in Material material)
    {
        MaterialChecks.Check(material, stores.Resources, shaders.Opaque.ShaderCount, shaders.Glass.Shaders.Count);
        var materials = stores.Resources.Materials;
        // A destroyed material's structures are already gone, so only a live one is checked.
        bool traced = stores.Tracing is not null && materials.IsLive(handle);
        var opaqueBefore = traced ? TraceEncoding.GeometryFlagsFor(materials[handle].Cutouts, materials[handle].Flags) : default;
        materials.Update(handle, material);
        if (traced && TraceEncoding.GeometryFlagsFor(materials[handle].Cutouts, materials[handle].Flags) != opaqueBefore)
        {
            // Structures bake each part's opaque flag in, so ones drawn in this material are rebuilt when next traced.
            // A background bake's held top level still points at the old ones, so it stops first.
            stopBakesThat(job => job.Area.Uses(handle));
            stores.Tracing!.ForgetMaterial(handle);
        }
    }

    /// <summary>See <see cref="RendererAssets.DestroyMaterial"/>.</summary>
    public void Destroy(MaterialHandle material)
    {
        if (!stores.Resources.Materials.IsLive(material))
        {
            throw new ArgumentException("The material does not exist.", nameof(material));
        }

        QueueDestroy(material.Index);
    }

    /// <summary>
    /// Destroys the materials of a model's parts and the textures they name, passing over parts that share a material
    /// or whose material is already gone.
    /// </summary>
    public void DestroyOfParts(ReadOnlySpan<DrawItem> parts)
    {
        foreach (ref readonly var part in parts)
        {
            if (!stores.Resources.Materials.IsLive(part.Material))
            {
                continue;
            }

            foreach (int texture in stores.Resources.Materials.Slots.TexturesOf(part.Material))
            {
                textures.DestroyIfLive(texture);
            }

            QueueDestroy(part.Material.Index);
        }
    }

    /// <summary>
    /// See <see cref="RendererAssets.CreateSurfaceShader"/>. A shader Direct3D 12 can't make, as for one made while the
    /// game plays, which has no DXIL built from it, keeps the game on Vulkan from the next start under
    /// <see cref="GpuBackend.Auto"/>, so it doesn't fail the same way on every start.
    /// </summary>
    public SurfaceShaderHandle CreateShader(byte[] spirv, string? name, SurfaceBuilds builds = default)
    {
        try
        {
            return MakeShader(spirv, name, builds);
        }
        catch (NotSupportedException e) when (stores.Gpu.Abilities.Info.Backend == GpuBackend.Direct3D12)
        {
            const string cant = "Direct3D 12 can't run surface shaders a game makes while it plays, such as material graphs";
            if (history is not null)
            {
                history.KeepOnVulkan("Direct3D 12 can't run the surface shaders it makes while it plays");
                throw new NotSupportedException($"{cant}, so the next start draws with Vulkan. {e.Message}", e);
            }

            throw new NotSupportedException($"{cant}; draw this game with Vulkan (--gpu vulkan). {e.Message}", e);
        }
    }

    private SurfaceShaderHandle MakeShader(byte[] spirv, string? name, SurfaceBuilds builds)
    {
        const uint spirvMagic = 0x07230203;
        if (spirv.Length < 20 || spirv.Length % sizeof(uint) != 0 || BitConverter.ToUInt32(spirv, 0) != spirvMagic)
        {
            throw new ArgumentException("This is not compiled SPIR-V code.", nameof(spirv));
        }

        if (name is not null && name.EndsWith(".transparent.frag", StringComparison.Ordinal))
        {
            if (builds.Mirror is not null)
            {
                throw new ArgumentException("A transparent surface shader can't have a mirror part.", nameof(builds));
            }

            if (builds.Shadow is not null)
            {
                throw new ArgumentException("A transparent surface shader can't have a shadow part.", nameof(builds));
            }

            return shaders.Glass.AddShader(spirv, name, builds.Vertex);
        }

        // The shadow maps and the planar reflection number their shaders as the G-buffer does, so theirs are made first
        // and added last: code that can't be built throws before any list has grown.
        var casters = shaders.Shadows.Casters.Make(builds.Vertex?.Shadow, builds.Shadow, name);
        var mirrored = shaders.Planar.Pipeline.Make(builds.Mirror, SurfaceMirrorNames.For(name), builds.Vertex is not null);
        var made = shaders.Opaque.AddShader(spirv, name, builds.Vertex);
        shaders.Shadows.Casters.Add(casters);
        shaders.Planar.Pipeline.Add(mirrored);
        return made with { CutsShadows = builds.Shadow is not null };
    }

    /// <summary>See <see cref="RendererAssets.ReloadShaders"/>.</summary>
    public int ReloadShaders(IReadOnlySet<string> names)
    {
        stores.ShadowWorld.Changed();
        shaders.Glass.Shaders.Reloaded(names);
        int kernels = shaders.Compute?.Reload(names) ?? 0;
        return kernels + (stores.Vulkan?.ReloadShaders(names) ?? 0);
    }

    private void QueueDestroy(int slot)
    {
        // The slot may go to a material with a different opaque flag, so no structure may keep using it, and a
        // background bake tracing those structures can't go on.
        stores.ShadowWorld.Changed();
        var material = new MaterialHandle(slot);
        stopBakesThat(job => job.Area.Uses(material));
        stores.Tracing?.ForgetMaterial(material);
        stores.Resources.Materials.MarkDying(slot);
        stores.Retired.AfterLastSubmitted.FreedMaterials.Add(slot);
    }
}

/// <summary>
/// The other builds of a surface shader, each null when it has none: its vertex part, and the shader built again for
/// the planar reflection and for the shadow maps.
/// </summary>
internal readonly record struct SurfaceBuilds(SurfaceVertexCode? Vertex, byte[]? Mirror, byte[]? Shadow);
