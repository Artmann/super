using System.Numerics;

namespace Rendition.Gpu.Tests;

// The camera's depth comes back from the GPU a few frames late, and what lies behind it is left out from then on.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class OccluderCaptureGpuTests(GpuFixture gpu)
{
    // The depth takes a few frames to come back. Far more than that means it never will.
    private const int Patience = 30;

    [Fact]
    public void A_thing_behind_a_wall_is_left_out_once_the_depth_is_back_and_one_in_front_is_drawn()
    {
        Scene((wall, behind, front) =>
        {
            DrawItem[] scene = [wall, behind, front];

            Assert.True(DrawUntil(scene, RenderEffects.None, hidden: 1), "The thing behind the wall was never left out.");
            // Two triangles each for the wall and the thing in front.
            Assert.Equal(4, gpu.Renderer.Stats.DrawnTriangles.Camera);
        });
    }

    [Fact]
    public void Nothing_is_left_out_with_occlusion_culling_off()
    {
        Scene((wall, behind, front) =>
        {
            DrawItem[] scene = [wall, behind, front];
            Assert.True(DrawUntil(scene, RenderEffects.None, hidden: 1), "The thing behind the wall was never left out.");

            Draw(scene, RenderEffects.OcclusionCulling);

            Assert.Equal(0, gpu.Renderer.Stats.LeftOut.Hidden);
            Assert.Equal(6, gpu.Renderer.Stats.DrawnTriangles.Camera);
        });
    }

    [Fact]
    public void A_thing_is_drawn_again_once_the_wall_that_hid_it_is_gone()
    {
        Scene((wall, behind, front) =>
        {
            Assert.True(DrawUntil([wall, behind, front], RenderEffects.None, hidden: 1), "The thing behind the wall was never left out.");

            Assert.True(DrawUntil([behind, front], RenderEffects.None, hidden: 0), "The thing stayed left out with nothing in front of it.");
            Assert.Equal(4, gpu.Renderer.Stats.DrawnTriangles.Camera);
        });
    }

    [Fact]
    public void A_picture_read_back_while_waiting_leaves_nothing_out()
    {
        Scene((wall, behind, front) =>
        {
            DrawItem[] scene = [wall, behind, front];
            Assert.True(DrawUntil(scene, RenderEffects.None, hidden: 1), "The thing behind the wall was never left out.");

            gpu.Renderer.Capture(gpu.View(DebugView.None), scene, out _, out _);

            Assert.Equal(0, gpu.Renderer.Stats.LeftOut.Hidden);
            Assert.Equal(6, gpu.Renderer.Stats.DrawnTriangles.Camera);
        });
    }

    [Fact]
    public void The_hidden_view_outlines_what_is_left_out_over_the_wall_that_hides_it()
    {
        Scene((wall, behind, front) =>
        {
            DrawItem[] scene = [wall, behind, front];
            Assert.True(DrawUntil(scene, RenderEffects.None, hidden: 1), "The thing behind the wall was never left out.");

            byte[] outlined = gpu.Renderer.Capture(gpu.View(DebugView.Hidden), scene, out _, out _);
            int hidden = gpu.Renderer.Stats.LeftOut.Hidden;
            byte[] plain = gpu.Renderer.Capture(gpu.View(DebugView.None), scene, out _, out _);

            // The view shows what the frames before left out, so its picture leaves it out too.
            Assert.Equal(1, hidden);
            Assert.Equal(0, Orange(plain));
            Assert.True(Orange(outlined) > 20, $"Only {Orange(outlined)} pixels of the outline show.");
        });
    }

    // How many pixels are the orange of the hidden view's outlines, as it is or as the screen's curve leaves it. The grey
    // scene has none.
    private static int Orange(byte[] pixels)
    {
        int count = 0;
        for (int at = 0; at < pixels.Length; at += 4)
        {
            if (pixels[at] > 230 && pixels[at + 1] is > 90 and < 210 && pixels[at + 2] is > 10 and < 130)
            {
                count++;
            }
        }

        return count;
    }

    [Fact]
    public void A_wall_over_the_top_of_the_picture_hides_what_is_behind_the_top_and_not_the_bottom()
    {
        Scene((wall, behind, _) =>
        {
            var (vertices, indices) = TestMeshes.Cube();
            var cube = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, wall.Material);
            try
            {
                // The wall's lower edge is just above the middle. The quad behind it is high up and the cube low down.
                DrawItem[] scene =
                [
                    wall with { Transform = Matrix4x4.CreateScale(8f) * Matrix4x4.CreateTranslation(0f, 4.3f, 0f) },
                    behind with { Transform = Matrix4x4.CreateScale(0.2f) * Matrix4x4.CreateTranslation(0f, 1.2f, -3f) },
                    cube with { Transform = Matrix4x4.CreateScale(0.2f) * Matrix4x4.CreateTranslation(0f, -1.2f, -3f) },
                ];

                Assert.True(DrawUntil(scene, RenderEffects.None, hidden: 1), "The thing behind the wall was never left out.");
                // The wall's two triangles and the cube's twelve: the quad is the one left out.
                Assert.Equal(14, gpu.Renderer.Stats.DrawnTriangles.Camera);
            }
            finally
            {
                gpu.Renderer.Assets.DestroyMesh(cube.Mesh);
            }
        });
    }

    // The first and the last pixel of a cell two pixels across. The grid reads four pixels at a time.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_thing_seen_through_a_slit_one_pixel_wide_is_drawn(int into)
    {
        Scene((wall, behind, _) =>
        {
            var (vertices, indices) = TestMeshes.Cube();
            var cube = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, wall.Material);
            try
            {
                // The slit is one pixel across of the grid's cell 70, of 128 across the picture: the cell's other pixels
                // are wall. Anti-aliasing is off, so the picture isn't shifted by part of a pixel.
                var view = gpu.View(DebugView.None);
                float halfWidth = 3f * MathF.Tan(MathF.PI / 8f) * view.Width / view.Height;
                float pixel = 70 * view.Width / 128 + into;
                float left = (((pixel + 0.1f) / view.Width * 2f) - 1f) * halfWidth;
                float right = (((pixel + 0.9f) / view.Width * 2f) - 1f) * halfWidth;
                DrawItem[] scene =
                [
                    wall with { Transform = Matrix4x4.CreateScale(8f) * Matrix4x4.CreateTranslation(left - 4f, 0f, 0f) },
                    wall with { Transform = Matrix4x4.CreateScale(8f) * Matrix4x4.CreateTranslation(right + 4f, 0f, 0f) },
                    // Twice as far as the wall, on the line from the camera through the slit.
                    cube with { Transform = Matrix4x4.CreateScale(0.05f) * Matrix4x4.CreateTranslation(left + right, 0f, -3f) },
                    behind with { Transform = Matrix4x4.CreateScale(0.2f) * Matrix4x4.CreateTranslation(-1.5f, 0f, -3f) },
                ];

                Assert.True(DrawUntil(scene, RenderEffects.AntiAliasing, hidden: 1), "Only the thing behind the wall should be left out.");
                // The walls' four triangles and the cube's twelve.
                Assert.Equal(16, gpu.Renderer.Stats.DrawnTriangles.Camera);
            }
            finally
            {
                gpu.Renderer.Assets.DestroyMesh(cube.Mesh);
            }
        });
    }

    // Cell 41 of the grid's 72 down is four of the picture's 256 pixels tall, and cell 38 three, where the last read goes
    // back over a pixel.
    [Theory]
    [InlineData(38, 3, 0)]
    [InlineData(38, 3, 1)]
    [InlineData(38, 3, 2)]
    [InlineData(41, 4, 0)]
    [InlineData(41, 4, 3)]
    public void A_thing_seen_through_a_slit_one_pixel_tall_is_drawn(int cell, int tall, int into)
    {
        Scene((wall, behind, _) =>
        {
            var (vertices, indices) = TestMeshes.Cube();
            var cube = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, wall.Material);
            try
            {
                var view = gpu.View(DebugView.None);
                Assert.Equal(tall, (cell + 1) * view.Height / 72 - cell * view.Height / 72);
                float halfHeight = 3f * MathF.Tan(MathF.PI / 8f);
                float pixel = cell * view.Height / 72 + into;
                float top = (1f - (pixel + 0.1f) / view.Height * 2f) * halfHeight;
                float bottom = (1f - (pixel + 0.9f) / view.Height * 2f) * halfHeight;
                DrawItem[] scene =
                [
                    wall with { Transform = Matrix4x4.CreateScale(8f) * Matrix4x4.CreateTranslation(0f, top + 4f, 0f) },
                    wall with { Transform = Matrix4x4.CreateScale(8f) * Matrix4x4.CreateTranslation(0f, bottom - 4f, 0f) },
                    // Twice as far as the wall, on the line from the camera through the slit.
                    cube with { Transform = Matrix4x4.CreateScale(0.05f) * Matrix4x4.CreateTranslation(0f, top + bottom, -3f) },
                    behind with { Transform = Matrix4x4.CreateScale(0.2f) * Matrix4x4.CreateTranslation(0f, 1.5f, -3f) },
                ];

                Assert.True(DrawUntil(scene, RenderEffects.AntiAliasing, hidden: 1), "Only the thing behind the wall should be left out.");
                // The walls' four triangles and the cube's twelve.
                Assert.Equal(16, gpu.Renderer.Stats.DrawnTriangles.Camera);
            }
            finally
            {
                gpu.Renderer.Assets.DestroyMesh(cube.Mesh);
            }
        });
    }

    // A wall that fills the picture, a small thing three units behind it and one halfway to the camera, off to the side.
    private void Scene(Action<DrawItem, DrawItem, DrawItem> test)
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = TestMeshes.Quad();
        var grey = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f });
        var quad = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, grey);
        gpu.Renderer.Settings.MeasureGpu = true;
        try
        {
            // A frame that hides nothing forgets what the test before this one saw.
            Draw([], RenderEffects.OcclusionCulling);
            test(
                quad with { Transform = Matrix4x4.CreateScale(8f) },
                quad with { Transform = Matrix4x4.CreateScale(0.2f) * Matrix4x4.CreateTranslation(0f, 0f, -3f) },
                quad with { Transform = Matrix4x4.CreateScale(0.2f) * Matrix4x4.CreateTranslation(0.5f, 0f, 1.5f) });
        }
        finally
        {
            gpu.Renderer.Settings.MeasureGpu = false;
            gpu.Renderer.Assets.DestroyMesh(quad.Mesh);
            gpu.Renderer.Assets.DestroyMaterial(grey);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Draws frames until the count of hidden draws is the one asked for, and says whether it ever was.
    private bool DrawUntil(DrawItem[] draws, RenderEffects off, int hidden)
    {
        for (int frame = 0; frame < Patience; frame++)
        {
            Draw(draws, off);
            if (gpu.Renderer.Stats.LeftOut.Hidden == hidden)
            {
                return true;
            }
        }

        return false;
    }

    private void Draw(DrawItem[] draws, RenderEffects off)
    {
        var view = gpu.View(DebugView.None);
        view.Off = off;
        gpu.Renderer.Render(view, draws);
    }
}
