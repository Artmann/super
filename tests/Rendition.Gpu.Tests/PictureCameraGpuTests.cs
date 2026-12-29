using System.Numerics;

namespace Rendition.Gpu.Tests;

// A picture camera draws the scene into a picture, which a screen in front of the window's camera shows as its glow.
// The window looks at the screen, four metres across. A red glowing wall stands a hundred metres to the side, where
// only the picture's camera looks.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class PictureCameraGpuTests
{
    private const int Size = 64;

    private static readonly Vector3 Aside = new(100f, 0f, 0f);

    [Fact]
    public void A_screen_shows_what_its_picture_camera_faces()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);

        var facing = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ));
        var away = Middle(gpu, scene.Shoot(towards: Vector3.UnitZ));

        Assert.True(facing.X > 80f && facing.X > 4f * facing.Y && facing.X > 4f * facing.Z,
            $"Facing the red wall, the screen shows {TestPixels.Show(facing)}.");
        Assert.False(away.X > 2f * away.Y, $"Facing away from the red wall, the screen shows {TestPixels.Show(away)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_picture_is_black_until_a_camera_draws_it_and_keeps_what_was_last_drawn()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);

        var before = Middle(gpu, scene.Shoot(towards: null));
        scene.Shoot(towards: -Vector3.UnitZ);
        var after = Middle(gpu, scene.Shoot(towards: null));

        Assert.True(TestPixels.Brightness(before) < 4f, $"Before any camera drew it, the screen shows {TestPixels.Show(before)}.");
        Assert.True(after.X > 80f, $"After the camera stopped, the screen shows {TestPixels.Show(after)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_picture_cameras_own_finish_fades_its_picture_to_green()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        var green = new PictureFinish { Post = new PostSettings { Screen = new ScreenEffects { Fade = 1f, FadeColor = new Vector3(0f, 1f, 0f) } } };

        var faded = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ, green));

        Assert.True(faded.Y > 80f && faded.Y > 4f * faded.X, $"With a green fade as its finish, the screen shows {TestPixels.Show(faded)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_picture_without_a_finish_of_its_own_leaves_out_the_windows_screen_fade()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        var half = new ScreenEffects { Fade = 0.5f, FadeColor = new Vector3(0f, 0f, 1f) };

        var shown = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ, windowScreen: half));

        // Faded once, by the window, the screen is about as red as it is blue. Faded again by its picture, it is
        // little more than half as red.
        Assert.True(shown.X > 0.8f * shown.Z,$"Under the window's half blue fade, the screen shows {TestPixels.Show(shown)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_picture_drawn_frame_after_frame_with_anti_aliasing_keeps_its_colour()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);

        var shown = Vector3.Zero;
        for (int frame = 0; frame < 6; frame++)
        {
            shown = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ));
        }

        Assert.True(shown.X > 80f && shown.X > 4f * shown.Y, $"After six frames, the screen shows {TestPixels.Show(shown)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_picture_camera_leaves_out_a_wall_on_a_layer_it_isnt_on()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        scene.MarkWall(layers: 0b10);

        var otherLayer = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ, cameraLayers: 0b01));
        var sameLayer = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ, cameraLayers: 0b10));

        Assert.False(otherLayer.X > 2f * otherLayer.Y, $"On another layer than the wall, the screen shows {TestPixels.Show(otherLayer)}.");
        Assert.True(sameLayer.X > 80f, $"On the wall's layer, the screen shows {TestPixels.Show(sameLayer)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_wall_only_for_pictures_shows_in_a_picture()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        scene.MarkWall(marks: DrawMarks.PicturesOnly);

        var shown = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ));

        Assert.True(shown.X > 80f && shown.X > 4f * shown.Y, $"With the wall only for pictures, the screen shows {TestPixels.Show(shown)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_screen_only_for_pictures_is_left_out_of_the_window()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        scene.MarkScreen(DrawMarks.PicturesOnly);

        var shown = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ));

        Assert.False(shown.X > 2f * shown.Y, $"With the screen only for pictures, the window shows {TestPixels.Show(shown)} where it was.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_destroyed_picture_frees_what_drew_it_without_a_validation_message()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        scene.Shoot(towards: -Vector3.UnitZ);

        scene.DestroyPicture();
        gpu.RenderOneFrame();
        gpu.RenderOneFrame();
        gpu.RenderOneFrame();

        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_picture_scatters_what_it_sees_through_the_fog()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        // From 20 metres the red wall is a small patch in the picture, so scattering thins its middle out into the dark
        // round it. The window is 3 metres from the screen, with too little fog between to do that by itself.
        var sharp = Vector3.Zero;
        var soft = Vector3.Zero;
        for (int frame = 0; frame < 4; frame++)
        {
            sharp = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ, distance: 20f, fog: new FogSettings(0.05f) { VolumetricDistance = 0f }));
        }

        for (int frame = 0; frame < 4; frame++)
        {
            soft = Middle(gpu, scene.Shoot(towards: -Vector3.UnitZ, distance: 20f,
                fog: new FogSettings(0.05f) { VolumetricDistance = 0f, Scattering = 1f }));
        }

        Assert.True(sharp.X > 40f, $"Without scattering the screen shows {TestPixels.Show(sharp)}, so the check proves nothing.");
        Assert.True(soft.X < sharp.X - 15f, $"The wall shows {TestPixels.Show(soft)} with scattering and {TestPixels.Show(sharp)} without.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_camera_that_draws_into_an_ordinary_texture_is_refused()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var view = gpu.View(DebugView.None);
        var plain = gpu.Renderer.Assets.CreateTexture(new TextureData { Width = 1, Height = 1, Kind = TextureKind.Linear, Mips = [new byte[4]] });
        PictureCamera[] cameras = [new PictureCamera(plain, Matrix4x4.Identity, Matrix4x4.Identity, default)];
        view.Extras.Pictures = cameras;

        string message = Throws(gpu, view);

        Assert.Equal("Picture camera 0 draws into a texture that isn't a picture. Make one with CreatePicture. (Parameter 'view')", message);
    }

    [Fact]
    public void Two_cameras_that_draw_into_one_picture_are_refused()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var picture = gpu.Renderer.Assets.CreatePicture(Size, Size);
        var camera = new PictureCamera(picture, Matrix4x4.Identity, Matrix4x4.Identity, default);
        var view = gpu.View(DebugView.None);
        PictureCamera[] cameras = [camera, camera];
        view.Extras.Pictures = cameras;

        string message = Throws(gpu, view);

        Assert.Equal("Picture camera 1 draws into a picture another camera draws into this frame. (Parameter 'view')", message);
    }

    [Theory]
    [InlineData(0, 64, "A picture is from 1x1 to")]
    [InlineData(64, -1, "A picture is from 1x1 to")]
    [InlineData(1 << 20, 64, "pixels, not 1048576x64.")]
    public void A_picture_of_an_impossible_size_is_refused(int width, int height, string says)
    {
        using var gpu = new GpuFixture(disableRayTracing: true);

        var thrown = Assert.Throws<ArgumentException>(() => gpu.Renderer.Assets.CreatePicture(width, height));

        Assert.Contains(says, thrown.Message);
    }

    // FrameView holds spans, so a lambda can't capture it.
    private static string Throws(GpuFixture gpu, in FrameView view)
    {
        try
        {
            gpu.Renderer.Render(view, []);
        }
        catch (ArgumentException thrown)
        {
            return thrown.Message;
        }

        return "Nothing was thrown.";
    }

    // The mean colour of the middle of the window's picture, where the screen is.
    private static Vector3 Middle(GpuFixture gpu, byte[] pixels)
    {
        int size = (int)MathF.Sqrt(pixels.Length / 4);
        return TestPixels.Around(pixels, size, 0.5f, 0.5f);
    }

    private sealed class Scene : IDisposable
    {
        private readonly GpuFixture _gpu;
        private readonly TestWall _wall;
        private readonly TextureHandle _picture;
        private readonly MaterialHandle _screen;
        private readonly MaterialHandle _red;
        private readonly DrawItem[] _draws;
        private bool _pictureGone;

        public Scene(GpuFixture gpu)
        {
            _gpu = gpu;
            var assets = gpu.Renderer.Assets;
            _picture = assets.CreatePicture(Size, Size);
            var black = new Vector4(0f, 0f, 0f, 1f);
            _screen = assets.CreateMaterial(new Material
            {
                BaseColor = black, Roughness = 1f, Emissive = Vector3.One, Textures = new MaterialTextures { Emissive = _picture },
            });
            _red = assets.CreateMaterial(new Material { BaseColor = black, Roughness = 1f, Emissive = new Vector3(1f, 0f, 0f) });
            _wall = TestWall.Facing(gpu);
            _draws =
            [
                _wall.Draws[0] with { Material = _screen },
                _wall.Draws[0] with { Material = _red, Transform = _wall.Draws[0].Transform * Matrix4x4.CreateTranslation(Aside) },
            ];
        }

        // The window's picture after a frame whose picture camera stands in front of the red wall looking along
        // towards, with its own finish or none, or a frame with no picture camera. The window's own picture takes
        // windowScreen's effects. The picture camera is on cameraLayers and stands distance from the wall. fog
        // is the frame's height fog, none by default.
        public byte[] Shoot(
            Vector3? towards, PictureFinish? finish = null, ScreenEffects windowScreen = default, uint cameraLayers = 0,
            float distance = 3f, FogSettings? fog = null)
        {
            var view = _gpu.View(DebugView.None);
            view.Lights = [];
            view.Picture.Post.Screen = windowScreen;
            view.Weather.Fog = fog ?? new FogSettings();
            if (towards is { } direction)
            {
                var eye = Aside + new Vector3(0f, 0f, distance);
                PictureCamera[] cameras =
                [
                    new PictureCamera(_picture, Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY),
                        Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f), eye) { Finish = finish, Layers = cameraLayers },
                ];
                view.Extras.Pictures = cameras;
            }

            return _gpu.Renderer.Capture(view, _draws, out _, out _);
        }

        public void MarkWall(uint layers = 0, DrawMarks marks = DrawMarks.None) => _draws[1] = _draws[1] with { Layers = layers, Marks = marks };

        public void MarkScreen(DrawMarks marks) => _draws[0] = _draws[0] with { Marks = marks };

        public void DestroyPicture()
        {
            // The screen's material names the picture, so it goes first.
            _gpu.Renderer.Assets.DestroyMaterial(_screen);
            _gpu.Renderer.Assets.DestroyTexture(_picture);
            _pictureGone = true;
        }

        public void Dispose()
        {
            var assets = _gpu.Renderer.Assets;
            if (!_pictureGone)
            {
                assets.DestroyMaterial(_screen);
                assets.DestroyTexture(_picture);
            }

            assets.DestroyMaterial(_red);
            _wall.Dispose();
        }
    }
}
