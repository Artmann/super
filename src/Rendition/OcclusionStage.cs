using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The ambient occlusion and the light bounced from the screen: the trace, the average over the last frames and the
/// blur, drawn through the GPU layer. See "Post-processing" in docs/design/post-processing.md.
/// </summary>
internal sealed unsafe class OcclusionStage : IDisposable
{
    private readonly GpuDevice _gpu;

    // One trace for each mix of its parts the frames ask for, at full resolution and below it, all laid out alike, so one
    // group of images binds to any.
    private readonly GroupLayoutId _traceLayout;
    private readonly PartPipelines<OcclusionParts, FullscreenPass> _aoPasses;
    private readonly PartPipelines<OcclusionParts, FullscreenPass> _aoSmallPasses;
    private readonly FullscreenPass _aoSteadyPass;
    private readonly FullscreenPass _aoBlurPass;
    private readonly SamplerId _linear;

    // The trace's images, and the blur's: across from the trace, then down.
    private readonly ImageGroup[] _groups;

    // The average's images and the blur's across from it, for each of the two pairs of targets the average writes.
    private readonly ImageGroup[] _steady;
    private readonly ImageGroup[] _steadyAcross;

    public OcclusionStage(GpuDevice gpu, DescriptorKit kit)
    {
        _linear = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var nearest = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        _groups = [.. Enumerable.Range(0, (int)Group.Count).Select(_ => new ImageGroup(gpu, nearest))];
        _steady = [new ImageGroup(gpu, nearest), new ImageGroup(gpu, nearest)];
        _steadyAcross = [new ImageGroup(gpu, nearest), new ImageGroup(gpu, nearest)];

        // Group 1 is each pass's own, laid out from its shader but for the trace's; the frame's set is lent.
        // The trace's images, one to a binding from 0, as ao.frag has them.
        _gpu = gpu;
        var trace = gpu.CreateGroupLayout(KitEntries.Textures(["depthTexture", "normalRoughnessAoTexture", "shadowDepthTexture", "historyTexture"]));
        _traceLayout = trace;
        var frameLayout = kit.FrameGroup;
        var bounce = gpu.Abilities.LightTargetFormat;
        PartPipelines<OcclusionParts, FullscreenPass> Traces(string shader, params GpuFormat[] formats) => new(
            kept => new FullscreenPass(gpu, shader, formats, layouts: [frameLayout, trace], overrides: OcclusionCuts.Constants(kept)),
            pass => pass.Dispose());
        _aoPasses = Traces("ao.frag", GBuffer.AoFormat, bounce);
        _aoSmallPasses = Traces("ao_small.frag", GBuffer.AoFormat, bounce, OcclusionTargets.DepthFormat, OcclusionTargets.NormalFormat);
        ReadOnlySpan<GroupLayoutId> layouts = [kit.FrameGroup, default];
        _aoBlurPass = new FullscreenPass(gpu, "ao_blur.frag", [GBuffer.AoFormat, bounce], layouts: layouts);
        _aoSteadyPass = new FullscreenPass(gpu, "ao_temporal.frag", [GBuffer.AoSteadyFormat, GBuffer.AoSteadyFormat], layouts: layouts);
    }

    private enum Group
    {
        Trace,
        Across,
        Down,
        Count,
    }

    /// <summary>
    /// Works out the ambient occlusion and the light bounced from the screen, from the G-buffer just drawn and last
    /// frame's picture, and takes their grain away, as two timed passes: the trace, and then the average over the last
    /// frames and the blur. Left out, the lighting pass reads neither, but it still binds the targets.
    /// </summary>
    public void Record(CommandList list, GBuffer targets, BindGroupId frameSet, RenderEffects off, GpuTimer timer)
    {
        var occlusion = targets.Occlusion;
        if (off.HasFlag(RenderEffects.AmbientOcclusion))
        {
            occlusion.HistoryReady = false;
            timer.Mark(list);
            timer.Mark(list);
            return;
        }

        int scale = occlusion.Scale;
        var frame = frameSet;

        // Averaged with the frames before, where there are any to keep, and that average kept for the next frame.
        bool averaged = !off.HasFlag(RenderEffects.OcclusionHistory);
        bool detailed = !off.HasFlag(RenderEffects.DetailedOcclusion);
        var constants = new AoConstants(scale, AoSlices(scale, averaged), AoOverheadTaps(scale, averaged && occlusion.HistoryReady),
            detailed ? DetailedSteps : PlainSteps);
        RecordTrace(list, occlusion, [frame, _groups[(int)Group.Trace].Id], OcclusionCuts.Kept(off), constants);
        timer.Mark(list);

        if (averaged)
        {
            RecordAverage(list, occlusion, frame, scale);
        }

        occlusion.HistoryReady = averaged;

        // Blurred across into a second pair of images, then down into the pair the lighting reads.
        var across = averaged ? _steadyAcross[occlusion.Steady] : _groups[(int)Group.Across];
        int normals = detailed ? 1 : 0;
        RecordBlur(list, [occlusion.AoAcross, occlusion.BounceAcross], [frame, across.Id], new AoBlurStep(1, 0, scale, normals));
        RecordBlur(list, [occlusion.AoBlurred, occlusion.BounceBlurred], [frame, _groups[(int)Group.Down].Id], new AoBlurStep(0, 1, scale, normals));
        timer.Mark(list);
    }

    /// <summary>
    /// Traces the occlusion and the bounce with the <paramref name="kept"/> parts, and below full resolution keeps the
    /// depth and normal of the pixels it traced for the passes after it.
    /// </summary>
    private void RecordTrace(CommandList list, OcclusionTargets occlusion, ReadOnlySpan<BindGroupId> groups, OcclusionParts kept, AoConstants constants)
    {
        var (ao, bounce) = (new ColorTarget(occlusion.Ao.Id, LoadOp.DontCare, default), new ColorTarget(occlusion.Bounce.Id, LoadOp.DontCare, default));
        var pushed = new ReadOnlySpan<byte>(&constants, sizeof(AoConstants));
        if (occlusion.Surface is { } surface)
        {
            _aoSmallPasses.For(kept).Record(list,
                [ao, bounce, new ColorTarget(surface.Depth.Id, LoadOp.DontCare, default), new ColorTarget(surface.Normal.Id, LoadOp.DontCare, default)],
                groups, pushed);
            return;
        }

        _aoPasses.For(kept).Record(list, [ao, bounce], groups, pushed);
    }

    /// <summary>
    /// Averages this frame's occlusion and bounce with the frames before, where the history still shows the same
    /// surface, into the pair of targets the last average didn't write, which leaves that one as the history.
    /// <paramref name="scale"/> is screen pixels per pixel of occlusion.
    /// </summary>
    private void RecordAverage(CommandList list, OcclusionTargets occlusion, BindGroupId frame, int scale)
    {
        int written = 1 - occlusion.Steady;
        var steady = new AoSteadyConstants(scale, occlusion.HistoryReady ? 1 : 0);
        _aoSteadyPass.Record(list, [new ColorTarget(occlusion.AoSteady[written].Id, LoadOp.DontCare, default), new ColorTarget(occlusion.BounceSteady[written].Id, LoadOp.DontCare, default)],
            [frame, _steady[written].Id], new ReadOnlySpan<byte>(&steady, sizeof(AoSteadyConstants)));
        occlusion.Steady = written;
    }

    /// <summary>
    /// One direction of the occlusion and bounce blur: <paramref name="step"/> is one pixel along it, and
    /// <paramref name="groups"/> the frame's set and then the group with the occlusion and bounce to blur.
    /// </summary>
    private void RecordBlur(CommandList list, ReadOnlySpan<RenderTarget> occlusionAndBounce, ReadOnlySpan<BindGroupId> groups, AoBlurStep step) =>
        _aoBlurPass.Record(list, [new ColorTarget(occlusionAndBounce[0].Id, LoadOp.DontCare, default), new ColorTarget(occlusionAndBounce[1].Id, LoadOp.DontCare, default)],
            groups, new ReadOnlySpan<byte>(&step, sizeof(AoBlurStep)));

    /// <summary>
    /// Points the trace, the average and the blur's two steps at the targets. Makes the bind groups again, so it must
    /// only be called while the GPU is idle.
    /// </summary>
    public void WriteSets(GBuffer targets, ViewId depth, ViewId normal, ViewId shadowDepth)
    {
        var occlusion = targets.Occlusion;
        _groups[(int)Group.Trace].Make(_traceLayout,
        [
            ("depthTexture", depth),
            ("normalRoughnessAoTexture", normal),
            ("shadowDepthTexture", shadowDepth),
            new GroupImage("historyTexture", targets.Picture.History.Id, _linear),
        ]);
        (ViewId Depth, ViewId Normal) traced = occlusion.Surface is { } surface ? (surface.Depth.Id, surface.Normal.Id) : (depth, normal);

        // The average that writes one pair of targets reads the other as its history.
        for (int written = 0; written < _steady.Length; written++)
        {
            int history = 1 - written;
            _steady[written].Make(_aoSteadyPass.Pipeline, 1,
            [
                ("occlusionTexture", occlusion.Ao.Id),
                ("bounceTexture", occlusion.Bounce.Id),
                ("occlusionHistory", occlusion.AoSteady[history].Id),
                ("bounceHistory", occlusion.BounceSteady[history].Id),
                ("depthTexture", depth),
                ("motionTexture", targets.Motion.Id),
                ("tracedDepthTexture", traced.Depth),
            ]);
            MakeBlur(_steadyAcross[written], (occlusion.AoSteady[written], occlusion.BounceSteady[written]), depth, traced);
        }

        MakeBlur(_groups[(int)Group.Across], (occlusion.Ao, occlusion.Bounce), depth, traced);
        MakeBlur(_groups[(int)Group.Down], (occlusion.AoAcross, occlusion.BounceAcross), depth, traced);
    }

    private void MakeBlur(ImageGroup group, (RenderTarget Occlusion, RenderTarget Bounce) blurred, ViewId depth, (ViewId Depth, ViewId Normal) traced) =>
        group.Make(_aoBlurPass.Pipeline, 1,
        [
            ("occlusionTexture", blurred.Occlusion.Id),
            ("bounceTexture", blurred.Bounce.Id),
            ("depthTexture", depth),
            ("tracedDepthTexture", traced.Depth),
            ("tracedNormalTexture", traced.Normal),
        ]);

    public void Dispose()
    {
        foreach (var group in (ImageGroup[])[.. _groups, .. _steady, .. _steadyAcross])
        {
            group.Dispose();
        }

        _aoBlurPass.Dispose();
        _aoSteadyPass.Dispose();
        _aoPasses.Dispose();
        _aoSmallPasses.Dispose();
        _gpu.Destroy(_traceLayout);
    }

    /// <summary>ao_blur.frag's constants: one pixel along the way a pass blurs, and screen pixels per pixel of occlusion.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AoBlurStep(int X, int Y, int Scale, int Normals);

    /// <summary>
    /// ao.frag's constants: screen pixels per pixel of occlusion, how many slices each pixel traces, and how many taps
    /// it takes of the shadow map for what stands overhead.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AoConstants(int Scale, int Slices, int OverheadTaps, int Steps);

    /// <summary>The occlusion's steps each way along a slice, with <see cref="RenderEffects.DetailedOcclusion"/> and without.</summary>
    private const int DetailedSteps = 8;
    private const int PlainSteps = 4;

    /// <summary>
    /// How many slices round a pixel the occlusion traces a frame. At full size with the frames averaged one does, a
    /// different way each frame, and the average gathers the turns. That is still twice the slices a screen pixel gets
    /// at half size, where each pixel traces two every fourth frame. Without the average, or below full size, two do.
    /// </summary>
    private static int AoSlices(int scale, bool averaged) => scale == 1 && averaged ? 1 : 2;

    /// <summary>
    /// How many taps of the shadow map a pixel takes a frame to see what stands over it, of the 8 points on its disc.
    /// Averaged with a history of the frames before, it takes 2 at full size and 4 below it, where a pixel is traced
    /// every fourth frame or less often, from a different part of the disc each frame, and the average gathers the
    /// rest. Without the average, or on the frame that starts its history, it takes all 8. Each must divide 8.
    /// </summary>
    internal static int AoOverheadTaps(int scale, bool gathered) => !gathered ? 8 : scale == 1 ? 2 : 4;

    /// <summary>ao_temporal.frag's constants: screen pixels per pixel of occlusion, and 1 when there is a history to read.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AoSteadyConstants(int Scale, int HistoryValid);
}
