using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// Hands what <see cref="ItemReads"/> read to the GPU, on the main thread, and frees it when the content unloads the
/// item. Generated meshes share a material for each surface; surface shaders named by cooked models are made once for
/// each name.
/// </summary>
internal sealed class ItemUploads(Renderer renderer, UploadedItems items)
{
    /// <summary>The materials of generated meshes without textures of their own, one for each surface.</summary>
    private readonly SharedMaterials _meshMaterials = new(renderer.Assets.DestroyMaterial);

    /// <summary>Surface shaders named by cooked models, made once for each name and kept for the renderer's life.</summary>
    private readonly Dictionary<string, SurfaceShaderHandle> _modelShaders = items.Shaders.OnModels;

    /// <summary>The renderers of the inner games whose pictures are uploaded, which share this renderer's device.</summary>
    public InnerScenes Inner { get; } = new(renderer);

    public ItemOnGpu Upload(object prepared, Content content) => prepared switch
    {
        ModelData model => OnGpu(renderer.Assets.CreateModel(model), model),
        PreparedModel model => UploadModel(model),
        PreparedShader shader => new ShaderOnGpu(
            items.Shaders.Named[shader.Name] = renderer.Assets.CreateSurfaceShader(
                shader.Spirv, shader.Name + ".frag", shader.Vertex, shader.Mirror, shader.Shadow)),
        PreparedMesh(var mesh, var owned) => UploadMesh(mesh, owned, content),
        DynamicMesh mesh => UploadDynamic(mesh, content),
        UnloadedItem => ItemLetGo.Instance,
        _ => UploadImage(prepared),
    };

    /// <summary>Uploads a texture, a texture array, a sky's picture or a colour table.</summary>
    private ItemOnGpu UploadImage(object prepared) => prepared switch
    {
        TextureData texture => new TextureOnGpu(renderer.Assets.CreateTexture(texture)),
        PreparedPicture picture => new TextureOnGpu(renderer.Assets.CreatePicture(picture.Width, picture.Height)),
        PreparedInner inner => Inner.Upload(inner.Game),
        TextureData[] layers => new TextureArrayOnGpu(renderer.Assets.CreateTextureArray(layers)),
        SkyImageData sky => new SkyOnGpu(renderer.CreateSkyImage(sky)),
        ColorLutData lut => new LutOnGpu(renderer.Luts.Create(lut)),
        _ => throw new InvalidOperationException($"Content can't upload a {prepared.GetType().Name}."),
    };

    /// <summary>
    /// Frees what each item the content let go of made, then hands their slots back to the content, so later items
    /// can take them.
    /// </summary>
    public void UnloadPending(Content content)
    {
        foreach (int index in content.Store.Slots.PendingUnloads)
        {
            if (items.Take(index, content) is { } loaded)
            {
                Destroy(loaded);
            }
        }

        content.Store.Slots.ReleasePendingUnloads();
    }

    /// <summary>
    /// Uploads a model whose materials use surface shaders. A shader is made once for each name and
    /// kept for the renderer's life, as shaders named through <see cref="Content.Shader"/> are. The
    /// textures are the model's own, since destroying a model frees every texture its materials name.
    /// </summary>
    private ModelOnGpu UploadModel(PreparedModel prepared)
    {
        foreach (var (name, spirv) in prepared.Shaders)
        {
            if (!_modelShaders.ContainsKey(name))
            {
                _modelShaders[name] = renderer.Assets.CreateSurfaceShader(spirv, name + ".frag", prepared.VertexParts.GetValueOrDefault(name));
            }
        }

        var texture = MadeOnFirstUse(prepared.Textures);
        var model = prepared.Model;
        var parts = renderer.Assets.CreateModel(model, (index, material) =>
        {
            if (model.ShaderOf(index) is not { } shader)
            {
                return material;
            }

            material.Custom.Shader = _modelShaders[shader.Name];
            for (int i = 0; i < shader.Parameters.Length; i++)
            {
                material.Custom.Parameters[i] = shader.Parameters[i];
            }

            for (int i = 0; i < shader.Textures.Length; i++)
            {
                material.Custom.Textures[i] = texture(shader.Textures[i]);
            }

            return material;
        });
        return OnGpu(parts, model);
    }

    private static ModelOnGpu OnGpu(DrawItem[] parts, ModelData model) =>
        new(parts, null, null, model.Skeleton?.Count ?? 0) { Morphs = model.Morphs?.Names ?? [] };

    /// <summary>
    /// A model's textures by name, each made the first time a material that's made names it, since one that no made
    /// material names is never freed.
    /// </summary>
    private Func<string, TextureHandle> MadeOnFirstUse(Dictionary<string, TextureData> sources)
    {
        var made = new Dictionary<string, TextureHandle>();
        return name =>
        {
            if (!made.TryGetValue(name, out var handle))
            {
                handle = renderer.Assets.CreateTexture(sources[name]);
                made[name] = handle;
            }

            return handle;
        };
    }

    /// <summary>
    /// A generated mesh's material, built from what its surface named. Meshes with the same surface share one; a mesh
    /// with its own texture gets its own.
    /// </summary>
    private ModelOnGpu UploadMesh(GeneratedMesh mesh, TextureData? owned, Content content)
    {
        var surface = mesh.Surface;
        RequireChannels(surface, mesh.Channels is not null, "Give it GeneratedMesh.Channels.", content);

        TextureHandle? ownedTexture = owned is null ? null : renderer.Assets.CreateTexture(owned);
        if (ownedTexture is not null || !_meshMaterials.TryShare(surface, out var handle))
        {
            handle = renderer.Assets.CreateMaterial(MeshMaterial(surface, ownedTexture, content));
            if (ownedTexture is null)
            {
                _meshMaterials.Add(surface, handle);
            }
        }

        try
        {
            var part = renderer.Assets.CreateDrawItem(mesh.Vertices, mesh.Indices, handle, mesh.Simplify, mesh.Channels);
            return new ModelOnGpu([part], handle, ownedTexture);
        }
        catch when (ownedTexture is null)
        {
            _meshMaterials.Release(handle);
            throw;
        }
    }

    /// <summary>
    /// A dynamic mesh's draw, sharing the material of its surface as a generated mesh does, with room for what has
    /// been written so far and its triangles sent at once.
    /// </summary>
    private ModelOnGpu UploadDynamic(DynamicMesh mesh, Content content)
    {
        var surface = mesh.Surface;
        RequireChannels(surface, mesh.HasChannels, "Make it with channels: true.", content);
        if (!_meshMaterials.TryShare(surface, out var handle))
        {
            handle = renderer.Assets.CreateMaterial(MeshMaterial(surface, null, content));
            _meshMaterials.Add(surface, handle);
        }

        DrawItem? made = null;
        try
        {
            var draw = renderer.Assets.CreateDynamicDrawItem(
                handle, Math.Max(mesh.VertexCount, MinDynamicVertices), Math.Max(mesh.IndexCount, MinDynamicIndices), mesh.HasChannels);
            made = draw;
            var model = new ModelOnGpu([draw], handle, null);
            Send(mesh, model);
            return model;
        }
        catch
        {
            if (made is { } draw)
            {
                renderer.Assets.DestroyMesh(draw.Mesh);
            }

            _meshMaterials.Release(handle);
            throw;
        }
    }

    // The room a dynamic mesh starts with when it's uploaded before its first write: one sprite's quad, and its
    // buffers grow from there.
    private const int MinDynamicVertices = 4;
    private const int MinDynamicIndices = 6;

    /// <summary>
    /// Sends each dynamic mesh's latest write to the GPU, before the frame's draws are made. A mesh not yet uploaded is
    /// uploaded now, with its triangles.
    /// </summary>
    public void SendDynamicMeshes(Content content)
    {
        foreach (var mesh in content.Models.DynamicMeshes)
        {
            // A mesh whose surface hasn't arrived isn't uploaded yet, so its write waits, and goes with the upload.
            if (mesh.Unsent && items.Require<ModelOnGpu>(mesh.Model.Index, content) is { Parts.Length: > 0 } model)
            {
                Send(mesh, model);
            }
        }
    }

    // Writes a dynamic mesh's triangles into its draw, which may move it to bigger buffers.
    private void Send(DynamicMesh mesh, ModelOnGpu model)
    {
        if (!mesh.Unsent)
        {
            return;
        }

        renderer.Assets.WriteDynamicDrawItem(ref model.Parts[0], mesh.Vertices, mesh.Indices, mesh.Channels);
        mesh.Unsent = false;
    }

    // Throws when a mesh's surface shader reads channels, by including channels.glsl, and the mesh has none.
    private void RequireChannels(Surface surface, bool hasChannels, string fix, Content content)
    {
        if (!hasChannels && surface.Shader is { } shader
            && items.Require<ShaderOnGpu>(shader.Fragment.Index, content).Handle.ReadsChannels)
        {
            throw new InvalidOperationException(
                $"The mesh's surface shader reads channels, by including channels.glsl, but the mesh has none. {fix}");
        }
    }

    /// <summary>The material a generated mesh draws with: its surface's values, textures and shader.</summary>
    private Material MeshMaterial(Surface surface, TextureHandle? ownedTexture, Content content)
    {
        var material = SurfaceMaterials.MaterialOf(surface) with
        {
            Textures = TexturesOf(surface, ownedTexture, content),

            // The texture multiplies the glow, so one with no glow of its own shows as it is.
            Emissive = surface.EmissiveTexture is not null && surface.Emissive == Vector3.Zero ? Vector3.One : surface.Emissive,
            Height = new MaterialHeight { Texture = items.TextureFor(surface.Height?.Map, content), Depth = surface.Height?.Depth ?? 0f },
            Detail = new MaterialDetail
            {
                Color = items.TextureFor(surface.Detail?.ColorTexture, content),
                Normal = items.TextureFor(surface.Detail?.NormalTexture, content),
                Scale = (surface.Detail ?? new DetailMap()).Scale,
            },
            Toon = surface.Toon is { } toon
                ? new ToonShading { Steps = toon.Steps, Ramp = items.TextureFor(toon.Ramp, content), Rim = toon.Rim }
                : null,
            Subsurface = surface.Subsurface,
            Custom = new CustomSurface
            {
                Shader = surface.Shader is { } shader ? items.Require<ShaderOnGpu>(shader.Fragment.Index, content).Handle : null,
            },
        };
        var custom = surface.Shader ?? new SurfaceShader(default);
        custom.Parameters.CopyTo(material.Custom.Parameters);
        for (int i = 0; i < custom.Textures.Length; i++)
        {
            material.Custom.Textures[i] = items.TextureFor(custom.Textures[i], content);
        }

        for (int i = 0; i < custom.Arrays.Length; i++)
        {
            material.Custom.Arrays[i] = items.Require<TextureArrayOnGpu>(custom.Arrays[i].Index, content).Handle;
        }

        return material;
    }

    /// <summary>A generated mesh's texture maps: its own colour texture when it has one, or its surface's.</summary>
    private MaterialTextures TexturesOf(Surface surface, TextureHandle? ownedTexture, Content content) => new()
    {
        BaseColor = ownedTexture ?? items.TextureFor(surface.ColorTexture, content),
        Normal = items.TextureFor(surface.NormalTexture, content),
        Surface = items.TextureFor(surface.SurfaceTexture, content),
        Emissive = items.TextureFor(surface.EmissiveTexture, content),
        Occlusion = items.TextureFor(surface.Occlusion?.Map, content),
    };

    /// <summary>Frees what an item made. A model from a file owns its materials and textures; a generated mesh owns one of each.</summary>
    private void Destroy(ItemOnGpu loaded)
    {
        switch (loaded)
        {
            case ModelOnGpu { Material: { } material } generated:
                renderer.Assets.DestroyMesh(generated.Parts[0].Mesh);
                if (generated.OwnedTexture is { } owned)
                {
                    renderer.Assets.DestroyMaterial(material);
                    renderer.Assets.DestroyTexture(owned);
                }
                else
                {
                    _meshMaterials.Release(material);
                }

                break;
            case ModelOnGpu model:
                renderer.Assets.DestroyModel(model.Parts);
                break;
            case TextureOnGpu texture:
                if (texture.Drawer is { } drawer)
                {
                    Inner.Remove(drawer);
                }

                renderer.Assets.DestroyTexture(texture.Handle);
                break;
            case LutOnGpu lut:
                renderer.Luts.Destroy(lut.Handle);
                break;
            case ItemLetGo:
                break;
            default:
                throw new InvalidOperationException($"Content can't unload a {loaded.GetType().Name}.");
        }
    }
}
