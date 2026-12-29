using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The pictures cameras draw into besides the window, and each frame's work for those a camera draws: picking its
/// draws, writing its uniforms, and recording it from the G-buffer to its finish ahead of the window's own picture,
/// then copying it into the texture the scene samples. See <see cref="PictureCamera"/>.
/// </summary>
internal sealed class PictureCameras(SceneStores stores, SceneLighting lights, FrameStages stages)
{
    private readonly Dictionary<int, PictureCameraState> _pictures = [];
    // The pictures drawn this frame, in the order the frame gave their cameras.
    private readonly List<PictureCameraState> _drawn = [];
    // The pictures' finish, in their format, made with the first picture.
    private FinishPass? _finish;
    // How many frames have been recorded, to tell a picture drawn last frame, whose history still holds, from one that wasn't.
    private long _recorded;
    // The planned frame's time, which becomes each drawn picture's last frame's.
    private float _time;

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
        _pictures.Add(handle.Index, new PictureCameraState(
            stores, lights, (stages, Finish), new GpuExtent((uint)width, (uint)height), output));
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
    /// The window's held picture while a split's second camera is drawn into it this frame, in place of its own, or none
    /// when no split is drawn.
    /// </summary>
    public RenderTarget? SplitHeld { get; private set; }

    /// <summary>A split's second camera, kept while a frame shows one.</summary>
    public SplitPicture Split { get; } = new(stores, lights);


    // The pictures' finish, in their format, made with the first picture.
    private FinishPass Finish => _finish ??= new FinishPass(stores.Gpu, stores.Kit, (GBuffer.LdrFormat, stores.Resources));

    /// <summary>
    /// Takes the frame's picture cameras, checking them, what each leaves out and what its lens and finish do this
    /// frame. A picture not drawn last frame starts its history again. None is drawn under the trace debug view.
    /// A split's second camera is one more, as big as the scene <paramref name="main"/> draws, drawn after the others,
    /// and finished into the window's held picture, whose size is the window's when FSR upscales the scene to it.
    /// </summary>
    public void Plan(in FrameView view, ViewState main)
    {
        _drawn.Clear();
        _time = view.Time;
        SplitHeld = null;
        var cameras = view.Extras.Pictures;
        bool split = view.Picture.Split is { Shows: true } && !PlainViews.Shown(stores.Switches);
        if (!split)
        {
            Split.Release();
        }

        if ((cameras.IsEmpty && !split) || PlainViews.Shown(stores.Switches))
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

            Take(picture, cameras[i], view);
            _drawn.Add(picture);
        }

        if (split)
        {
            var state = Split.Keep(main.GBuffer.Extent, (stages, Finish), main.Stages.PostStage);
            Take(state, SplitPicture.CameraOf(view, view.Picture.Split!.Value), view);
            _drawn.Add(state);
            SplitHeld = main.GBuffer.Picture.Held;
        }
    }

    /// <summary>
    /// Picks what each picture's camera draws through <paramref name="picker"/>, after <see cref="Plan"/>, and returns
    /// how many instances they add. A split's second camera draws the scene as the window does, not what only pictures see.
    /// </summary>
    public int Select(FrameDrawPicker picker, in FrameDrawList draws)
    {
        int count = 0;
        foreach (var picture in _drawn)
        {
            var seen = picture == Split.State ? draws.Scene : draws.All;
            count += picker.SelectPicture(picture.Camera, (int)picture.View.GBuffer.Extent.Height, seen, picture.Draws);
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
            picture.Shot = picture.View.Cameras.Of(Seen(view, picture), !picture.Off.HasFlag(RenderEffects.AntiAliasing));
            var buffer = picture.Uniforms(stores.Ring.Index);
            ref var uniforms = ref buffer.Items<FrameUniforms>(0, 1)[0];
            uniforms = frame.Uniforms.Items<FrameUniforms>(0, 1)[0];
            var (near, far, parallel) = PictureClusters.Depths(local, probes, camera.View, camera.Projection);
            PictureUniforms.Write(ref uniforms, view, picture.Shot, (picture, stores.Resources),
                (lights.LocalLightShadows.ProbeLightCount, near, far, parallel));
            buffer.Mark(0, System.Runtime.CompilerServices.Unsafe.SizeOf<FrameUniforms>());
        }
    }

    /// <summary>
    /// Uploads the frame's particles in the order each drawn picture's camera sees them, and moves the picture's exposure
    /// on by the frame's time. Just before the frame is recorded: the GPU is done with the frame's slot, and a frame that
    /// is never drawn doesn't move the clock.
    /// </summary>
    public void Ready(in FrameView view)
    {
        foreach (var picture in _drawn)
        {
            var post = picture.View.Stages.PostStage;
            var seen = Seen(view, picture);
            if (picture == Split.State)
            {
                Split.SeedExposure(seen, picture.Off);
            }

            post.StepExposure(seen, picture.Off);
            stages.BlendStage.Upload(picture.Layers.Blend, seen, picture.Off);
        }
    }

    /// <summary>
    /// Draws, lights, blends over, resolves, tonemaps and finishes each picture a camera draws this frame, and copies it into its
    /// texture. After the sun's cascades, the lights' tiles and the light probes, which light it, and before the
    /// window's own picture, so a surface showing a picture shows this frame's. <paramref name="motion"/> is the
    /// window's, which says where the frame's draws stood last frame. The stages mark the window's timed passes, so
    /// the timer is paused meanwhile and the caller marks the pictures as one pass.
    /// </summary>
    public void Record(CommandList list, FrameBakes bakes, MotionHistory motion)
    {
        _recorded++;
        if (_drawn.Count == 0)
        {
            return;
        }

        ref readonly var frame = ref stores.Frames[stores.Ring.Index];
        var timer = stages.GpuTimer;
        bool clusters = lights.LocalLightShadows.ProbeLightCount > 0 || lights.ReflectionProbes.Order.Count > 0;
        timer.Paused = true;
        foreach (var picture in _drawn)
        {
            var (gBuffer, own, group, off) = (picture.View.GBuffer, picture.View.Stages, picture.Group(frame), picture.Off);
            if (clusters)
            {
                lights.LocalLightShadows.RecordClusters(list, group);
            }

            stages.OpaqueStage.RecordPicture(list, (gBuffer, off.HasFlag(RenderEffects.Decals) ? null : picture.Layers.Decals), group, picture.Draws, (frame.Instances, bakes, lights.EnvironmentSky.Sh, motion));
            own.OcclusionStage.Record(list, gBuffer, group, off, timer);
            own.LightingStage.RecordReflections(list, gBuffer, group, off);
            timer.Mark(list);
            own.LightingStage.RecordLighting(
                list, gBuffer, group, (LightingCuts.ForPicture(off, stores.Switches.Off), lights.LocalLightShadows.InPictures), timer);
            stages.BlendStage.RecordPicture(list, (gBuffer, picture.Layers.Blend), group, picture.Draws.Items, (frame.Instances, off));
            if (picture == Split.State)
            {
                Split.RecordSeed(list);
            }

            own.ResolveStage.Record(list, group, gBuffer, fsr: null, (picture.View.ReadsAntiAliased, off));
            own.PostStage.Record(list, group, gBuffer, (picture.View.ReadsAntiAliased, off));
            RecordFinish(list, picture, group);
            picture.View.Cameras.Step(picture.Shot, _time);
            picture.LastDrawn = _recorded;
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

        Split.WriteSets();
    }

    /// <summary>Frees what every picture is drawn with. Their textures go with the texture table.</summary>
    public void Dispose()
    {
        foreach (var picture in _pictures.Values)
        {
            picture.Dispose();
        }

        Split.Release();
        _pictures.Clear();
        _drawn.Clear();
        SplitHeld = null;
        _finish?.Dispose();
        _finish = null;
    }

    /// <summary>
    /// The frame as <paramref name="picture"/>'s camera sees it: its view, projection and finish, for the stages that
    /// read a frame.
    /// </summary>
    private static FrameView Seen(in FrameView view, PictureCameraState picture)
    {
        var seen = view;
        seen.View = picture.Camera.View;
        seen.Projection = picture.Camera.Projection;
        seen.CameraPosition = picture.Camera.CameraPosition;
        seen.Picture = picture.Settings;
        return seen;
    }

    // Takes a picture's camera for the frame: what it leaves out, which image its tonemap reads, and its finish.
    private void Take(PictureCameraState picture, in PictureCamera camera, in FrameView view)
    {
        picture.Camera = camera;
        picture.Off = stores.Switches.Off | PictureUniforms.Never | camera.Off;
        picture.Settings = PictureUniforms.Settings(view.Picture, camera.Finish);
        if (picture.LastDrawn != _recorded)
        {
            // Last frame's picture is older than last frame, so nothing may be read from it.
            picture.View.GBuffer.Picture.HistoryReady = false;
            picture.View.GBuffer.Occlusion.HistoryReady = false;
            picture.View.Cameras.Forget();
        }

        picture.View.KeepDisplaySource(antiAliased: !picture.Off.HasFlag(RenderEffects.AntiAliasing));
        picture.View.TakePost(Seen(view, picture), picture.Off);
    }

    // Finishes the tonemapped picture into its held target, which the window's transitions use but a picture never
    // does, or for a split into the window's, then copies it into the picture's texture, which the frame's own sets read and so can't be drawn into.
    private void RecordFinish(CommandList list, PictureCameraState picture, BindGroupId group)
    {
        var (gBuffer, output) = (picture.View.GBuffer, picture.Output);
        var none = default(TransitionConstants);
        if (output is null)
        {
            // A split's picture is finished straight into the window's held picture, which the window's finish reads. The
            // draw scales it when FSR has made that bigger than the scene.
            _finish!.RecordFrom(list, SplitHeld!.Id, group, picture.FinishSources, none);
            return;
        }

        _finish!.RecordFrom(list, gBuffer.Picture.Held.Id, group, picture.FinishSources, none);

        list.Copy(HistoryCopier.Whole(gBuffer.Picture.Held, gBuffer.Extent),
            new TextureCopy(output.Id, Mip: 0, X: 0, Y: 0, output.Width, output.Height, FirstLayer: 0, Layers: 1));
    }
}
