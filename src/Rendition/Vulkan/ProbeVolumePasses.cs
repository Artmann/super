using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// One atlas layer's cells to make uncaptured: the layer's box runs from <paramref name="Origin"/> for
/// <paramref name="Counts"/> cells, and the cells to clear are those in the slab from <paramref name="SlabStart"/> for
/// <paramref name="SlabCount"/> along any axis. A slab with no cells is (0, 0).
/// </summary>
internal readonly record struct ProbeInvalidation(int Layer, Int3 Origin, Int3 Counts, Int3 SlabStart, Int3 SlabCount);

/// <summary>
/// The light probes' compute passes, run through the GPU layer: probe_fold.comp folds a probe's six faces into a
/// staging slot, probe_blend.comp blends staging slots with the atlases, back into the slots, probe_store.comp writes
/// the blended slots into the atlases, and probe_invalidate.comp makes a slab of cells uncaptured. The blend is two
/// dispatches because WebGPU reads and writes no rgba16float storage in one shader without texture-formats-tier2. The
/// layer's barriers order them against each other and against the draws that read the atlases. Without
/// <c>supported</c> there are no pipelines, and nothing may be recorded.
/// </summary>
internal sealed class ProbeVolumePasses : IDisposable
{
    /// <summary>The fold's workgroups for each probe: one for the irradiance tile and three for the depth tile. Must match FOLD_GROUPS in Shaders/probe_fold.comp.</summary>
    private const int FoldGroups = 4;

    /// <summary>Must match the Fold block in Shaders/probe_fold.comp.</summary>
    private struct FoldConstants
    {
        public int FirstSlot;
        public float MaxDistance;
        public float EnvironmentIntensity;
        public int Strip;
    }

    /// <summary>Must match the Blend block in Shaders/probe_blend.comp.</summary>
    private struct BlendConstants
    {
        public float Alpha;
        public int Count;
        public float Snap;
    }

    /// <summary>Must match the Store block in Shaders/probe_store.comp.</summary>
    private struct StoreConstants
    {
        public int Count;
    }

    /// <summary>Must match the Invalidate block in Shaders/probe_invalidate.comp, whose four ivec4s each end in a w.</summary>
    private struct InvalidateConstants
    {
        public int OriginX, OriginY, OriginZ, Layer;
        public int CountX, CountY, CountZ, Total;
        public int StartX, StartY, StartZ, StartW;
        public int SlabX, SlabY, SlabZ, SlabW;
    }

    private readonly (SamplerId Sampler, ViewId View) _sky;
    private readonly (ComputePass Fold, ComputePass Blend, ComputePass Store, ComputePass Invalidate)? _passes;
    // The blend and the store have a group for each frame in flight, as each frame writes its own ids.
    private readonly (ImageGroup Fold, ImageGroup[] Blend, ImageGroup[] Store, ImageGroup Invalidate) _groups;
    // The fold's group reading the faces' strip, made where the faces have one.
    private readonly ImageGroup _foldStrip;
    private readonly CommandList _commands = new();

    /// <summary>The passes, reading <paramref name="sky"/>'s sharpest level where a probe saw nothing.</summary>
    public ProbeVolumePasses(GpuDevice gpu, ViewId sky, bool supported)
    {
        _sky = (gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear)), sky);

        // The fold reads the faces texel by texel.
        var faces = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        // The blend reads the atlases texel by texel too.
        _groups = (new ImageGroup(gpu, faces), PerFrame(gpu, faces), PerFrame(gpu, faces), new ImageGroup(gpu, faces));
        _foldStrip = new ImageGroup(gpu, faces);
        if (supported)
        {
            _passes = (new ComputePass(gpu, "probe_fold.comp"), new ComputePass(gpu, "probe_blend.comp"),
                new ComputePass(gpu, "probe_store.comp"), new ComputePass(gpu, "probe_invalidate.comp"));
        }
    }

    private static ImageGroup[] PerFrame(GpuDevice gpu, SamplerId sampler) =>
        [.. Enumerable.Range(0, FrameRing.Count).Select(_ => new ImageGroup(gpu, sampler))];

    /// <summary>
    /// Points the passes at the faces the fold reads, and their <paramref name="strip"/> where they have one, and the
    /// atlases, staging slots and ids they use. The GPU must have finished every pass recorded before.
    /// </summary>
    public void PointAt(ProbeVolumeAtlases atlases, ViewId faces, ViewId? strip)
    {
        var passes = _passes ?? throw new InvalidOperationException("This GPU can't update the probes.");
        var staging = atlases.Staging;

        var irradiance = new GroupImage("irradianceAtlas", atlases.IrradianceView, Use: GroupImageUse.Written);
        var sky = new GroupImage("sky", _sky.View, _sky.Sampler);
        _groups.Fold.Make(passes.Fold.Pipeline, 0, [("faces", faces), sky], [("StagingTiles", staging)]);
        if (strip is { } stripView)
        {
            _foldStrip.Make(passes.Fold.Pipeline, 0, [("faces", stripView), sky], [("StagingTiles", staging)]);
        }
        GroupImage[] readAtlases =
        [
            new GroupImage("irradianceAtlas", atlases.IrradianceView, Use: GroupImageUse.Stored),
            new GroupImage("depthAtlas", atlases.DepthView, Use: GroupImageUse.Stored),
        ];
        GroupImage[] writtenAtlases = [irradiance, new GroupImage("depthAtlas", atlases.DepthView, Use: GroupImageUse.Written)];
        for (int frame = 0; frame < _groups.Blend.Length; frame++)
        {
            (string, BufferId)[] buffers = [("StagingTiles", staging), ("BatchIds", atlases.Ids[frame])];
            _groups.Blend[frame].Make(passes.Blend.Pipeline, 0, readAtlases, buffers);
            _groups.Store[frame].Make(passes.Store.Pipeline, 0, writtenAtlases, buffers);
        }
        _groups.Invalidate.Make(passes.Invalidate.Pipeline, 0, [irradiance]);
    }

    /// <summary>
    /// An emptied list of the passes' own, for work recorded outside a frame and played into a command buffer.
    /// </summary>
    public CommandList Scratch()
    {
        _commands.Reset();
        return _commands;
    }

    /// <summary>
    /// Folds the six faces of each of the <paramref name="slots"/> into the same staging slots, with distances stopping
    /// at <paramref name="maxDistance"/>. One dispatch folds them all side by side; a dispatch a slot would run one
    /// after another, as each writes the staging buffer. <paramref name="strip"/> reads them from the faces' strip
    /// instead of their layers.
    /// </summary>
    public void RecordFold(CommandList list, (int First, int Count) slots, float maxDistance, float environmentIntensity, bool strip)
    {
        var constants = new FoldConstants
        {
            FirstSlot = slots.First, MaxDistance = maxDistance, EnvironmentIntensity = environmentIntensity, Strip = strip ? 1 : 0,
        };
        var group = strip ? _foldStrip : _groups.Fold;
        Dispatch(list, (_passes!.Value.Fold, group), MemoryMarshal.AsBytes(new ReadOnlySpan<FoldConstants>(in constants)), slots.Count * FoldGroups);
    }

    /// <summary>Makes uncaptured the cells of a slab of one layer, <paramref name="total"/> cells in the layer's box.</summary>
    public void RecordInvalidate(CommandList list, in ProbeInvalidation cells, int total)
    {
        var constants = new InvalidateConstants
        {
            OriginX = cells.Origin.X, OriginY = cells.Origin.Y, OriginZ = cells.Origin.Z, Layer = cells.Layer,
            CountX = cells.Counts.X, CountY = cells.Counts.Y, CountZ = cells.Counts.Z, Total = total,
            StartX = cells.SlabStart.X, StartY = cells.SlabStart.Y, StartZ = cells.SlabStart.Z, StartW = 0,
            SlabX = cells.SlabCount.X, SlabY = cells.SlabCount.Y, SlabZ = cells.SlabCount.Z, SlabW = 0,
        };
        Dispatch(list, (_passes!.Value.Invalidate, _groups.Invalidate),
            MemoryMarshal.AsBytes(new ReadOnlySpan<InvalidateConstants>(in constants)), (total + 63) / 64);
    }

    /// <summary>
    /// Blends the first <paramref name="count"/> staging slots into the probes frame <paramref name="frame"/>'s ids name,
    /// leaving the blended tiles in the slots.
    /// </summary>
    public void RecordBlend(CommandList list, int frame, int count, float alpha, float snap)
    {
        var blend = new BlendConstants { Alpha = alpha, Count = count, Snap = snap };
        Dispatch(list, (_passes!.Value.Blend, _groups.Blend[frame]), MemoryMarshal.AsBytes(new ReadOnlySpan<BlendConstants>(in blend)), count);
        var store = new StoreConstants { Count = count };
        Dispatch(list, (_passes.Value.Store, _groups.Store[frame]), MemoryMarshal.AsBytes(new ReadOnlySpan<StoreConstants>(in store)), count);
    }

    public void Dispose()
    {
        _groups.Fold.Dispose();
        _foldStrip.Dispose();
        Array.ForEach(_groups.Blend, group => group.Dispose());
        Array.ForEach(_groups.Store, group => group.Dispose());
        _groups.Invalidate.Dispose();
        if (_passes is { } passes)
        {
            passes.Fold.Dispose();
            passes.Blend.Dispose();
            passes.Store.Dispose();
            passes.Invalidate.Dispose();
        }
    }

    private static void Dispatch(CommandList list, (ComputePass Pass, ImageGroup Group) pass, ReadOnlySpan<byte> constants, int groups) =>
        pass.Pass.Record(list, [pass.Group.Id], constants, (groups, 1, 1));
}
