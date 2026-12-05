using System.Numerics;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

// The overlay's atlas swapped while frames are in flight, as a game's text does each time it draws a character it
// hasn't drawn before. One white box covers the picture and takes how solid it is from the atlas, so a solid atlas
// paints it white and a clear one leaves the sky behind.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class OverlayAtlasGpuTests(GpuFixture gpu, ITestOutputHelper output)
{
    private const int Size = 64;

    private int _wide = Size;

    [Fact]
    public void An_atlas_the_same_size_is_written_in_place_without_waiting_for_the_gpu()
    {
        int errors = gpu.ValidationErrors;
        var sky = SkyAlone();
        gpu.Renderer.Assets.SetOverlayAtlas(Atlas(8, solid: true));
        Draw(2);

        int waits = Waits();
        gpu.Renderer.Assets.SetOverlayAtlas(Atlas(8, solid: false));
        Draw(3);
        Assert.Equal(waits, Waits());

        var middle = TestPixels.Around(Capture(), _wide, 0.5f, 0.5f);
        output.WriteLine($"Under the clear atlas {TestPixels.Show(middle)}, the sky alone {TestPixels.Show(sky)}.");
        TestPixels.AssertNear(sky, middle, 2f, "the box under a clear atlas");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void An_atlas_of_a_new_size_replaces_the_old_one_without_waiting_for_the_gpu()
    {
        int errors = gpu.ValidationErrors;
        var sky = SkyAlone();
        gpu.Renderer.Assets.SetOverlayAtlas(Atlas(8, solid: false));
        Draw(2);

        // A capture reads the picture back, which waits, so the waits are counted around each swap alone.
        int waits = Waits();
        gpu.Renderer.Assets.SetOverlayAtlas(Atlas(16, solid: true));
        Draw(1);
        Assert.Equal(waits, Waits());
        var solid = TestPixels.Around(Capture(), _wide, 0.5f, 0.5f);

        waits = Waits();
        gpu.Renderer.Assets.SetOverlayAtlas(Atlas(4, solid: false));
        // Enough frames for both slots to come round, so both old atlases are freed while the validation layers watch.
        Draw(4);
        Assert.Equal(waits, Waits());

        var clear = TestPixels.Around(Capture(), _wide, 0.5f, 0.5f);
        output.WriteLine($"Under the 16 x 16 solid atlas {TestPixels.Show(solid)}, the 4 x 4 clear one {TestPixels.Show(clear)}.");
        TestPixels.AssertNear(new Vector3(255f), solid, 2f, "the box under the solid atlas");
        TestPixels.AssertNear(sky, clear, 2f, "the box under the clear atlas that replaced it");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_pixel_glyph_captures_only_ink_and_background(int multiple)
    {
        int errors = gpu.ValidationErrors;
        var atlas = Atlas(2, solid: false);
        atlas.Mips[0][3] = 255;
        atlas.Mips[0][15] = 255;
        gpu.Renderer.Assets.SetOverlayAtlas(atlas);

        var view = View(box: false);
        view.Environment = default;
        view.Background = default;
        var background = TestSky.Capture(gpu, view, [], 1, out _wide);
        OverlayQuad[] glyphs =
        [
            new OverlayQuad { Kind = OverlayKind.PixelGlyph, Position = new Vector2(64f), Size = new Vector2(2 * multiple),
                UvMax = Vector2.One, Color = Vector4.One },
        ];
        view.Extras.Overlay = glyphs;
        var capture = TestSky.Capture(gpu, view, [], 1, out _wide);

        for (int y = 0; y < 2 * multiple; y++)
        {
            for (int x = 0; x < 2 * multiple; x++)
            {
                int at = ((64 + y) * _wide + 64 + x) * 4;
                for (int channel = 0; channel < 3; channel++)
                {
                    byte expected = x / multiple == y / multiple ? (byte)255 : background[at + channel];
                    Assert.Equal(expected, capture[at + channel]);
                }
            }
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Nearest_image_pixels_are_constant_at_four_times_their_size()
    {
        int errors = gpu.ValidationErrors;
        var renderer = gpu.Renderer;
        renderer.Assets.SetOverlayAtlas(Atlas(8, solid: true));
        var texture = renderer.Assets.CreateTexture(new TextureData
        {
            Width = 2, Height = 1, Kind = TextureKind.Color, Filter = TextureFilter.Nearest,
            Mips = [[255, 0, 0, 255, 0, 0, 255, 255]],
        });
        var view = View(box: false);
        OverlayQuad[] image =
        [
            new OverlayQuad
            {
                Position = new Vector2(32f), Size = new Vector2(8f, 4f), UvMax = Vector2.One,
                Color = Vector4.One, TextureIndex = OverlayQuad.For(texture),
            },
        ];
        view.Extras.Overlay = image;
        var pixels = TestSky.Capture(gpu, view, [], 1, out int width);

        for (int y = 32; y < 36; y++)
        {
            for (int x = 32; x < 40; x++)
            {
                int offset = (y * width + x) * 4;
                Assert.Equal(x < 36 ? 255 : 0, pixels[offset]);
                Assert.Equal(0, pixels[offset + 1]);
                Assert.Equal(x < 36 ? 0 : 255, pixels[offset + 2]);
            }
        }

        renderer.Assets.DestroyTexture(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // A box's colour is sRGB, and the window stores sRGB, so the pixel is the colour asked for. Dark greys show it
    // best: a 2.2 power curve in place of the sRGB one darkens 24 to 17 and 9 to 2.
    [Theory]
    [InlineData(9)]
    [InlineData(24)]
    [InlineData(39)]
    [InlineData(128)]
    public void A_box_shows_exactly_the_srgb_colour_it_asks_for(int level)
    {
        int errors = gpu.ValidationErrors;
        gpu.Renderer.Assets.SetOverlayAtlas(Atlas(8, solid: true));
        var view = View(box: false);
        var color = new Vector4(level / 255f, level / 255f, level / 255f, 1f);
        OverlayQuad[] box = [new OverlayQuad { Position = Vector2.Zero, Size = new Vector2(4096f), UvMax = Vector2.One, Color = color }];
        view.Extras.Overlay = box;

        var middle = TestPixels.Around(TestSky.Capture(gpu, view, [], 1, out _wide), _wide, 0.5f, 0.5f);
        output.WriteLine($"Asked for {level}, drawn {TestPixels.Show(middle)}.");
        TestPixels.AssertNear(new Vector3(level), middle, 1f, $"a box of grey {level}");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Every way the renderer waits for the GPU: the whole device, or a copy submitted and waited on its own.
    private int Waits() => gpu.Context.Waits.WaitIdleCount + gpu.Context.Waits.SubmitAndWaitCount;

    private static TextureData Atlas(int size, bool solid)
    {
        byte alpha = solid ? (byte)255 : (byte)0;
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (255, 255, 255, alpha);
        }

        return new TextureData { Width = size, Height = size, Kind = TextureKind.Linear, Mips = [pixels] };
    }

    private static OverlayQuad[] Box() =>
    [
        new OverlayQuad { Position = Vector2.Zero, Size = new Vector2(4096f), UvMax = Vector2.One, Color = Vector4.One },
    ];

    // At the size the window already is, so no frame configures it again, which waits for the GPU. A window may hold
    // more pixels than asked for, such as on a screen scaled up.
    private FrameView View(bool box)
    {
        var view = TestSky.Bare(Size);
        var window = gpu.Renderer.FrameParts.FrameTargets.Surface;
        (view.Width, view.Height) = (window.Width, window.Height);
        view.Extras.Overlay = box ? Box() : [];
        return view;
    }

    private void Draw(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            gpu.Renderer.Render(View(box: true), []);
        }
    }

    private byte[] Capture() => TestSky.Capture(gpu, View(box: true), [], 1, out _wide);

    private Vector3 SkyAlone() => TestPixels.Around(TestSky.Capture(gpu, View(box: false), [], 1, out _wide), _wide, 0.5f, 0.5f);
}
