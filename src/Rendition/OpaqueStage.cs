using System.Globalization;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// What the camera's opaque draws read besides the scene: the frame's instances, its bakes and relit chunks, the sky
/// they are relit by, where the draws stood last frame, and the view whose depth is drawn first, if any.
/// </summary>
internal readonly record struct OpaqueInputs(
    InstanceBuffer Instances, FrameBakes Bakes, SkySh Sky, MotionHistory Motion, int[] CameraChunks, DetailView? DepthFirst)
{
    /// <summary>The placed parts the camera can see, drawn with the first round.</summary>
    public ReadOnlyMemory<PlacedCopy> Placed { get; init; }
}

/// <summary>
/// Draws the camera's opaque draws and the decals into the G-buffer. The layer moves its targets for each pass and
/// leaves them resting ready to sample.
/// </summary>
internal sealed class OpaqueStage
{
    private readonly FrameRing _ring;
    private readonly MeshStore _meshes;
    private readonly ResourceTable _resources;
    private readonly FrameSwitches _switches;
    private readonly DecalPass _decalPass;
    private readonly DecalReads _windowDecals;

    public OpaqueStage(GpuDevice device, DescriptorKit kit, FrameRing ring, MeshStore meshes, (ResourceTable Resources, FrameSwitches Switches) parts)
    {
        _ring = ring;
        _meshes = meshes;
        _resources = parts.Resources;
        _switches = parts.Switches;
        _decalPass = new DecalPass(device, kit.FrameGroup, parts.Resources, FrameRing.Count);
        _windowDecals = new DecalReads(device, kit.Nearest);
        Pass = new GBufferPass(device, kit.FrameGroup, parts.Resources);
    }

    /// <summary>The G-buffer pass, which also keeps the surface shaders.</summary>
    public GBufferPass Pass { get; }

    /// <summary>
    /// Checks and packs the view's decals, or none when they're switched off. Throws for a decal
    /// that can't be drawn: too many, a box that can't be inverted, a weight outside 0 to 1 or a material that doesn't exist.
    /// </summary>
    public void PrepareDecals(in FrameView view)
    {
        ReadOnlySpan<DecalDraw> decals = _switches.Off.HasFlag(RenderEffects.Decals) ? [] : view.Extras.Decals;
        for (int i = 0; i < decals.Length; i++)
        {
            if (!_resources.Materials.IsLive(decals[i].Material))
            {
                throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture, $"Decal {i}'s material does not exist."), nameof(view));
            }
        }

        _decalPass.Prepare(decals);
    }

    /// <summary>Uploads the prepared decals for the frame's slot.</summary>
    public void UploadDecals() => _decalPass.Upload(_ring.Index);

    /// <summary>Points the window's decals at its targets' depth, their normals and the copy of them.</summary>
    public void WriteTargets(GBuffer targets) => WriteTargets(_windowDecals, targets);

    /// <summary>Points a view's decals at its targets' depth, their normals and the copy of them.</summary>
    public void WriteTargets(DecalReads reads, GBuffer targets) => _decalPass.WriteTargets(reads, targets.Depth.Id, targets.Normal.Id, targets.NormalCopy.Id);

    /// <summary>
    /// Draws the opaque draws and the decals, with what the draws read: where they stood last frame, the space's
    /// lightmaps and, for the camera's draws, which know their chunk, a relit chunk's bake. Draws that don't take
    /// decals, such as characters, are drawn after them, over what they laid.
    /// </summary>
    public void Record(CommandList list, GBuffer targets, BindGroupId frameSet, ReadOnlySpan<DrawItem> draws, in OpaqueInputs inputs)
    {
        var instances = inputs.Instances;
        ReadBakes(list, instances, (inputs.Bakes, inputs.Sky), inputs.CameraChunks);
        instances.History = inputs.Motion;
        RecordRounds(list, (targets, _windowDecals), frameSet,
            new SceneGeometry(draws, _meshes.MeshSlots, _meshes.DetailSlots, instances) { Placed = inputs.Placed }, inputs.DepthFirst);
        ForgetBakes(instances);
    }

    // The draws that take decals, the decals, unless reads is null, and then the draws that don't take them.
    private void RecordRounds(
        CommandList list, (GBuffer Targets, DecalReads? Reads) view, BindGroupId frameSet, in SceneGeometry scene, DetailView? depthFirst)
    {
        var targets = view.Targets;
        var decals = _decalPass.Count > 0 ? view.Reads : null;
        bool late = decals is not null && SceneDraws.AnyIn(scene.Draws, _resources, ScenePass.OpaqueAfterDecals);
        Pass.Record(list, targets, frameSet, scene, late ? ScenePass.OpaqueTakingDecals : ScenePass.Opaque, depthFirst);
        if (decals is not null)
        {
            RecordDecals(list, (targets, decals), frameSet);
        }

        if (late)
        {
            // Drawn over what the first round and the decals left, so where they stand in front of a decal they cover it.
            Pass.Record(list, targets, frameSet, new SceneGeometry(scene.Draws, _meshes.MeshSlots, _meshes.DetailSlots, scene.Instances), ScenePass.OpaqueAfterDecals);
        }
    }

    /// <summary>
    /// Draws a picture camera's opaque draws and the decals into its own targets through <paramref name="frameSet"/>, the
    /// frame group over its uniforms, with no decals when its reads are null. They read the bakes as the window's do. Where each stood last frame comes
    /// from <paramref name="inputs"/>' motion, the window's, which knows every draw of the frame wherever it is seen.
    /// </summary>
    public void RecordPicture(
        CommandList list, (GBuffer Targets, DecalReads? Decals) view, BindGroupId frameSet, PickedDraws draws,
        in (InstanceBuffer Instances, FrameBakes Bakes, SkySh Sky, MotionHistory Motion) inputs)
    {
        var instances = inputs.Instances;
        ReadBakes(list, instances, (inputs.Bakes, inputs.Sky), draws.Chunks);
        instances.History = inputs.Motion;
        RecordRounds(list, view, frameSet, new SceneGeometry(draws.Items, _meshes.MeshSlots, _meshes.DetailSlots, instances), depthFirst: null);
        ForgetBakes(instances);
    }

    // Points the instances at the space's lightmaps and, for draws that know their chunk, a relit chunk's bake.
    private static void ReadBakes(CommandList list, InstanceBuffer instances, (FrameBakes Bakes, SkySh Sky) from, int[] chunks)
    {
        // A chunk's bake is relit by the frame's sky and suns: its sky is projected first, for writeBaked.
        if (from.Bakes.Relight.Active)
        {
            from.Sky.Record(list);
            instances.Chunks = chunks;
            instances.ChunkLightmaps = from.Bakes.Relight.Lightmaps;
        }

        instances.Lightmaps = from.Bakes.SpaceLightmaps;
    }

    private static void ForgetBakes(InstanceBuffer instances)
    {
        instances.History = null;
        instances.Lightmaps = null;
        instances.Chunks = null;
        instances.ChunkLightmaps = null;
    }

    public void Dispose()
    {
        _windowDecals.Dispose();
        _decalPass.Dispose();
        Pass.Dispose();
    }

    /// <summary>
    /// Lays the prepared decals onto the G-buffer just drawn. Those that change the
    /// normals read the normal target while writing it, so it is copied first and they read the copy.
    /// </summary>
    private void RecordDecals(CommandList list, (GBuffer Targets, DecalReads Reads) view, BindGroupId frameSet)
    {
        var targets = view.Targets;
        if (!_decalPass.ColorOnly)
        {
            list.Copy(HistoryCopier.Whole(targets.Normal, targets.Extent), HistoryCopier.Whole(targets.NormalCopy, targets.Extent));
        }

        _decalPass.Record(list, view, frameSet, _ring.Index);
    }
}
