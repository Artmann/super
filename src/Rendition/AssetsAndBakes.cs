using Rendition.Vulkan;

namespace Rendition;

/// <summary>Makes the renderer's assets and bakes, which lean on each other.</summary>
internal static class AssetsAndBakes
{
    /// <summary>
    /// Makes the bakes' parts, where bakes are read from, the chunk bakes on the GPU, the frame's baked areas, the
    /// jobs that bake and the bakes made in the background, and the assets, which stop the background bake when it
    /// reads what they let go. The <paramref name="history"/> under auto is told when Direct3D 12 can't make a shader the
    /// game makes while it plays, so the next start stays on Vulkan.
    /// </summary>
    public static (RendererBaking Baking, RendererAssets Assets) Make(FrameParts parts, BackendHistory? history)
    {
        var (stores, sky, stages) = (parts.SceneStores, parts.SceneLighting.EnvironmentSky, parts.FrameStages);
        var (resources, retired) = (stores.Resources, stores.Retired);

        // The space bake needs the textures, and the textures need the background bake made from it. Before it is
        // made there is no bake to stop.
        BackgroundBakes? background = null;
        void StopBakesThat(Func<BakeJob, bool> reads) => background?.StopIfReads(reads);
        var textures = new TextureAssets(stores, StopBakesThat, stages.FinishStage, parts.FrameTargets.Pictures);

        // Bakes are asked through this, so a bake that can't be read counts as missing until the store reloads.
        var readableBakes = new ReadableBakes();
        var chunkPool = new ChunkBakePool(stores.Gpu, resources, ChunkBakePool.ChunkUploadBudget, readableBakes.ChunkUnreadable);
        var areaInputs = new AreaInputs(stores.Meshes.PartBounds, () => sky.Hash);
        // A device with no material table holds the lightmap pages as layers of arrays, which it binds by name.
        var layered = resources.Baked is { } baked
            ? new SpaceBake.LayeredPages(layers => textures.CreateArray(layers), textures.DestroyArray, baked)
            : null;
        var spaceBake = new SpaceBake(readableBakes, data => textures.Create(data, TextureEdges.Clamp), textures.Destroy, layered);
        var frameBakes = new FrameBakes(readableBakes, chunkPool, retired, areaInputs, spaceBake, drawsChunks: layered is null);
        // Baking traces rays through Vulkan; on another device bakes are only read. A browser build knows it has no
        // Vulkan, so its trimmer drops the bakers.
        BakeJobs? bakeJobs = null;
        if (!OperatingSystem.IsBrowser() && stores.Vulkan is { } vulkan)
        {
            bakeJobs = new BakeJobs(vulkan.Context, new PreparedBakers((vulkan.Context, vulkan.Gpu), sky.Map, () => new Baker(vulkan.Context, stores)),
                stores.Meshes, resources, areaInputs);
            background = new BackgroundBakes(vulkan, stores.Ring, retired, bakeJobs,
                new BackgroundBakes.BakeWants(frameBakes.Resolver, readableBakes, areaInputs.Lights));
        }

        var baking = new RendererBaking((stores, sky), frameBakes, (bakeJobs, background, chunkPool));

        var assets = new RendererAssets(new MeshAssets(stores, StopBakesThat),
            textures, new MaterialAssets(stores, StopBakesThat, (stages.OpaqueStage.Pass, stages.BlendStage.Glass, stages.GameCompute, parts.SceneLighting.ShadowPass, parts.SceneLighting.Planar), textures, history));
        return (baking, assets);
    }
}
