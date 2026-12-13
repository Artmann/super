using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The pictures cameras draw into besides the window, and each frame's work for those a camera draws: picking its
/// draws, writing its uniforms, and recording it from the G-buffer to the tonemap ahead of the window's own picture,
/// then copying it into the texture the scene samples. See <see cref="PictureCamera"/>.
/// </summary>
internal sealed class PictureCameras(SceneStores stores, SceneLighting lights, FrameStages stages)
{
    private readonly Dictionary<int, PictureCameraState> _pictures = [];
    // The pictures drawn this frame, in the order the frame gave their cameras.
    private readonly List<PictureCameraState> _drawn = [];

    // What a picture leaves out this frame.
    private RenderEffects Off => stores.Switches.Off | PictureUniforms.Light;

    /// <summary>
    /// Makes a picture of a size in pixels, black until a camera draws it, and returns the texture that shows it.
    /// Waits for the GPU. See <see cref="RendererPictures.CreatePicture"/>.
    /// </summary>
    public TextureHandle Create(int width, int height)
    {
        int max = stores.MaxImageSize;
        if (width < 1 || height < 1 || width > max || height > max)
        {
            throw new ArgumentException($"A picture is from 1x1 to {max}x{max} pixels, not {width}x{height}.");
        }

        var output = new GpuTexture(stores.Gpu, new TextureDescription(width, height, GBuffer.LdrFormat, TextureUsage.Sampled));
        var black = new byte[width * height * 4];
        for (int i = 3; i < black.Length; i += 4)
        {
            black[i] = 255;
        }

        output.WriteRows(0, height, black);
        // A full table frees the texture and throws.
        var handle = stores.Resources.AddTexture(output, TextureEdges.Clamp);
        _pictures.Add(handle.Index, new PictureCameraState(stores, lights, stages.GpuTimer, output));
        return handle;
    }

    /// <summary>
    /// Frees what the picture in a texture slot is drawn with, if it holds one, before the texture itself is let go.
    /// Waits for the GPU.
    /// </summary>
    public void Drop(int slot)
    {
        if (_pictures.Remove(slot, out var picture))
        {
            // Frames in flight still read its targets.
            stores.Gpu.Queue.WaitIdle();
            _drawn.Remove(picture);
            picture.Dispose();
        }
    }

    /// <summary>
    /// Takes the frame's picture cameras, checking them, and what each picture's lens and grade do this frame. None is
    /// drawn under the trace debug view.
    /// </summary>
    public void Plan(in FrameView view)
    {
        _drawn.Clear();
        var cameras = view.Extras.Pictures;
        if (cameras.IsEmpty || stores.Switches.TraceView)
        {
            return;
        }

        for (int i = 0; i < cameras.Length; i++)
        {
            if (!_pictures.TryGetValue(cameras[i].Picture.Index, out var picture))
            {
                throw new ArgumentException($"Picture camera {i} draws into a texture that isn't a picture. Make one with CreatePicture.", nameof(view));
            }

            if (_drawn.Contains(picture))
            {
                throw new ArgumentException($"Picture camera {i} draws into a picture another camera draws into this frame.", nameof(view));
            }

            picture.Camera = cameras[i];
            picture.View.TakePost(view, Off);
            _drawn.Add(picture);
        }
    }

    /// <summary>
    /// Picks what each picture's camera draws through <paramref name="picker"/>, after <see cref="Plan"/>, and returns
    /// how many instances they add.
    /// </summary>
    public int Select(FrameDrawPicker picker, ReadOnlySpan<DrawItem> draws)
    {
        int count = 0;
        foreach (var picture in _drawn)
        {
            count += picker.SelectPicture(picture.Camera, picture.Output.Height, draws, picture.Draws);
        }

        return count;
    }

    /// <summary>Writes each drawn picture's uniforms: the frame's, once those are whole, for the picture's camera.</summary>
    public void WriteUniforms(in FrameSlot frame, in FrameView view)
    {
        if (_drawn.Count == 0)
        {
            return;
        }

        var probes = frame.ReflectionProbes.Items<GpuReflectionProbe>(0, lights.ReflectionProbes.Order.Count);
        var local = stores.Switches.DrawnLocalLights(view);
        foreach (var picture in _drawn)
        {
            var camera = picture.Camera;
            var buffer = picture.Uniforms(stores.Ring.Index);
            ref var uniforms = ref buffer.Items<FrameUniforms>(0, 1)[0];
            uniforms = frame.Uniforms.Items<FrameUniforms>(0, 1)[0];
            var (near, far, parallel) = PictureClusters.Depths(local, probes, camera.View, camera.Projection);
            PictureUniforms.Write(ref uniforms, camera, view, (picture.View.GBuffer.Extent, Off),
                (lights.LocalLightShadows.ProbeLightCount, near, far, parallel));
            buffer.Mark(0, System.Runtime.CompilerServices.Unsafe.SizeOf<FrameUniforms>());
        }
    }

    /// <summary>
    /// Moves each drawn picture's exposure on by the frame's time. Just before the frame is recorded, so a frame that
    /// is never drawn doesn't move the clock.
    /// </summary>
    public void StepExposure(in FrameView view)
    {
        foreach (var picture in _drawn)
        {
            picture.View.Stages.PostStage.StepExposure(view, Off);
        }
    }

    /// <summary>
    /// Draws, lights and tonemaps each picture a camera draws this frame, and copies it into its texture. After the
    /// sun's cascades, the lights' tiles and the light probes, which light it, and before the window's own picture, so
    /// a surface showing a picture shows this frame's. The stages mark the window's timed passes, so the timer is
    /// paused meanwhile and the caller marks the pictures as one pass.
    /// </summary>
    public void Record(CommandList list, FrameBakes bakes)
    {
        if (_drawn.Count == 0)
        {
            return;
        }

        ref readonly var frame = ref stores.Frames[stores.Ring.Index];
        var (timer, off) = (stages.GpuTimer, Off);
        bool clusters = lights.LocalLightShadows.ProbeLightCount > 0 || lights.ReflectionProbes.Order.Count > 0;
        timer.Paused = true;
        foreach (var picture in _drawn)
        {
            var (gBuffer, own, group) = (picture.View.GBuffer, picture.View.Stages, picture.Group(frame));
            if (clusters)
            {
                lights.LocalLightShadows.RecordClusters(list, group);
            }

            stages.OpaqueStage.RecordPicture(list, gBuffer, group, picture.Draws, (frame.Instances, bakes, lights.EnvironmentSky.Sh));
            own.OcclusionStage.Record(list, gBuffer, group, off, timer);
            own.LightingStage.RecordLighting(list, gBuffer, group, off, timer);
            own.PostStage.Record(list, group, gBuffer, (false, off));

            var output = picture.Output;
            list.Copy(HistoryCopier.Whole(gBuffer.Picture.Ldr, gBuffer.Extent),
                new TextureCopy(output.Id, Mip: 0, X: 0, Y: 0, output.Width, output.Height, FirstLayer: 0, Layers: 1));
        }

        timer.Paused = false;
    }

    /// <summary>Points every picture's stages at the shadow maps and the clouds again. While the GPU is idle.</summary>
    public void WriteSets()
    {
        foreach (var picture in _pictures.Values)
        {
            picture.WriteSets(lights);
        }
    }

    /// <summary>Frees what every picture is drawn with. Their textures go with the texture table.</summary>
    public void Dispose()
    {
        foreach (var picture in _pictures.Values)
        {
            picture.Dispose();
        }

        _pictures.Clear();
        _drawn.Clear();
    }
}
