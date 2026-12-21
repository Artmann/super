using System.Numerics;
using System.Runtime.CompilerServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The frame's <see cref="OverheadCapture"/>: the scene's marked surfaces drawn straight down into a small G-buffer of
/// their own, through the camera's surface shaders with uniforms of their own for a camera, then lit by
/// overhead_light.frag into a picture the game's compute shaders read the frame after. See <see cref="OverheadTargets"/>.
/// </summary>
internal sealed unsafe class OverheadStage : IDisposable
{
    private const string Shader = "overhead_light.frag";

    private readonly GBufferPass _surfaces;
    private readonly (List<Mesh?> Meshes, List<PartDetail> Details) _scene;
    private readonly FullscreenPass _lighting;
    private readonly ImageGroup _inputs;
    private readonly LitCaptureGroup _lights;

    private readonly OverheadTargets _targets;

    // The frame's capture and its camera, when it has one.
    private (OverheadCapture Capture, OverheadCamera Camera)? _capture;

    // The frame's draws the capture picked, the first _drawn of them.
    private DrawItem[] _draws = [];
    private int _drawn;

    public OverheadStage(GpuDevice gpu, DescriptorKit kit, GBufferPass surfaces, (List<Mesh?> Meshes, List<PartDetail> Details) scene)
    {
        _surfaces = surfaces;
        _scene = scene;
        _lights = new LitCaptureGroup(gpu, (kit.Linear, kit.Shadow), "overheadSunShadow", environment: false);
        _lighting = new FullscreenPass(gpu, Shader, [GBuffer.HdrFormat], layouts: [kit.FrameGroup, default, _lights.Layout]);
        _inputs = new ImageGroup(gpu, kit.Nearest);
        _targets = new OverheadTargets(gpu);
        _targets.Bind(_inputs, _lighting.Pipeline);
    }

    /// <summary>The picture, as the game's compute shaders read it. Made again when a larger one is asked for.</summary>
    public ViewId Picture => _targets.Picture;

    /// <summary>
    /// Takes the frame's capture, checking it, and grows the targets to hold it, which waits for the GPU. Before the
    /// frame's uniforms and its compute passes' groups are made.
    /// </summary>
    public void Plan(in FrameView view)
    {
        _capture = null;
        _drawn = 0;
        _targets.DropOutgrown();
        if (view.Extras.OverheadCapture is not { } capture)
        {
            return;
        }

        capture.Check();
        if (_targets.Grow(capture.Width, capture.Height))
        {
            _targets.Bind(_inputs, _lighting.Pipeline);
        }

        _capture = (capture, capture.Camera());
    }

    /// <summary>
    /// Writes the capture's uniforms: the frame's, once those are whole, with the capture for a camera, standing still
    /// and unshifted, and marked as the capture's.
    /// </summary>
    public void WriteUniforms(in FrameSlot frame)
    {
        if (_capture is not var (capture, camera))
        {
            return;
        }

        ref var uniforms = ref frame.OverheadUniforms.Items<FrameUniforms>(0, 1)[0];
        uniforms = frame.Uniforms.Items<FrameUniforms>(0, 1)[0];
        var (view, eye) = (camera.View, camera.Eye);
        var viewProjection = camera.ViewProjection;
        Matrix4x4.Invert(viewProjection, out var inverse);
        uniforms.CameraBlock.ViewProjection = viewProjection;
        uniforms.CameraBlock.View = view;
        uniforms.CameraBlock.InverseViewProjection = inverse;
        uniforms.CameraBlock.PreviousViewProjection = viewProjection;
        uniforms.CameraBlock.CameraPosition = new Vector4(eye, 1f);
        uniforms.GradeBlock.Finish = uniforms.GradeBlock.Finish with { Z = 0f, W = 0f };
        uniforms.SurfaceBlock.Overhead = new Vector4(1f, capture.Bottom, capture.Top, 0f);
        frame.OverheadUniforms.Mark(0, sizeof(FrameUniforms));
    }

    /// <summary>
    /// Picks what the capture draws through <paramref name="picker"/>, after <see cref="Plan"/>, and returns how many
    /// instances it will add.
    /// </summary>
    public int Select(FrameDrawPicker picker, ReadOnlySpan<DrawItem> draws)
    {
        if (_capture is not var (capture, camera))
        {
            return 0;
        }

        // A draw near swapping to a finer version is drawn twice, cross-fading.
        ReusedArrays.Grow(ref _draws, draws.Length * 2);
        _drawn = picker.SelectOverhead(camera, capture.Height, draws, _draws);
        return _drawn;
    }

    /// <summary>Points the lighting at the sun's cascades. Call again, while the GPU is idle, whenever they are made anew.</summary>
    public void WriteSet(in LitCaptureTextures textures) => _lights.Write(textures);

    /// <summary>
    /// Draws and lights the capture, when the frame has one, with <paramref name="overheadSet"/>, the frame group over
    /// the capture's uniforms. After the sun's cascades and the lights' tiles, which shadow it.
    /// </summary>
    public void Record(CommandList list, BindGroupId overheadSet, InstanceBuffer instances)
    {
        if (_capture is not var (capture, _))
        {
            return;
        }

        var size = (capture.Width, capture.Height);
        _targets.BeginSurfaces(list, size);
        _surfaces.RecordBegun(list, overheadSet, new SceneGeometry(_draws.AsSpan(0, _drawn), _scene.Meshes, _scene.Details, instances),
            new SceneDrawOptions(ScenePass.Opaque));

        _targets.BeginLighting(list, size);
        list.SetPipeline(_lighting.Pipeline);
        list.SetBindGroups([overheadSet, _inputs.Id, _lights.Id]);
        list.Draw(3, 1, 0, 0);
        list.EndPass();
    }

    public void Dispose()
    {
        _targets.Dispose();
        _inputs.Dispose();
        _lights.Dispose();
        _lighting.Dispose();
    }
}
