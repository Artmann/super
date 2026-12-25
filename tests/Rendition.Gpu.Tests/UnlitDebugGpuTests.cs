using System.Numerics;

namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class UnlitDebugGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    // The colour where nothing was drawn (0.25, 0.35, 0.55), worked through the sRGB curve by hand.
    private static readonly (int R, int G, int B) Sky = (137, 160, 196);

    // The quad's base colour (0.5, 0.25, 1), worked through the sRGB curve by hand.
    private static readonly Vector4 Lilac = new(0.5f, 0.25f, 1f, 1f);
    private static readonly (int R, int G, int B) LilacShown = (188, 137, 255);

    [Fact]
    public void The_unlit_view_shows_the_base_colour_whatever_the_light()
    {
        int errors = gpu.ValidationErrors;
        var (mesh, lilac) = MakeQuad();
        DrawItem[] draws = [Draw(mesh, lilac)];

        // The same quad in the dark and under a sun far brighter than the picture can show.
        byte[] dark = Capture(View(DebugView.Unlit, sun: 0f), draws);
        byte[] bright = Capture(View(DebugView.Unlit, sun: 50f), draws);
        byte[] lit = Capture(View(DebugView.None, sun: 50f), draws);

        // The camera sits 3 metres back, so the unit quad covers the middle 40% of the view and the corners see none of it.
        AssertPixel(dark, Size / 2, Size / 2, LilacShown);
        AssertPixel(bright, Size / 2, Size / 2, LilacShown);
        AssertPixel(dark, 2, 2, Sky);
        Assert.False(Close(At(lit, Size / 2, Size / 2), LilacShown), "The lit quad should not look like its base colour under this sun.");
        gpu.Renderer.Assets.DestroyMaterial(lilac);
        gpu.Renderer.Assets.DestroyMesh(mesh);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void The_wireframe_view_draws_the_edges_of_the_triangles_and_nothing_inside_them()
    {
        Assert.Null(gpu.Renderer.Gpu.NoWireframeReason);
        int errors = gpu.ValidationErrors;
        var (mesh, lilac) = MakeQuad();

        byte[] pixels = Capture(View(DebugView.Wireframe, sun: 5f), [Draw(mesh, lilac)]);

        // The quad is two triangles that meet on a diagonal through the middle, and a unit is about 103 pixels. So 30
        // pixels right of the middle is inside a triangle, 30 from the diagonal and 21 from the quad's edge.
        AssertPixel(pixels, Size / 2 + 30, Size / 2, Sky);
        AssertPixel(pixels, Size / 2 - 30, Size / 2, Sky);

        // The middle row crosses the left edge, the diagonal and the right edge: three lines, each a pixel or two wide.
        int onLines = 0;
        for (int x = 0; x < Size; x++)
        {
            if (Close(At(pixels, x, Size / 2 + 10), LilacShown))
            {
                onLines++;
            }
        }

        Assert.InRange(onLines, 3, 9);
        gpu.Renderer.Assets.DestroyMaterial(lilac);
        gpu.Renderer.Assets.DestroyMesh(mesh);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void The_wireframe_view_shows_what_is_behind_a_surface()
    {
        int errors = gpu.ValidationErrors;
        var (mesh, lilac) = MakeQuad();
        var red = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(1, 0, 0, 1), Roughness = 0.8f });

        // A quad a quarter of the size, a metre behind the big one, which hides all of it in the filled views.
        var behind = Matrix4x4.CreateScale(0.25f) * Matrix4x4.CreateTranslation(0.2f, 0.05f, -1f);
        DrawItem[] draws = [Draw(mesh, lilac), new DrawItem { Mesh = mesh, IndexCount = 6, Material = red, Transform = behind }];
        byte[] unlit = Capture(View(DebugView.Unlit, sun: 5f), draws);
        byte[] wires = Capture(View(DebugView.Wireframe, sun: 5f), draws);

        Assert.Equal(0, Count(unlit, (255, 0, 0)));
        Assert.InRange(Count(wires, (255, 0, 0)), 20, 400);
        gpu.Renderer.Assets.DestroyMaterial(red);
        gpu.Renderer.Assets.DestroyMaterial(lilac);
        gpu.Renderer.Assets.DestroyMesh(mesh);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void The_lit_scene_comes_back_filled_after_the_wireframe_view()
    {
        int errors = gpu.ValidationErrors;
        var (mesh, lilac) = MakeQuad();
        DrawItem[] draws = [Draw(mesh, lilac)];

        Capture(View(DebugView.Wireframe, sun: 5f), draws);
        byte[] unlit = Capture(View(DebugView.Unlit, sun: 5f), draws);

        AssertPixel(unlit, Size / 2 + 30, Size / 2, LilacShown);
        gpu.Renderer.Assets.DestroyMaterial(lilac);
        gpu.Renderer.Assets.DestroyMesh(mesh);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // The unit quad and a lilac material to draw it with.
    private (MeshHandle Mesh, MaterialHandle Lilac) MakeQuad()
    {
        var (vertices, indices) = TestMeshes.Quad();
        return (gpu.Renderer.Assets.CreateMesh(vertices, indices),
            gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = Lilac, Roughness = 0.8f }));
    }

    private byte[] Capture(FrameView view, DrawItem[] draws)
    {
        byte[] pixels = gpu.Renderer.Capture(view, draws, out int width, out int height);
        Assert.Equal((Size, Size), (width, height));
        return pixels;
    }

    private static FrameView View(DebugView shown, float sun) => new()
    {
        Width = Size,
        Height = Size,
        View = Matrix4x4.CreateLookAt(new Vector3(0, 0, 3), Vector3.Zero, Vector3.UnitY),
        Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f),
        CameraPosition = new Vector3(0, 0, 3),
        // A sun that shines on the quad from the camera's side.
        Lights = new[] { new DirectionalLight { Direction = Vector3.Normalize(new Vector3(0.2f, 0.3f, 1f)), Radiance = new Vector3(sun) } },
        Picture = new PictureSettings { DebugView = shown },
    };

    private static DrawItem Draw(MeshHandle mesh, MaterialHandle material) =>
        new() { Mesh = mesh, IndexCount = 6, Material = material, Transform = Matrix4x4.Identity };

    private static (int R, int G, int B) At(byte[] pixels, int x, int y)
    {
        int at = (y * Size + x) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }

    private static bool Close((int R, int G, int B) actual, (int R, int G, int B) expected) =>
        Math.Abs(actual.R - expected.R) <= 2 && Math.Abs(actual.G - expected.G) <= 2 && Math.Abs(actual.B - expected.B) <= 2;

    private static int Count(byte[] pixels, (int R, int G, int B) colour)
    {
        int count = 0;
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                if (Close(At(pixels, x, y), colour))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static void AssertPixel(byte[] pixels, int x, int y, (int R, int G, int B) expected)
    {
        var actual = At(pixels, x, y);
        Assert.True(Close(actual, expected), $"Pixel ({x}, {y}) is {actual}, expected {expected} within 2.");
    }
}
