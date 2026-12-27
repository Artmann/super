using System.Numerics;

namespace Rendition.Gpu.Tests;

// At LocalLightResolution.Half one pixel in four sums the point and spot lights' diffuse light and the pixels beside it
// share the sum, with specular off. A matte wall faces the camera with a card in front of it, lit by a light from the
// left that casts the card's shadow on the wall's middle and by one in front that casts none.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class LocalLightResolutionGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    // No specular, which the sums can't carry; no anti-aliasing, so one frame is the whole picture; and no light
    // probes, which would light the wall themselves.
    private const RenderEffects Off = RenderEffects.Specular | RenderEffects.AntiAliasing | RenderEffects.LightProbes;

    [Fact]
    public void At_half_resolution_a_matte_wall_and_the_shadow_on_it_are_lit_as_at_full()
    {
        Scene(draws =>
        {
            byte[] full = Shade(draws, LocalLightResolution.Full, Off);
            byte[] half = Shade(draws, LocalLightResolution.Half, Off);

            // The card's shadow, the lit wall beside it, and the wall's far side, where the light in front fades out.
            float inShadow = TestPixels.BrightnessAround(full, Size, 0.5f);
            float beside = TestPixels.BrightnessAround(full, Size, 0.5f, 0.2f);
            Assert.True(beside - inShadow > 10f, $"The card should shadow the wall's middle: {inShadow:F0} against {beside:F0} beside it.");
            foreach (var (across, down) in new[] { (0.5f, 0.5f), (0.5f, 0.2f), (0.86f, 0.5f), (0.2f, 0.8f) })
            {
                TestPixels.AssertNear(
                    TestPixels.Around(full, Size, across, down), TestPixels.Around(half, Size, across, down), 2f,
                    $"the wall {across} across and {down} down at half resolution");
            }
        });
    }

    // A light skimming a surface changes fast with the way the surface faces, so pixels that face even a degree apart
    // can't share a sum. The wall is flat with its normals leaning a degree one way and the other by turns, every few pixels.
    [Fact]
    public void At_half_resolution_a_surface_whose_pixels_face_different_ways_is_lit_as_at_full()
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = RippledWall(1f);
        var mesh = gpu.Renderer.Assets.CreateMesh(vertices, indices);
        gpu.RenderOneFrame(); // Uploads the mesh.
        try
        {
            DrawItem[] draws = [new DrawItem { Mesh = mesh, IndexCount = (uint)indices.Length, Material = gpu.Matte, Transform = Matrix4x4.Identity }];
            LocalLight[] skimming = [new() { Key = 3503, Position = new Vector3(-1.5f, 0f, -0.95f), Radiance = new Vector3(60f), Range = 6f }];

            byte[] full = Shade(draws, LocalLightResolution.Full, Off, skimming);
            byte[] half = Shade(draws, LocalLightResolution.Half, Off, skimming);

            var (darkest, brightest, furthest, apart) = (255, 0, 0, 0);
            for (int y = Size / 4; y < Size * 3 / 4; y++)
            {
                for (int x = Size / 4; x < Size * 3 / 4; x++)
                {
                    int at = (y * Size + x) * 4;
                    darkest = Math.Min(darkest, full[at]);
                    brightest = Math.Max(brightest, full[at]);
                    int steps = Math.Abs(full[at] - half[at]);
                    furthest = Math.Max(furthest, steps);
                    apart += steps > 2 ? 1 : 0;
                }
            }

            Assert.True(brightest - darkest > 40, $"The ripples should show under the skimming light: {darkest} to {brightest}.");
            // The sums are kept in half floats and the picture is dithered, which moves a dark pixel a step or two.
            Assert.True(furthest <= 6 && apart <= Size * Size / 4 / 50,
                $"At half resolution {apart} pixels are more than 2 steps from the same ones at full, the furthest {furthest}.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(mesh);
        }
    }

    // A spot's cone fades out over a few pixels at its edge. A pixel between two sums takes a blend of them: one that
    // took its neighbour's whole would be a pixel out, which shows where the light changes this fast. The wall is
    // half a metre from the camera, where a pixel is under two millimetres.
    [Fact]
    public void At_half_resolution_the_edge_of_a_spots_cone_is_lit_as_at_full()
    {
        int errors = gpu.ValidationErrors;
        using var wall = new TestWall(gpu, Matrix4x4.CreateScale(4f, 4f, 0.1f) * Matrix4x4.CreateTranslation(0f, 0f, 2.45f));
        LocalLight[] close =
        [
            new()
            {
                Key = 3505,
                Position = new Vector3(0f, 0f, 2.8f),
                Radiance = new Vector3(0.3f),
                Range = 2f,
                Direction = -Vector3.UnitZ,
                InnerAngle = 5f * MathF.PI / 180f,
                OuterAngle = 7f * MathF.PI / 180f,
            },
        ];

        byte[] full = Shade(wall.Draws, LocalLightResolution.Full, Off, close);
        byte[] half = Shade(wall.Draws, LocalLightResolution.Half, Off, close);

        var (steepest, apart) = (0, 0);
        for (int y = Size / 4; y < Size * 3 / 4; y++)
        {
            for (int x = Size / 4; x < Size * 3 / 4; x++)
            {
                int at = (y * Size + x) * 4;
                steepest = Math.Max(steepest, Math.Abs(full[at] - full[at + 4]));
                apart += Math.Abs(full[at] - half[at]) > 8 ? 1 : 0;
            }
        }

        Assert.True(steepest >= 8, $"The cone's edge should be steep: {steepest} steps a pixel at most.");
        // A blend of two sums is a few steps off where the edge bends; a pixel out is up to the edge's steepness off.
        Assert.True(apart <= 100, $"At half resolution {apart} pixels are more than 8 steps from the same ones at full.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // The pixels that share a sum share its shadow filter's noise, so the noise must hold still: a block of pixels
    // that changed together every frame would flicker, and no anti-aliasing averages that.
    [Fact]
    public void At_half_resolution_a_soft_shadow_is_the_same_from_frame_to_frame()
    {
        Scene(draws =>
        {
            // No ambient occlusion, whose own noise moves from frame to frame.
            byte[] first = Shade(draws, LocalLightResolution.Half, Off | RenderEffects.AmbientOcclusion);
            byte[] second = Shade(draws, LocalLightResolution.Half, Off | RenderEffects.AmbientOcclusion);

            // The pixels along the card's edges find no sum and work their lights out, with noise that moves.
            int moved = 0;
            for (int at = 0; at < first.Length; at += 4)
            {
                moved += Math.Abs(first[at] - second[at]) > 1 ? 1 : 0;
            }

            Assert.True(moved <= Size * Size / 400, $"{moved} pixels changed between two frames of the same scene.");
        });
    }

    // A pixel that finds no sum works its lights out, and must come out as the pixels beside it that took one. The
    // wall is seen at a slant with the light beyond it, where a light worked out on its own is dimmed by the view. One
    // wall is flat, so its pixels share, and the other leans half a degree by turns: too little to see, and
    // enough that its pixels don't.
    [Fact]
    public void At_half_resolution_a_pixel_that_works_its_lights_out_matches_the_ones_that_share()
    {
        int errors = gpu.ValidationErrors;
        var (flat, indices) = RippledWall(0f);
        var (rippled, _) = RippledWall(0.5f);
        var meshes = (Flat: gpu.Renderer.Assets.CreateMesh(flat, indices), Rippled: gpu.Renderer.Assets.CreateMesh(rippled, indices));
        gpu.RenderOneFrame(); // Uploads the meshes.
        try
        {
            // Turned 70 degrees about its middle, with the light beyond it from the camera.
            var slanted = Matrix4x4.CreateTranslation(0f, 0f, 1f) * Matrix4x4.CreateRotationY(70f * MathF.PI / 180f)
                * Matrix4x4.CreateTranslation(0f, 0f, -2f);
            LocalLight[] beyond = [new() { Key = 3504, Position = new Vector3(0.96f, 0f, -3.15f), Radiance = new Vector3(12f), Range = 6f }];
            byte[] Wall(MeshHandle mesh) => Shade(
                [new DrawItem { Mesh = mesh, IndexCount = (uint)indices.Length, Material = gpu.Matte, Transform = slanted }],
                LocalLightResolution.Half, Off, beyond);

            byte[] shared = Wall(meshes.Flat);
            byte[] workedOut = Wall(meshes.Rippled);

            var (brightest, apart) = (0, 0);
            for (int y = Size * 3 / 8; y < Size * 5 / 8; y++)
            {
                // The wall fills the picture's right half.
                for (int x = Size / 2; x < Size * 3 / 4; x++)
                {
                    int at = (y * Size + x) * 4;
                    brightest = Math.Max(brightest, shared[at]);
                    // The lean itself moves a pixel by a sixteenth of its brightness at most.
                    apart += Math.Abs(shared[at] - workedOut[at]) > 3 + shared[at] / 16 ? 1 : 0;
                }
            }

            Assert.True(brightest > 80, $"The light should show on the slanted wall: {brightest}.");
            Assert.True(apart <= Size * Size / 16 / 50, $"{apart} pixels that worked their lights out are far from the same ones that shared.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(meshes.Flat);
            gpu.Renderer.Assets.DestroyMesh(meshes.Rippled);
        }
    }

    // A flat wall four metres across, a metre behind the origin and facing the camera, in squares 2.5 centimetres
    // wide whose corners lean left and right by turns along a row, and up and down by turns along a column, by this
    // many degrees.
    private static (Vertex[] Vertices, uint[] Indices) RippledWall(float degrees)
    {
        const int Squares = 160;
        const int Row = Squares + 1;
        var vertices = new Vertex[Row * Row];
        var indices = new uint[Squares * Squares * 6];
        var tangent = new Vector4(1, 0, 0, 1);
        float lean = MathF.Sin(degrees * MathF.PI / 180f);
        for (int j = 0; j < Row; j++)
        {
            for (int i = 0; i < Row; i++)
            {
                var position = new Vector3(-2f + 4f * i / Squares, -2f + 4f * j / Squares, -1f);
                var normal = Vector3.Normalize(new Vector3(i % 2 == 0 ? lean : -lean, j % 2 == 0 ? lean : -lean, 1f));
                vertices[j * Row + i] = new Vertex(position, normal, tangent, new Vector2(i, j));
            }
        }

        for (int j = 0; j < Squares; j++)
        {
            for (int i = 0; i < Squares; i++)
            {
                uint a = (uint)(j * Row + i);
                uint above = a + Row;
                uint[] square = [a, a + 1, above + 1, a, above + 1, above];
                square.CopyTo(indices, (j * Squares + i) * 6);
            }
        }

        return (vertices, indices);
    }

    // Far past a light limit the lights stop adding up, by the same count at both resolutions, and not at all while
    // the frame fades them in daylight.
    [Fact]
    public void At_half_resolution_many_lights_past_a_light_limit_are_lit_as_at_full()
    {
        Scene(draws =>
        {
            // Of two colours, so that a count that stops elsewhere shows in the colour.
            Vector3[] colours = [new(4f, 0.5f, 0.5f), new(0.3f, 0.6f, 3f)];
            LocalLight[] many = [.. Enumerable.Range(0, 12).Select(i => Lights[i % 2] with { Key = 3520 + i, Radiance = colours[i % 2] })];
            DirectionalLight[] sun = [new() { Direction = Vector3.UnitZ, Radiance = new Vector3(2.4f) }];
            (Func<FrameView, FrameView> Change, string Name)[] cases =
            [
                (view =>
                {
                    view.Picture.LightResponse = new LightResponse(new LightLimit(0.3f), default);
                    return view;
                }, "under a limit"),
                (view =>
                {
                    view.Lights = sun;
                    view.Picture.LightResponse = new LightResponse(new LightLimit(0.3f), new LocalLightFade(0f, 1f));
                    return view;
                }, "under a limit and fading in daylight"),
            ];
            foreach (var (change, name) in cases)
            {
                byte[] full = Shade(draws, LocalLightResolution.Full, Off, many, change);
                byte[] half = Shade(draws, LocalLightResolution.Half, Off, many, change);
                foreach (var (across, down) in new[] { (0.5f, 0.5f), (0.5f, 0.2f), (0.86f, 0.5f), (0.2f, 0.8f) })
                {
                    TestPixels.AssertNear(
                        TestPixels.Around(full, Size, across, down), TestPixels.Around(half, Size, across, down), 2f,
                        $"the wall {name}, {across} across and {down} down at half resolution");
                }
            }
        });
    }

    // Foliage takes light through it from behind as well, which a light limit doesn't count. Its sums hold both.
    [Fact]
    public void At_half_resolution_foliage_lit_from_in_front_and_from_behind_is_lit_as_at_full()
    {
        int errors = gpu.ValidationErrors;
        var leaf = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f, Flags = MaterialFlags.Foliage, Translucency = 1f,
        });
        using var wall = TestWall.Facing(gpu);
        DrawItem[] draws = [.. wall.Draws.Select(draw => draw with { Material = leaf })];
        LocalLight[] behind = [new() { Key = 3504, Position = new Vector3(0.3f, 0.2f, -2.2f), Radiance = new Vector3(3f), Range = 4f }];
        LocalLight[] both = [.. Lights, .. behind];
        // The limit counts the light on the face, which a sum holds as a share of all its light: exact where the
        // lights are of one colour. Two on the face, far past the limit: foliage keeps every light.
        LocalLight[] white = [Lights[0], Lights[0] with { Key = 3505 }, .. behind];
        Func<FrameView, FrameView> limit = view =>
        {
            view.Picture.LightResponse = new LightResponse(new LightLimit(0.3f), default);
            return view;
        };

        byte[] dark = Shade(draws, LocalLightResolution.Full, Off, []);
        byte[] lit = Shade(draws, LocalLightResolution.Full, Off, behind);
        Assert.True(TestPixels.BrightnessAround(lit, Size, 0.5f) - TestPixels.BrightnessAround(dark, Size, 0.5f) > 10f,
            "The light behind should shine through the wall.");
        (LocalLight[] Lights, Func<FrameView, FrameView>? Change, string Name)[] cases =
            [(behind, null, "from behind"), (both, null, "from both sides"), (white, limit, "under a light limit")];
        try
        {
            foreach (var (lights, change, name) in cases)
            {
                byte[] full = Shade(draws, LocalLightResolution.Full, Off, lights, change);
                byte[] half = Shade(draws, LocalLightResolution.Half, Off, lights, change);
                foreach (var (across, down) in new[] { (0.5f, 0.5f), (0.5f, 0.2f), (0.86f, 0.5f), (0.2f, 0.8f) })
                {
                    TestPixels.AssertNear(
                        TestPixels.Around(full, Size, across, down), TestPixels.Around(half, Size, across, down), 2f,
                        $"the foliage lit {name}, {across} across and {down} down at half resolution");
                }
            }
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(leaf);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Foliage takes the sums as any surface does. A pixel that worked its lights out would filter the card's soft
    // shadow with noise that moves from frame to frame, and one that took a sum with the sum's noise, which holds still.
    [Fact]
    public void At_half_resolution_a_soft_shadow_on_foliage_is_the_same_from_frame_to_frame()
    {
        int errors = gpu.ValidationErrors;
        var leaf = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f, Flags = MaterialFlags.Foliage, Translucency = 0.5f,
        });
        try
        {
            using var wall = TestWall.Facing(gpu);
            DrawItem[] draws = [.. wall.Draws.Select(draw => draw with { Material = leaf }), wall.Card()];
            // No ambient occlusion, whose own noise moves from frame to frame.
            int Moved(LocalLightResolution resolution)
            {
                byte[] first = Shade(draws, resolution, Off | RenderEffects.AmbientOcclusion);
                byte[] second = Shade(draws, resolution, Off | RenderEffects.AmbientOcclusion);
                int moved = 0;
                for (int at = 0; at < first.Length; at += 4)
                {
                    moved += Math.Abs(first[at] - second[at]) > 1 ? 1 : 0;
                }

                return moved;
            }

            // At full resolution every pixel works its lights out, so the shadow's soft edge moves.
            int atFull = Moved(LocalLightResolution.Full);
            int atHalf = Moved(LocalLightResolution.Half);

            Assert.True(atFull > Size * Size / 200, $"The soft shadow's edge on the foliage should move at full resolution: {atFull} pixels did.");
            // The pixels along the card's edges find no sum and work their lights out, with noise that moves.
            Assert.True(atHalf <= Size * Size / 400, $"{atHalf} pixels of the foliage changed between two frames at half resolution, {atFull} at full.");
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(leaf);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // A light without a shadow map takes all of the screen's occlusion, on foliage as on any surface.
    [Fact]
    public void At_half_resolution_foliage_in_a_crease_is_as_dark_under_a_light_without_a_shadow_as_at_full()
    {
        int errors = gpu.ValidationErrors;
        var leaf = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f, Flags = MaterialFlags.Foliage, Translucency = 0.5f,
        });
        using var wall = TestWall.Facing(gpu);
        DrawItem[] draws = [.. wall.Draws.Select(draw => draw with { Material = leaf }), wall.Card()];
        LocalLight[] open = [Lights[1] with { Radiance = new Vector3(4f) }];

        byte[] full = Shade(draws, LocalLightResolution.Full, Off, open);
        byte[] half = Shade(draws, LocalLightResolution.Half, Off, open);
        byte[] unoccluded = Shade(draws, LocalLightResolution.Full, Off | RenderEffects.AmbientOcclusion, open);

        int occluded = 0;
        int differing = 0;
        for (int i = 0; i < full.Length; i += 4)
        {
            if (unoccluded[i] - full[i] > 8)
            {
                occluded++;
                if (Math.Abs(half[i] - full[i]) > 4)
                {
                    differing++;
                }
            }
        }

        gpu.Renderer.Assets.DestroyMaterial(leaf);
        Assert.True(occluded > 50, $"The card should darken the wall behind it: {occluded} pixels did.");
        Assert.True(differing * 10 < occluded, $"{differing} of the {occluded} darkened pixels differ at half resolution.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void At_half_resolution_the_lighting_also_runs_once_for_every_block_of_four_pixels()
    {
        Scene(draws =>
        {
            ulong full = LightingShaders(draws, LocalLightResolution.Full, Off);
            ulong half = LightingShaders(draws, LocalLightResolution.Half, Off);

            Assert.Equal((ulong)(Size * Size), full);
            Assert.Equal((ulong)(Size * Size + Size * Size / 4), half);
        });
    }

    [Fact]
    public void With_specular_on_half_resolution_sums_nothing()
    {
        Scene(draws =>
        {
            ulong half = LightingShaders(draws, LocalLightResolution.Half, Off & ~RenderEffects.Specular);

            Assert.Equal((ulong)(Size * Size), half);
        });
    }

    [Fact]
    public void Half_resolution_sums_nothing_while_no_light_reaches_the_view()
    {
        Scene(draws =>
        {
            ulong none = LightingShaders(draws, LocalLightResolution.Half, Off, []);
            ulong behind = LightingShaders(draws, LocalLightResolution.Half, Off, [Lights[0] with { Position = new Vector3(0f, 0f, 500f) }]);

            Assert.Equal((ulong)(Size * Size), none);
            Assert.Equal((ulong)(Size * Size), behind);
        });
    }

    // Runs the test on the wall and the card, and checks it left no validation errors.
    private void Scene(Action<DrawItem[]> test)
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        test([.. wall.Draws, wall.Card()]);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private static readonly LocalLight[] Lights =
    [
        new() { Key = 3501, Position = new Vector3(-1f, 0f, -0.5f), Radiance = new Vector3(4f), Range = 4f, CastsShadow = true },
        new() { Key = 3502, Position = new Vector3(0.6f, 0.4f, -0.4f), Radiance = new Vector3(1f, 0.6f, 0.3f), Range = 3f },
    ];

    private FrameView View(RenderEffects off)
    {
        var view = gpu.View(DebugView.None);
        view.Lights = [];
        view.LocalLights = Lights;
        view.Off = off;
        return view;
    }

    private byte[] Shade(DrawItem[] draws, LocalLightResolution resolution, RenderEffects off, LocalLight[]? lights = null,
        Func<FrameView, FrameView>? change = null)
    {
        gpu.Renderer.Settings.LocalLightResolution = resolution;
        try
        {
            var view = View(off);
            view.LocalLights = lights ?? Lights;
            if (change is not null)
            {
                view = change(view);
            }

            return gpu.Renderer.Capture(view, draws, out _, out _);
        }
        finally
        {
            gpu.Renderer.Settings.LocalLightResolution = LocalLightResolution.Full;
        }
    }

    // How many fragment shaders the lighting ran in the newest finished frame.
    private ulong LightingShaders(DrawItem[] draws, LocalLightResolution resolution, RenderEffects off, LocalLight[]? lights = null)
    {
        gpu.Renderer.Settings.LocalLightResolution = resolution;
        gpu.Renderer.Settings.MeasureGpu = true;
        try
        {
            var view = View(off);
            view.LocalLights = lights ?? Lights;
            for (int frame = 0; frame < 6; frame++)
            {
                gpu.Renderer.Render(view, draws);
            }

            foreach (var work in gpu.Renderer.Stats.GpuWork)
            {
                if (work.Name == "Lighting")
                {
                    return work.FragmentShaders;
                }
            }

            Assert.Fail("This GPU can't count the shaders its passes run, so the lighting's can't be checked.");
            return 0;
        }
        finally
        {
            gpu.Renderer.Settings.MeasureGpu = false;
            gpu.Renderer.Settings.LocalLightResolution = LocalLightResolution.Full;
        }
    }
}
