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
    private byte[] Render(SplitSettings? split, out int wide, bool studio = false, RenderEffects? off = null, float sway = 0f)
    {
        float width = 2f * MathF.Tan(MathF.PI / 6f) * 4f;
        var scale = Matrix4x4.CreateScale(width, width, 1f);
        // A wall in front of the second camera's, which only pictures see: it must not be in the window's second view.
        var screen = Matrix4x4.CreateScale(width * 0.75f, width * 0.75f, 1f);
        DrawItem[] draws =
        [
            new() { Mesh = _quad, IndexCount = 6, Material = _red, Transform = scale * Matrix4x4.CreateTranslation(0f, 0f, -4f) },
            new() { Mesh = _quad, IndexCount = 6, Material = _green, Transform = scale * Matrix4x4.CreateTranslation(SideOffset, 0f, -4f) },
            .. studio
                ? [new DrawItem { Mesh = _quad, IndexCount = 6, Material = _blue, Marks = DrawMarks.PicturesOnly, Transform = screen * Matrix4x4.CreateTranslation(SideOffset, 0f, -3f) }]
                : Array.Empty<DrawItem>(),
        ];
        var view = TestSky.View(Size, -Vector3.UnitZ, Vector3.Normalize(new Vector3(0.2f, 0.3f, 1f))) with
        {
            Off = off ?? (RenderEffects.All & ~RenderEffects.Materials),
        };
        if (split is { } second)
        {
            second.View = Matrix4x4.CreateLookAt(new Vector3(SideOffset + sway, 0f, 0f), new Vector3(SideOffset + sway, 0f, -1f), Vector3.UnitY);
            second.Projection = view.Projection;
            second.CameraPosition = new Vector3(SideOffset + sway, 0f, 0f);
            view.Picture.Split = second;
        }

        return TestSky.Capture(_gpu, view, draws, 3, out wide);
    }
}
