using System.Numerics;

namespace Rendition.Gpu.Tests;

// Below a render scale of 1, TAA blends its frames at the window's size, so a still picture gathers the detail the
// smaller scene can't hold one frame at a time. Checked by the edge of a red square on black: TAA keeps it sharper than
// the same frames blended at the scene's size and stretched.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class UpscalingGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    // Enough frames for the jitter to go round its phases and the history to settle.
    private const int Frames = 48;

    private static readonly DirectionalLight[] Sun = [new() { Direction = Vector3.UnitZ, Radiance = new Vector3(4f) }];

    [Fact]
    public void Below_a_render_scale_of_one_taa_blends_at_the_windows_size_and_the_finish_does_not_resize()
    {
        var (scene, display, history, finish) = Draw(Upscaler.Taa, out _);

        Assert.True(scene.Width < Size, $"The scene should be drawn smaller than the {Size} pixel window, but is {scene.Width}.");
        Assert.Equal(Size, (int)display.Width);
        Assert.Equal(display, history);
        // The picture is already the window's size, so the finish copies it without resizing.
        Assert.False(finish.HasFlag(FinishParts.Resize), $"The finish kept {finish}.");
    }

    [Fact]
    public void Stretch_blends_at_the_scenes_size_and_the_finish_resizes_it()
    {
        var (scene, display, history, finish) = Draw(Upscaler.Stretch, out _);

        Assert.True(scene.Width < Size);
        Assert.Equal(scene, display);
        Assert.Equal(scene, history);
        // The picture is the scene's size, so the finish must resize it to the window.
        Assert.True(finish.HasFlag(FinishParts.Resize), $"The finish kept {finish}.");
    }

    [Fact]
    public void Taa_keeps_an_edge_sharper_than_stretching_does()
    {
        int errors = gpu.ValidationErrors;

        Draw(Upscaler.Taa, out var taa);
        Draw(Upscaler.Stretch, out var stretch);

        int sharp = Blurred(taa);
        int soft = Blurred(stretch);
        Assert.True(sharp * 2 < soft, $"TAA blurred the edge over {sharp} pixels and stretching over {soft}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Draws the square for enough frames to settle at half the window's size and reads the last one back.
    private (GpuExtent Scene, GpuExtent Display, GpuExtent History, FinishParts Finish) Draw(Upscaler upscaler, out byte[] pixels)
    {
        var settings = gpu.Renderer.Settings;
        var (scale, was) = (settings.RenderScale, settings.Upscaler);
        var mesh = gpu.Renderer.Assets.CreateMesh(TestMeshes.Quad().Vertices, TestMeshes.Quad().Indices);
        var red = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(1f, 0f, 0f, 1f), Roughness = 1f });
        try
        {
            settings.RenderScale = 0.5f;
            settings.Upscaler = upscaler;
            // Slightly turned, so the edge crosses the pixels at every offset rather than lining up with them.
            DrawItem[] square =
            [
                new() { Mesh = mesh, IndexCount = 6, Material = red, Transform = Matrix4x4.CreateRotationZ(0.05f) * Matrix4x4.CreateScale(1.3f) },
            ];
            var view = View();
            for (int frame = 0; frame < Frames - 1; frame++)
            {
                gpu.Renderer.Render(view, square);
            }

            pixels = gpu.Renderer.Capture(view, square, out _, out _);
            var gBuffer = gpu.Renderer.FrameParts.FrameTargets.Main.GBuffer;
            var finish = gpu.Renderer.FrameParts.FrameStages.FinishStage.LastParts;
            return (gBuffer.Extent, gBuffer.Picture.Display, gBuffer.Picture.History.Extent, finish);
        }
        finally
        {
            settings.RenderScale = scale;
            settings.Upscaler = was;
            gpu.Renderer.Render(View(), []);
            gpu.Renderer.Assets.DestroyMesh(mesh);
        }
    }

    // How many pixels along the middle rows are neither the square's red nor the black round it.
    private static int Blurred(byte[] pixels)
    {
        int count = 0;
        for (int row = Size / 2 - 16; row < Size / 2 + 16; row++)
        {
            for (int column = 0; column < Size; column++)
            {
                byte red = pixels[(row * Size + column) * 4];
                if (red > 40 && red < 200)
                {
                    count++;
                }
            }
        }

        return count;
    }

    // Looks at the square from 3 metres with only the materials and anti-aliasing on, under a sun behind the camera.
    private static FrameView View() => new()
    {
        Width = Size,
        Height = Size,
        View = Matrix4x4.CreateLookAt(new Vector3(0, 0, 3), Vector3.Zero, Vector3.UnitY),
        Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f),
        CameraPosition = new Vector3(0, 0, 3),
        Lights = Sun,
        Off =RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.AntiAliasing),
    };
}
