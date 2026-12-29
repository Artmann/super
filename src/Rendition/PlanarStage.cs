using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The planar reflection: the scene drawn again, at half the resolution, from the camera mirrored in one level plane,
/// cut off below it by <see cref="MirrorView"/>'s near plane, and halved into mips the lighting pass blurs it by. A
/// second layer keeps how high each surface stands over the plane, so the blur is sharp where a thing touches the
/// water. It draws the camera's solid surfaces through <see cref="MirrorPipeline"/>, lit as a reflection probe's
/// capture lights them; grass, clouds, glass, particles, decals, fog and the screen's effects are left out. While no
/// frame wants a mirror its <see cref="MirrorTargets"/> are a single texel. See "Planar reflections" in docs/design/lighting.md.
/// </summary>
internal sealed class PlanarStage : IDisposable
{
    private readonly GpuDevice _device;
    private readonly FrameSwitches _switches;
    private readonly (List<Mesh?> Meshes, List<PartDetail> Details) _scene;
    /// <summary>How the mirror draws, with a pipeline for each surface shader; see <see cref="MirrorPipeline.Make"/>.</summary>
    public MirrorPipeline Pipeline { get; }
    private MirrorTargets _targets;
    private bool _sourceTargets;
    private (MirrorView View, ReflectionPlane Plane, int Frames)? _lastCapture;

    // The frame's mirror and the plane it mirrors in, when it has one.
    private (MirrorView View, ReflectionPlane Plane, bool Refresh)? _mirror;

    // The camera's draws the mirror picked, the first _drawn of them.
    private DrawItem[] _draws = [];
    private int _drawn;

    public PlanarStage(GpuDevice device, DescriptorKit kit, ResourceTable resources, FrameSwitches switches,
        (List<Mesh?> Meshes, List<PartDetail> Details) scene)
    {
        _device = device;
        _switches = switches;
        _scene = scene;
        Pipeline = new MirrorPipeline(device, kit, resources);
        _targets = new MirrorTargets(device, new GpuExtent(1, 1));
    }

    /// <summary>The mirror's array of colour and height for lighting, and the colour view for transparent shaders.</summary>
    public (ViewId Layers, ViewId Color) Picture => (_targets.Id, _targets.LayerViews[0]);

    /// <summary>
    /// The height a frame mirrors at: its own plane, or with none the puddles' level while they're on, or null for no
    /// mirror, as when <see cref="RenderEffects.PlanarReflections"/> is off.
    /// </summary>
    public static ReflectionPlane? Plane(in FrameView view, RenderEffects off)
    {
        if ((off & RenderEffects.PlanarReflections) != 0)
        {
            return null;
        }

        if (view.Extras.ReflectionPlane is { } plane)
        {
            // Only a reflection-source capture takes a region: the standard mirror's blur reads around each point.
            return plane.SourceCaptureHeight > 0 ? plane : plane with { Region = null };
        }

        return view.Weather.Puddles is { } puddles && (off & RenderEffects.Puddles) == 0 ? new ReflectionPlane(puddles.Level) : null;
    }

    /// <summary>
    /// Sizes the standard mirror at half <paramref name="scene"/> and the filtered capture at its requested height.
    /// The filtered targets stay allocated when the capture leaves the view. A size change waits for the GPU and
    /// returns true so the sets that read the targets can be written again.
    /// </summary>
    public bool KeepTargets(in FrameView view, GpuExtent scene)
    {
        var plane = Plane(view, _switches.Off);
        // Keep the small capture allocated when water leaves the view so panning does not stall the GPU. Switched off,
        // it is freed.
        if (plane is null && _sourceTargets && !_switches.Off.HasFlag(RenderEffects.PlanarReflections))
        {
            return false;
        }

        bool sources = plane is { SourceCaptureHeight: > 0 };
        var extent = new GpuExtent(1, 1);
        if (sources)
        {
            uint height = Math.Clamp((uint)plane!.Value.SourceCaptureHeight, 1u, scene.Height);
            uint width = Math.Clamp((uint)Math.Round((double)height * scene.Width / scene.Height), 1u, scene.Width);
            extent = new GpuExtent(width, height);
        }
        else if (plane is not null)
        {
            extent = new GpuExtent(Math.Max(1, scene.Width / 2), Math.Max(1, scene.Height / 2));
        }

        if (extent == _targets.Extent && sources == _sourceTargets)
        {
            return false;
        }

        // Frames in flight still read them.
        _device.Queue.WaitIdle();
        _targets.Dispose();
        _targets = new MirrorTargets(_device, extent, mipmaps: !sources);
        _sourceTargets = sources;
        _lastCapture = null;
        return true;
    }

    /// <summary>Works out the frame's mirror, before its uniforms are written. None when the camera isn't above the plane.</summary>
    public void Plan(in FrameView view)
    {
        _mirror = null;
        _drawn = 0;
        if (_targets.Extent.Width < 2 || Plane(view, _switches.Off) is not { } plane
            || !MirrorView.TryMake(view.View, view.Projection, view.CameraPosition, plane.Height, out var mirror))
        {
            _lastCapture = null;
            return;
        }

        int frames = _lastCapture is { } last && last.View == mirror && last.Plane == plane ? last.Frames + 1 : 0;
        bool refresh = frames == 0 || frames >= plane.RefreshInterval;
        _lastCapture = (mirror, plane, refresh ? 0 : frames);
        _mirror = (mirror, plane, refresh);
    }

    /// <summary>Fills the mirror's part of the frame block: all zero, which reads no mirror, when the frame has none.</summary>
    public unsafe void Write(FrameUniforms* uniforms, in FrameView view)
    {
        if (_mirror is not var (mirror, plane, _))
        {
            uniforms->SurfaceBlock.Mirror = default;
            return;
        }

        // Pixels per unit of tangent, or under an orthographic camera per metre, which z's -1 marks.
        float pixels = MathF.Abs(view.Projection.M22) * _targets.Extent.Height / 2f;
        float height = plane.Height;
        float above = view.Projection.M34 == 0f ? -1f : view.CameraPosition.Y - height;
        uniforms->SurfaceBlock.Mirror = new FrameMirrorBlock
        {
            MirrorViewProjection = mirror.ViewProjection,
            MirrorPlane = new(height, _sourceTargets ? -1f : 1f, above, pixels),
            MirrorEye = new(mirror.Eye, _targets.Mips - 1),
        };
    }

    /// <summary>
    /// Picks what the mirror draws through <paramref name="picker"/>, after <see cref="Plan"/> and the uniforms, and
    /// returns how many instances it will add.
    /// </summary>
    public int Select(FrameDrawPicker picker, in FrameView view, ReadOnlySpan<DrawItem> draws)
    {
        if (_mirror is not { Refresh: true } capture)
        {
            return 0;
        }

        // A draw near swapping to a finer version is drawn twice, cross-fading.
        ReusedArrays.Grow(ref _draws, draws.Length * 2);

        // A region culls what lies outside it as well as leaving its pixels undrawn.
        var mirror = capture.Plane.Region is { } region
            ? capture.View with { ViewProjection = capture.View.ViewProjection * region.Mirrored.Crop() }
            : capture.View;
        _drawn = picker.SelectMirror(mirror, view.Projection, (int)_targets.Extent.Height, draws, _draws);
        if (_sourceTargets)
        {
            _drawn = picker.KeepReflectionSources(_draws.AsSpan(0, _drawn));
        }
        return _drawn;
    }

    /// <summary>
    /// Points the mirror at the light probes' atlases and the environment's irradiance, for the soft light, and at the
    /// sun's cascades. Call again, while the GPU is idle, whenever any is made anew.
    /// </summary>
    public void WriteSet(in LitCaptureTextures textures) => Pipeline.WriteSet(textures);

    /// <summary>
    /// Draws the mirror picture and halves it into its mips, when the frame has a mirror, and leaves the picture ready
    /// for the lighting pass to sample either way. After the shadow maps and the light probes, which it reads.
    /// </summary>
    public void Record(CommandList list, BindGroupId frameSet, InstanceBuffer instances)
    {
        // A redraw with nothing to draw leaves a picture that is already empty as it is.
        if (_mirror is not { Refresh: true } || (_drawn == 0 && _targets.Empty))
        {
            return;
        }

        _targets.Empty = _drawn == 0;
        Pipeline.Draw(list, frameSet, new SceneGeometry(_draws.AsSpan(0, _drawn), _scene.Meshes, _scene.Details, instances), _targets,
            _mirror.Value.Plane.Region);
        _targets.Finish(list);
    }

    public void Dispose()
    {
        Pipeline.Dispose();
        _targets.Dispose();
    }
}
