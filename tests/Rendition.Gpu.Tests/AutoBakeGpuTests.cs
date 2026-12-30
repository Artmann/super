using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>
/// <see cref="RendererBaking.AutoBake"/>: a frame that names an unbaked area has it baked a slice a frame, within the budget,
/// without waiting for the GPU, and the file is the one a whole bake makes.
/// </summary>
[Collection(GpuAloneCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class AutoBakeGpuTests(GpuFixture gpu)
{
    // Far more frames than the room's Preview bake takes, so a bake that never finishes fails rather than hangs.
    private const int MaxFrames = 2000;

    // The budget each test bakes at, in milliseconds a frame.
    private const float Budget = 4f;

    // Game time between frames: a twentieth of a second, so the lights settle after 20 frames.
    private const float FrameSeconds = 0.05f;

    [Fact]
    public void Missing_space_bake_is_baked_in_the_background()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        BakeDone? done = null;
        try
        {
            var room = Room(gpu, quad);
            var view = RoomView(gpu, room);
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], d => done = d);

            int frames = RenderUntil(view, room, () => done is not null);

            Assert.True(done is not null, $"No background bake was done after {frames} frames.");
            var bake = done.Value;
            Assert.Equal(BakeFiles.Space("auto-room"), bake.File);
            Assert.Equal("auto-room", bake.Name);
            Assert.Equal(BakeQuality.Preview, bake.Quality);
            Assert.Equal(gpu.Renderer.Baking.LastFrame!.Space, bake.Inputs);
            var file = LightBakeFile.Read(bake.Bytes);
            Assert.Equal(BakeQuality.Preview, file.Quality);
            Assert.Equal(bake.Inputs, file.Inputs);
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Light_changed_mid_bake_restarts_it_from_the_new_inputs()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        var dones = new List<BakeDone>();
        try
        {
            var room = Room(gpu, quad);
            var view = RoomView(gpu, room);
            int jobs = gpu.Renderer.Baking.Jobs.Bakers.LiveJobs;
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], dones.Add);

            // Far enough in that the job holds the baker's pages.
            int traced = RenderUntil(view, room, () => gpu.Renderer.Baking.Progress is { Fraction: > 0f } || dones.Count > 0);
            Assert.True(gpu.Renderer.Baking.Progress is { Fraction: > 0f and < 1f },
                $"The background bake hadn't started tracing after {traced} frames, or had already finished.");
            var before = gpu.Renderer.Baking.LastFrame!.Space;

            // The Baked light gets brighter: it is left out while it moves, then baked again once it holds still, so
            // the area's inputs change twice while the bake runs.
            var light = view.LocalLights[0];
            light.Radiance = new Vector3(20f);
            view.LocalLights = new[] { light };
            // Game time goes on from where it was, since time going back would forget the light was ever dimmer.
            int frames = RenderUntil(view, room, () => dones.Count > 0, first: traced);

            var after = gpu.Renderer.Baking.LastFrame!.Space;
            Assert.NotEqual(before, after);
            Assert.True(dones.Count > 0, $"No background bake was done in the {frames} frames after the light changed.");
            Assert.All(dones, done => Assert.Equal(after, done.Inputs));

            // Every stopped job is freed once the frames that may still run its steps are done, so none is left over
            // to hold the baker's pages.
            gpu.Renderer.Baking.AutoBake = null;
            RenderUntil(view, room, () => false, first: traced + frames, frames: 4);
            Assert.Equal(jobs, gpu.Renderer.Baking.Jobs.Bakers.LiveJobs);
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Material_turned_see_through_mid_bake_stops_the_bake_and_bakes_it_again()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        var wall = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f });
        var dones = new List<BakeDone>();
        try
        {
            var room = Room(gpu, quad, wall);
            var view = RoomView(gpu, room);
            int jobs = gpu.Renderer.Baking.Jobs.Bakers.LiveJobs;
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], dones.Add);

            int traced = RenderUntil(view, room, () => gpu.Renderer.Baking.Progress is { Fraction: > 0f } || dones.Count > 0);
            Assert.True(gpu.Renderer.Baking.Progress is { Fraction: > 0f and < 1f },
                $"The background bake hadn't started tracing after {traced} frames, or had already finished.");
            float before = gpu.Renderer.Baking.Progress!.Value.Fraction;

            // Cut out everywhere, so rays pass through the back wall. Its structures lose the opaque flag, so the ones
            // the running bake traces are freed and built again.
            gpu.Renderer.Assets.UpdateMaterial(wall, new Material
            {
                BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 0f), Roughness = 0.8f, AlphaCutoff = 0.5f,
            });
            RenderUntil(view, room, () => true, first: traced);
            Assert.True(gpu.Renderer.Baking.Progress is not { } after || after.Fraction < before,
                $"The background bake went on from {before} after its wall's structures were freed.");

            int frames = RenderUntil(view, room, () => dones.Count > 0, first: traced + 1);
            Assert.True(dones.Count > 0, $"No background bake was done in the {frames} frames after the wall changed.");

            // The bake that finished traced the wall as it is now.
            gpu.Renderer.Baking.AutoBake = null;
            var whole = gpu.Renderer.Baking.Bake(view, room, new BakeSettings(4, BakeQuality.Preview));
            Assert.Equal(Normal(whole), Normal(dones[^1].Bytes));

            RenderUntil(view, room, () => false, first: traced + 1 + frames, frames: 4);
            Assert.Equal(jobs, gpu.Renderer.Baking.Jobs.Bakers.LiveJobs);
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
            gpu.Renderer.Assets.DestroyMaterial(wall);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Texture_destroyed_mid_bake_stops_the_bake()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        var texture = gpu.Renderer.Assets.CreateTexture(TextureData.FromPixels(1, 1, TextureKind.Color, [128, 128, 128, 255]));
        var plain = new Material { BaseColor = Vector4.One, Roughness = 0.8f };
        var wall = gpu.Renderer.Assets.CreateMaterial(plain with { Textures = plain.Textures with { BaseColor = texture } });
        try
        {
            var room = Room(gpu, quad, wall);
            var view = RoomView(gpu, room);
            int jobs = gpu.Renderer.Baking.Jobs.Bakers.LiveJobs;
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], _ => { });

            int traced = RenderUntil(view, room, () => gpu.Renderer.Baking.Progress is { Fraction: > 0f });
            Assert.True(gpu.Renderer.Baking.Progress is { Fraction: > 0f and < 1f },
                $"The background bake hadn't started tracing after {traced} frames, or had already finished.");
            float before = gpu.Renderer.Baking.Progress!.Value.Fraction;

            // The wall stops naming the texture as it goes, as a game must, so only the bake still reads it.
            gpu.Renderer.Assets.DestroyTexture(texture);
            gpu.Renderer.Assets.UpdateMaterial(wall, plain);
            RenderUntil(view, room, () => true, first: traced);
            Assert.True(gpu.Renderer.Baking.Progress is not { } after || after.Fraction < before,
                $"The background bake went on from {before} after a texture it reads was destroyed.");

            gpu.Renderer.Baking.AutoBake = null;
            RenderUntil(view, room, () => false, first: traced + 1, frames: 4);
            Assert.Equal(jobs, gpu.Renderer.Baking.Jobs.Bakers.LiveJobs);
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
            gpu.Renderer.Assets.DestroyMaterial(wall);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Background_bake_never_waits_for_the_gpu()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        BakeDone? done = null;
        try
        {
            var room = Room(gpu, quad);
            var view = RoomView(gpu, room);

            // Setting it prepares baking, which may wait the first time; the frames after it never do.
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], d => done = d);
            int waits = gpu.Context.Waits.SubmitAndWaitCount;

            int frames = RenderUntil(view, room, () => done is not null);

            Assert.True(done is not null, $"No background bake was done after {frames} frames.");
            Assert.Equal(waits, gpu.Context.Waits.SubmitAndWaitCount);
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Background_bake_keeps_every_slice_within_budget()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        BakeDone? done = null;
        try
        {
            var room = Room(gpu, quad);

            // Dense enough that a trace pass takes about a quarter of a millisecond on a desktop GPU, so 64 passes in
            // one slice would be far over the budget, while one page's filter still fits. Final, since a Preview
            // traces only 64 passes, which a slow ramp would still be ramping through.
            var view = RoomView(gpu, room, texelsPerMetre: 180);
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Final], d => done = d);

            // The first slices find out how long a pass takes, so only those from the fourth on must fit.
            int measured = gpu.Renderer.Baking.Background!.Slicer.Timer.SlicesMeasured;
            int slices = 0;
            float largest = 0f;
            int largestAt = -1;
            int frames = RenderUntil(view, room, () =>
            {
                if (gpu.Renderer.Baking.Background!.Slicer.Timer.SlicesMeasured != measured && gpu.Renderer.Baking.Progress is { } progress)
                {
                    measured = gpu.Renderer.Baking.Background!.Slicer.Timer.SlicesMeasured;
                    slices++;
                    if (slices >= 4 && progress.LastSliceMilliseconds > largest)
                    {
                        largest = progress.LastSliceMilliseconds;
                        largestAt = slices;
                    }
                }

                return done is not null;
            });

            Assert.True(done is not null, $"No background bake was done after {frames} frames.");
            Assert.True(slices >= 4, $"Only {slices} slices were measured, so the GPU may not time them.");
            Assert.True(largest <= 1.5f * Budget,
                $"Slice {largestAt} of {slices} took {largest} ms, more than 1.5 times the {Budget} ms budget.");
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Background_bake_turns_its_readbacks_into_arrays_off_the_render_thread()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        BakeDone? done = null;
        try
        {
            var room = Room(gpu, quad);

            // Dense enough that one page's sums, filtered light and transfer are megabytes each, so a step that made
            // their arrays on the render thread would stand out in what that thread allocates. Time would show it too,
            // but not on a busy computer. A small whole bake first, so nothing is made for the first time here.
            gpu.Renderer.Baking.Bake(RoomView(gpu, room), room, new BakeSettings(4, BakeQuality.Preview));
            var view = RoomView(gpu, room, texelsPerMetre: 180);
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], d => done = d);

            // The first probes read back make the arrays of the whole atlas, once, in a step. A page's are larger.
            const long AtlasBytes = 8L * (BakedProbeAtlas.IrradianceAtlasSize * BakedProbeAtlas.IrradianceAtlasSize
                + BakedProbeAtlas.DepthAtlasSize * BakedProbeAtlas.DepthAtlasSize);
            const long MostBytes = AtlasBytes + 1_000_000;
            long most = 0;
            int mostAt = -1;
            int frame = 0;
            int frames = RenderUntil(view, room, () =>
            {
                frame++;
                long bytes = gpu.Renderer.Baking.Background!.Slicer.StepAllocatedBytes;
                if (bytes > most)
                {
                    most = bytes;
                    mostAt = frame;
                }

                return done is not null;
            });

            Assert.True(done is not null, $"No background bake was done after {frames} frames.");
            Assert.True(most > 0, "No step's allocations were counted.");
            Assert.True(most <= MostBytes,
                $"A step allocated {most} bytes on the render thread in frame {mostAt} of {frames}, more than {MostBytes}.");
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Background_bake_matches_a_whole_bake()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        BakeDone? done = null;
        try
        {
            var room = Room(gpu, quad);
            var view = RoomView(gpu, room);
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], d => done = d);

            int frames = RenderUntil(view, room, () => done is not null);
            Assert.True(done is not null, $"No background bake was done after {frames} frames.");
            gpu.Renderer.Baking.AutoBake = null;

            var whole = gpu.Renderer.Baking.Bake(view, room, new BakeSettings(4, BakeQuality.Preview));

            Assert.Equal(Normal(whole), Normal(done.Value.Bytes));
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Background_bake_waits_until_lights_settle()
    {
        Assert.True(gpu.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        int errors = gpu.ValidationErrors;
        var quad = CreateQuad(gpu);
        BakeDone? done = null;
        try
        {
            var room = Room(gpu, quad);
            var view = RoomView(gpu, room);
            gpu.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview], d => done = d);

            // Time going back starts the watch for moving lights over, so the lights settle a second after this.
            const float start = -1000f;
            int frame = 0;
            for (; start + frame * FrameSeconds < start + AnimatedLights.SettleSeconds - FrameSeconds; frame++)
            {
                view.Time = start + frame * FrameSeconds;
                gpu.Renderer.Render(view, room);
                Assert.True(gpu.Renderer.Baking.Progress is null,
                    $"A background bake started at frame {frame}, {frame * FrameSeconds} seconds in, before the lights settled.");
            }

            Assert.True(frame > 10, $"Only {frame} frames were drawn before the lights settled.");
            int unsettled = frame;
            for (; gpu.Renderer.Baking.Progress is null; frame++)
            {
                Assert.True(frame < unsettled + 100, "No background bake started in the 100 frames after the lights settled.");
                view.Time = start + frame * FrameSeconds;
                gpu.Renderer.Render(view, room);
            }
        }
        finally
        {
            gpu.Renderer.Baking.AutoBake = null;
            gpu.Renderer.Assets.DestroyMesh(quad);
        }

        Assert.Null(done);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void No_trace_never_bakes()
    {
        byte[] without = DrawWithoutTracing(autoBake: false);
        byte[] with = DrawWithoutTracing(autoBake: true);

        Assert.True(without.SequenceEqual(with), "A renderer that can't trace drew another frame with AutoBake set.");
    }

    // Draws the room on a renderer that can't trace, with or without AutoBake, and captures the last frame.
    private static byte[] DrawWithoutTracing(bool autoBake)
    {
        using var fresh = new GpuFixture(disableRayTracing: true);
        Assert.False(fresh.Renderer.Gpu.CanTrace);
        var quad = CreateQuad(fresh);
        var room = Room(fresh, quad);
        var view = RoomView(fresh, room);
        if (autoBake)
        {
            fresh.Renderer.Baking.AutoBake = new AutoBake(Budget, true, [BakeQuality.Preview],
                _ => Assert.Fail("A renderer that can't trace finished a background bake."));
        }

        for (int frame = 0; frame < 60; frame++)
        {
            view.Time = frame * FrameSeconds;
            fresh.Renderer.Render(view, room);
            Assert.Null(fresh.Renderer.Baking.Progress);
        }

        view.Time = 60 * FrameSeconds;
        byte[] pixels = fresh.Renderer.Capture(view, room, out _, out _);
        fresh.Renderer.Assets.DestroyMesh(quad);
        Assert.Equal(0, fresh.ValidationErrors);
        return pixels;
    }

    // Draws the room a frame at a time, game time moving on from frame first, until done says so or MaxFrames have been
    // drawn, or frames when given. Returns how many were drawn.
    private int RenderUntil(FrameView view, DrawItem[] room, Func<bool> done, int first = 0, int frames = MaxFrames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            view.Time = (first + frame) * FrameSeconds;
            gpu.Renderer.Render(view, room);
            if (done())
            {
                return frame + 1;
            }
        }

        return frames;
    }

    // The file as it would be had it taken no time, the only thing two bakes of the same frame may differ in.
    private static byte[] Normal(byte[] bytes)
    {
        var file = LightBakeFile.Read(bytes);
        return (file with { Report = file.Report with { Time = TimeSpan.Zero } }).ToBytes();
    }

    // A box room open at the top and front: a 4 metre floor and three walls 2 metres high, the back wall in
    // backWall's material when given, the rest matte.
    private static DrawItem[] Room(GpuFixture g, MeshHandle quad, MaterialHandle? backWall = null) =>
    [
        Draw(g, quad, Matrix4x4.CreateScale(2f) * Matrix4x4.CreateRotationX(-MathF.PI / 2f), 1),
        Draw(g, quad, Matrix4x4.CreateScale(2f, 1f, 1f) * Matrix4x4.CreateTranslation(0f, 1f, -2f), 2) with
        {
            Material = backWall ?? g.Matte,
        },
        Draw(g, quad, Matrix4x4.CreateScale(2f, 1f, 1f) * Matrix4x4.CreateRotationY(MathF.PI / 2f) * Matrix4x4.CreateTranslation(-2f, 1f, 0f), 3),
        Draw(g, quad, Matrix4x4.CreateScale(2f, 1f, 1f) * Matrix4x4.CreateRotationY(-MathF.PI / 2f) * Matrix4x4.CreateTranslation(2f, 1f, 0f), 4),
    ];

    // The room's frame, drawn once without lights, then lit by a Baked point light in the middle and a Mixed sun.
    private static FrameView RoomView(GpuFixture g, DrawItem[] room, int texelsPerMetre = 4)
    {
        var view = g.View(DebugView.None);
        view.LocalLights = [];
        view.Lights = [];
        g.Renderer.Render(view, room);
        view.Baked.Space = new BakedSpace("auto-room", new Vector3(-6f, -3f, -6f), new Vector3(6f, 7f, 6f), 2f, texelsPerMetre);
        view.LocalLights = new[]
        {
            new LocalLight
            {
                Mode = LightMode.Baked, Key = 1401, Position = new Vector3(0f, 1f, 0f), Radiance = new Vector3(10f),
                Range = 10f, Radius = 0.1f,
            },
        };
        view.Lights = new[]
        {
            new DirectionalLight
            {
                Mode = LightMode.Mixed, Direction = Vector3.Normalize(new Vector3(-0.3f, -1f, 0.4f)),
                Radiance = new Vector3(2f), CastsShadow = true,
            },
        };
        return view;
    }

    private static DrawItem Draw(GpuFixture g, MeshHandle mesh, Matrix4x4 transform, ulong instance) => new()
    {
        Mesh = mesh, IndexCount = 6, Material = g.Matte, Transform = transform, BakeId = BakeIds.Of(instance << 12, 0),
    };

    // The test quad with its second UVs the same as its first, so it has a lightmap rectangle.
    private static MeshHandle CreateQuad(GpuFixture g)
    {
        var (vertices, indices) = TestMeshes.Quad();
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i].Uv2 = vertices[i].Uv;
        }

        var handle = g.Renderer.Assets.CreateMesh(vertices, indices);
        g.RenderOneFrame();
        return handle;
    }
}
