using System.Numerics;

namespace Rendition.Gpu.Tests;

// A split picture, read from two flat walls, a red one in front of the frame's own camera and a green one far to the side
// in front of the second, with every effect but the materials off. Each half must show its own camera's wall.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class SplitViewGpuTests : IDisposable
{
    private const int Size = 540;

    private const float SideOffset = 100f;

    private readonly GpuFixture _gpu = new(disableRayTracing: false, size: Size);
    private readonly MeshHandle _quad;
    private readonly MaterialHandle _red;
    private readonly MaterialHandle _green;
    private readonly MaterialHandle _blue;

    public SplitViewGpuTests()
    {
        var (vertices, indices) = TestMeshes.Quad();
        _quad = _gpu.Renderer.Assets.CreateMesh(vertices, indices);
        _red = _gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(1f, 0.05f, 0.05f, 1f), Roughness = 1f });
        _green = _gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.05f, 1f, 0.05f, 1f), Roughness = 1f });
        _blue = _gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.05f, 0.05f, 1f, 1f), Roughness = 1f });
    }

    [Fact]
    public void Each_half_shows_its_own_cameras_picture_with_a_line_between()
    {
        int errors = _gpu.ValidationErrors;

        var pixels = Render(new SplitSettings { Edge = 0.5f, DividerWidth = 8f, DividerColor = Vector3.One }, out int wide);

        Assert.True(IsRed(_gpu.Pixel(pixels, 0.25f, 0.5f)), "The left half should show the frame's own camera, the red wall.");
        Assert.True(IsGreen(_gpu.Pixel(pixels, 0.75f, 0.5f)), "The right half should show the second camera, the green wall.");
        Assert.True(IsRed(_gpu.Pixel(pixels, 0.05f, 0.5f)));
        Assert.True(IsGreen(_gpu.Pixel(pixels, 0.95f, 0.5f)));
        var line = _gpu.Pixel(pixels, 0.5f, 0.5f);
        Assert.True(line.R > 200 && line.G > 200 && line.B > 200, $"The line between them should be white, but is {line}.");
        Assert.True(wide > 0);
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void The_line_can_stand_anywhere_and_each_camera_keeps_its_wall_in_the_middle_of_its_half()
    {
        var pixels = Render(new SplitSettings { Edge = 0.8f }, out _);

        Assert.True(IsRed(_gpu.Pixel(pixels, 0.4f, 0.5f)));
        Assert.True(IsRed(_gpu.Pixel(pixels, 0.78f, 0.5f)));
        Assert.True(IsGreen(_gpu.Pixel(pixels, 0.82f, 0.5f)));
        Assert.True(IsGreen(_gpu.Pixel(pixels, 0.97f, 0.5f)));
    }

    [Fact]
    public void With_the_line_at_the_right_edge_the_frame_shows_its_own_camera_alone()
    {
        int errors = _gpu.ValidationErrors;

        var pixels = Render(new SplitSettings { Edge = 1f, DividerWidth = 8f, DividerColor = Vector3.One }, out _);

        Assert.True(IsRed(_gpu.Pixel(pixels, 0.25f, 0.5f)));
        Assert.True(IsRed(_gpu.Pixel(pixels, 0.75f, 0.5f)));
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void A_frame_after_a_split_is_whole_again()
    {
        int errors = _gpu.ValidationErrors;
        Render(new SplitSettings { Edge = 0.5f }, out _);

        var pixels = Render(null, out _);

        Assert.True(IsRed(_gpu.Pixel(pixels, 0.25f, 0.5f)));
        Assert.True(IsRed(_gpu.Pixel(pixels, 0.75f, 0.5f)));
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void A_draw_only_for_pictures_is_left_out_of_the_second_camera_too()
    {
        var pixels = Render(new SplitSettings { Edge = 0.5f }, out _, studio: true);

        Assert.True(IsGreen(_gpu.Pixel(pixels, 0.75f, 0.5f)), "The second camera is the window's second view, so it shows the scene's draws, not the studio's.");
        Assert.True(IsRed(_gpu.Pixel(pixels, 0.25f, 0.5f)));
    }

    [Fact]
    public void A_split_opened_again_after_closing_draws_and_leaves_no_validation_message()
    {
        int errors = _gpu.ValidationErrors;
        Render(new SplitSettings { Edge = 0.5f }, out _);
        Render(null, out _);

        var pixels = Render(new SplitSettings { Edge = 0.7f }, out _);

        Assert.True(IsRed(_gpu.Pixel(pixels, 0.3f, 0.5f)));
        Assert.True(IsGreen(_gpu.Pixel(pixels, 0.9f, 0.5f)));
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void With_the_temporal_effects_on_both_cameras_keep_their_history_over_many_frames()
    {
        int errors = _gpu.ValidationErrors;
        var effects = RenderEffects.Materials | RenderEffects.AntiAliasing | RenderEffects.AmbientOcclusion | RenderEffects.Bloom;

        // Each camera moves a little every frame, so a history that followed the other camera would show.
        byte[] pixels = [];
        for (int frame = 0; frame < 8; frame++)
        {
            pixels = Render(new SplitSettings { Edge = 0.5f }, out _, off: RenderEffects.All & ~effects, sway: frame * 0.01f);
        }

        Assert.True(IsRed(_gpu.Pixel(pixels, 0.25f, 0.5f)));
        Assert.True(IsGreen(_gpu.Pixel(pixels, 0.75f, 0.5f)));
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    [Fact]
    public void The_left_half_shows_the_frames_picture_as_it_is_so_a_camera_shifted_left_has_its_middle_in_the_left_part()
    {
        // The frame's projection is shifted left by 1 - edge, which puts what is straight ahead a quarter of the way
        // across the screen for an edge of a half. The picture is shown as it is, so the marker lands there.
        var pixels = Render(new SplitSettings { Edge = 0.5f }, out _, marker: true);

        var at = _gpu.Pixel(pixels, 0.25f, 0.5f);
        Assert.True(at.B > 2 * at.R + 20 && at.B > 2 * at.G + 20, $"The marker straight ahead should be in the middle of the left half, but the pixel there is {at}.");
        Assert.True(IsRed(_gpu.Pixel(pixels, 0.1f, 0.5f)));
        Assert.True(IsRed(_gpu.Pixel(pixels, 0.4f, 0.5f)));
    }

    [Fact]
    public void Below_a_render_scale_of_one_the_second_camera_is_drawn_at_the_scenes_size_and_both_halves_show()
    {
        var settings = _gpu.Renderer.Settings;
        float scale = settings.RenderScale;
        int errors = _gpu.ValidationErrors;
        try
        {
            settings.RenderScale = 0.5f;

            var pixels = Render(new SplitSettings { Edge = 0.5f, DividerWidth = 0f }, out int wide);

            var targets = _gpu.Renderer.FrameParts.FrameTargets;
            var scene = targets.Main.GBuffer.Extent;
            Assert.True(scene.Width < wide, $"The scene should be drawn smaller than the {wide} pixel window, but is {scene.Width}.");
            Assert.Equal(scene, targets.Pictures.Split.State?.View.GBuffer.Extent);
            Assert.True(IsRed(_gpu.Pixel(pixels, 0.25f, 0.5f)));
            Assert.True(IsGreen(_gpu.Pixel(pixels, 0.75f, 0.5f)));
            Assert.Equal(errors, _gpu.ValidationErrors);
        }
        finally
        {
            settings.RenderScale = scale;
            Render(null, out _);
        }
    }

    [Fact]
    public void When_fsr_upscales_the_scene_the_second_camera_is_drawn_at_the_scenes_size_and_scaled_up_with_it()
    {
        var settings = _gpu.Renderer.Settings;
        var (scale, upscaler) = (settings.RenderScale, settings.Upscaler);
        int errors = _gpu.ValidationErrors;
        try
        {
            settings.Upscaler = Upscaler.Fsr;
            if (settings.UpscalerUsed != Upscaler.Fsr)
            {
                // The FSR library isn't on this machine, so TAA draws instead.
                return;
            }

            settings.RenderScale = 0.5f;

            var pixels = Render(new SplitSettings { Edge = 0.5f, DividerWidth = 0f }, out int wide, off: RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.AntiAliasing));

            var targets = _gpu.Renderer.FrameParts.FrameTargets;
            var scene = targets.Main.GBuffer.Extent;
            Assert.True(scene.Width < wide);
            Assert.Equal(scene, targets.Pictures.Split.State?.View.GBuffer.Extent);
            Assert.True(IsRed(_gpu.Pixel(pixels, 0.25f, 0.5f)));
            Assert.True(IsGreen(_gpu.Pixel(pixels, 0.75f, 0.5f)));
            Assert.Equal(errors, _gpu.ValidationErrors);
        }
        finally
        {
            settings.RenderScale = scale;
            settings.Upscaler = upscaler;
            Render(null, out _);
        }
    }

    [Fact]
    public void The_second_cameras_exposure_starts_from_the_frames_instead_of_snapping_to_its_own()
    {
        int errors = _gpu.ValidationErrors;

        // The frame meters a dim blue wall before the split opens, and the second camera looks at a bright green one,
        // so left to itself it would snap to a much lower exposure than the frame's. Time stands still in these frames,
        // so an exposure that is metered holds, and a frame without metering first makes the next one snap.
        Render(null, out _);
        Render(null, out _, meter: true, leftDim: true);
        var seeded = Render(new SplitSettings { Edge = 0.5f }, out _, meter: true, leftDim: true);

        // The frame's own exposure is the one the second camera would snap to as well.
        Render(null, out _);
        Render(null, out _, meter: true, leftGreen: true);
        var alike = Render(new SplitSettings { Edge = 0.5f }, out _, meter: true, leftGreen: true);

        var (carried, own) = (_gpu.Pixel(seeded, 0.75f, 0.5f), _gpu.Pixel(alike, 0.75f, 0.5f));
        Assert.True(carried.G > own.G + 40, $"The green wall should be exposed for the dim blue one at first, so brighter than {own}, but is {carried}.");
        Assert.Equal(errors, _gpu.ValidationErrors);
    }

    public void Dispose()
    {
        _gpu.Renderer.Assets.DestroyMesh(_quad);
        _gpu.Renderer.Assets.DestroyMaterial(_red);
        _gpu.Renderer.Assets.DestroyMaterial(_green);
        _gpu.Renderer.Assets.DestroyMaterial(_blue);
        _gpu.Dispose();
    }

    private static bool IsRed((byte R, byte G, byte B) pixel) => pixel.R > 2 * pixel.G + 20 && pixel.R > 2 * pixel.B + 20;

    private static bool IsGreen((byte R, byte G, byte B) pixel) => pixel.G > 2 * pixel.R + 20 && pixel.G > 2 * pixel.B + 20;

    // A few frames first, so the meshes are uploaded, then the one read back.
    private byte[] Render(SplitSettings? split, out int wide, bool studio = false, RenderEffects? off = null, float sway = 0f, bool meter = false, bool leftGreen = false, bool leftDim = false, bool marker = false)
    {
        float width = 2f * MathF.Tan(MathF.PI / 6f) * 4f;
        var scale = Matrix4x4.CreateScale(width, width, 1f);
        // A wall in front of the second camera's, which only pictures see: it must not be in the window's second view.
        var screen = Matrix4x4.CreateScale(width * 0.75f, width * 0.75f, 1f);
        DrawItem[] draws =
        [
            new() { Mesh = _quad, IndexCount = 6, Material = leftGreen ? _green : leftDim ? _blue : _red, Transform = scale * Matrix4x4.CreateTranslation(0f, 0f, -4f) },
            new() { Mesh = _quad, IndexCount = 6, Material = _green, Transform = scale * Matrix4x4.CreateTranslation(SideOffset, 0f, -4f) },
            .. studio
                ? [new DrawItem { Mesh = _quad, IndexCount = 6, Material = _blue, Marks = DrawMarks.PicturesOnly, Transform = screen * Matrix4x4.CreateTranslation(SideOffset, 0f, -3f) }]
                : Array.Empty<DrawItem>(),
            .. marker
                ? [new DrawItem { Mesh = _quad, IndexCount = 6, Material = _blue, Transform = Matrix4x4.CreateScale(0.4f, 0.4f, 1f) * Matrix4x4.CreateTranslation(0f, 0f, -3f) }]
                : Array.Empty<DrawItem>(),
        ];
        var view = TestSky.View(Size, -Vector3.UnitZ, Vector3.Normalize(new Vector3(0.2f, 0.3f, 1f))) with
        {
            Off = off ?? (RenderEffects.All & ~(RenderEffects.Materials | (meter ? RenderEffects.AutoExposure : RenderEffects.None))),
        };
        if (meter)
        {
            view.Picture.Post = new PostSettings { AutoExposure = true };
        }

        if (split is { } second)
        {
            if (marker)
            {
                view.Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 3f, 1f, 0.1f, new Vector2(second.Edge - 1f, 0f));
            }

            second.View = Matrix4x4.CreateLookAt(new Vector3(SideOffset + sway, 0f, 0f), new Vector3(SideOffset + sway, 0f, -1f), Vector3.UnitY);
            second.Projection = view.Projection;
            second.CameraPosition = new Vector3(SideOffset + sway, 0f, 0f);
            view.Picture.Split = second;
        }

        return TestSky.Capture(_gpu, view, draws, 3, out wide);
    }
}
