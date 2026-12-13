using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

public class PictureCameraTests
{
    private readonly World _world = new();
    private readonly Content _content = new(new MemoryContent());

    private static Camera At(float x) => new(new Vector3(x, 2f, -5f), new Vector3(x, 0f, 0f));

    private (Entity Camera, DrawsTo To, Camera Shot)[] Shots()
    {
        var shots = new (Entity, DrawsTo, Camera)[1];
        int count = PictureShots.Collect(_world, _content, (Blend: 1f, PoseAhead: 0f), ref shots);
        return shots[..count];
    }

    [Fact]
    public void A_camera_that_draws_into_a_picture_is_not_the_windows_camera()
    {
        _world.Spawn(At(1f));
        _world.Spawn(At(9f), new DrawsTo(_content.Picture(8, 8)));
        var view = new View();
        view.Begin(0f);
        WorldFrame.Describe(view, _world);

        Assert.Equal(1f, _world.ActiveCamera()!.Value.Position.X);
        Assert.Equal(1f, view.Shot.Position.X);
    }

    [Fact]
    public void A_world_with_only_picture_cameras_has_no_active_camera()
    {
        _world.Spawn(At(9f), new DrawsTo(_content.Picture(8, 8)));

        Assert.Null(_world.ActiveCamera());
    }

    [Fact]
    public void Each_picture_is_drawn_by_its_own_camera_placed_by_its_transform()
    {
        var left = _content.Picture(8, 8);
        var right = _content.Picture(16, 8);
        _world.Spawn(At(1f), new DrawsTo(left));
        _world.Spawn(At(2f), new DrawsTo(right), Transform.At(new Vector3(10f, 0f, 0f)));

        var shots = Shots().OrderBy(shot => shot.Shot.Position.X).ToArray();

        Assert.Equal(2, shots.Length);
        Assert.Equal((left, 1f), (shots[0].To.Picture, shots[0].Shot.Position.X));
        Assert.Equal((right, 12f), (shots[1].To.Picture, shots[1].Shot.Position.X));
    }

    [Fact]
    public void A_picture_two_cameras_draw_into_goes_to_the_one_told_last()
    {
        var picture = _content.Picture(8, 8);
        var first = _world.Spawn(At(1f), new DrawsTo(picture));
        _world.Spawn(At(2f), new DrawsTo(picture));

        Assert.Equal(2f, Assert.Single(Shots()).Shot.Position.X);

        // Telling the first again makes it the newest.
        _world.Remove<DrawsTo>(first);
        _world.Add(first, new DrawsTo(picture));

        Assert.Equal(1f, Assert.Single(Shots()).Shot.Position.X);
    }

    [Fact]
    public void A_hidden_camera_and_one_whose_picture_was_unloaded_draw_nothing()
    {
        var kept = _content.Picture(8, 8);
        var gone = _content.Picture(8, 8);
        var hidden = _world.Spawn(At(1f), new DrawsTo(kept));
        _world.Spawn(At(2f), new DrawsTo(gone));
        Assert.Equal(2, Shots().Length);

        _world.Add(hidden, new Hidden());
        _content.Unload(gone);

        Assert.Empty(Shots());
    }

    [Fact]
    public void A_DrawsTo_with_no_picture_says_how_to_make_one()
    {
        var entity = _world.Spawn(At(1f), new DrawsTo(default));

        var problem = Assert.Throws<InvalidOperationException>(() => Shots());

        Assert.Equal($"Entity {entity.Id}'s DrawsTo has no picture. Make one with content.Picture.", problem.Message);
    }

    [Fact]
    public void A_pictures_image_has_its_size_and_names_the_same_item_as_its_texture()
    {
        _content.Texture(new GeneratedTexture(1, 1, new byte[4]));
        var picture = _content.Picture(512, 288);

        Assert.Equal((512, 288), (picture.Image.Width, picture.Image.Height));
        Assert.Equal((picture.Texture.Index, picture.Texture.Generation), (picture.Image.Index, picture.Image.Generation));
        Assert.Equal(2, picture.Texture.Index);
    }

    [Fact]
    public void A_pictures_pixels_cant_be_read()
    {
        var problem = Assert.Throws<InvalidOperationException>(() => _content.Picture(8, 8).Image.ReadPixels());

        Assert.Equal("A camera's picture is drawn on the GPU, so it has no pixels to read.", problem.Message);
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(8, -1)]
    public void A_picture_needs_a_size(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _content.Picture(width, height));
    }

    [Fact]
    public void A_picture_cant_be_a_layer_of_a_texture_array()
    {
        var picture = _content.Picture(8, 8);

        var problem = Assert.Throws<ArgumentException>(() => _content.TextureArray(picture.Texture));

        Assert.Equal("layers[0] is a camera's picture, which can't be a layer of a texture array. (Parameter 'layers')", problem.Message);
    }

    [Fact]
    public void A_surface_can_glow_with_a_picture_but_not_with_an_unloaded_one()
    {
        var picture = _content.Picture(8, 8);
        _content.Mesh(Shapes.Quad(Vector2.One, new Surface { EmissiveTexture = picture.Texture }));
        var gone = _content.Picture(8, 8);
        _content.Unload(gone);

        var problem = Assert.Throws<ArgumentException>(
            () => _content.Mesh(Shapes.Quad(Vector2.One, new Surface { EmissiveTexture = gone.Texture })));

        Assert.Contains("EmissiveTexture", problem.Message);
        Assert.Contains("unloaded", problem.Message);
    }

    [Fact]
    public void A_picture_a_surface_glows_with_cant_be_unloaded_before_the_mesh()
    {
        var picture = _content.Picture(8, 8);
        _content.Mesh(Shapes.Quad(Vector2.One, new Surface { EmissiveTexture = picture.Texture }));

        var problem = Assert.Throws<InvalidOperationException>(() => _content.Unload(picture));

        Assert.Equal($"Texture {picture.Texture.Index} is still named by model 2. Unload the model first.", problem.Message);
    }
}

/// <summary>Picture cameras drawn through a scene renderer in a hidden window, alone, as the dynamic mesh ones are.</summary>
[Collection(DynamicMeshRenderTests.Name)]
public class PictureCameraRenderTests
{
    private static readonly Surface Dark = new() { Color = Vector3.Zero, Roughness = 1f };

    private readonly Content _content = new(new MemoryContent());
    private readonly World _world = new();
    private readonly View _view = new();

    public PictureCameraRenderTests()
    {
        _view.Sources = (_content, _world);
    }

    // Draws frames in a hidden 64 by 64 window and gives the last one's middle pixel and the validation messages.
    private ((byte Red, byte Green, byte Blue) Middle, int Messages) Draw(SceneRenderer scene, int frames)
    {
        byte[] pixels = [];
        int width = 0;
        int height = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            _view.Begin(0f);
            WorldFrame.Describe(_view, _world);
            pixels = scene.Capture(_view, _content, 64, 64, 0f, out width, out height);
        }

        int at = (((height / 2) * width) + (width / 2)) * 4;
        return ((pixels[at], pixels[at + 1], pixels[at + 2]), scene.Renderer.ValidationErrors);
    }

    private static SceneRenderer Scene(OsWindow? window) => new(new RendererOptions
    {
        Surface = window is null ? RendererSurface.Headless : RendererSurface.Window(window.Handle),
        Width = 64,
        Height = 64,
        EnableValidation = true,
        DisableRayTracing = true,
    });

    // The window looks at a screen showing a new 64 by 32 picture. A red glowing wall stands 100 m aside, where only
    // a camera drawing into the picture can see it.
    private CameraPicture ScreenBesideARedWall()
    {
        var feed = _content.Picture(64, 32);
        _world.Spawn(new Camera(new Vector3(0f, 0f, 3f), Vector3.Zero));
        _world.Spawn(Transform.At(Vector3.Zero), new Model(_content.Mesh(Shapes.Quad(new Vector2(6f, 6f), Dark with { EmissiveTexture = feed.Texture }))));
        _world.Spawn(
            Transform.At(new Vector3(100f, 0f, 0f)),
            new Model(_content.Mesh(Shapes.Quad(new Vector2(20f, 20f), Dark with { Emissive = new Vector3(1f, 0f, 0f) }))));
        return feed;
    }

    private static OsWindow? Window() =>
        OperatingSystem.IsMacOS() ? null : new OsWindow(new WindowSetup("Picture camera test", 64, 64) { Hidden = true });

    [Theory]
    [Trait("Needs", "GPU")]
    [Trait("Speed", "Slow")]
    [InlineData(true)]
    [InlineData(false)]
    public void A_screen_glows_with_what_its_camera_faces(bool facesTheWall)
    {
        var feed = ScreenBesideARedWall();
        _world.Spawn(
            new Camera(new Vector3(100f, 0f, 3f), new Vector3(100f, 0f, facesTheWall ? 0f : 6f)),
            new DrawsTo(feed));
        using var window = Window();
        using var scene = Scene(window);

        var ((red, green, blue), messages) = Draw(scene, frames: 4);

        Assert.Equal(0, messages);
        if (facesTheWall)
        {
            Assert.True(red > 60 && red > green * 3 && red > blue * 3, $"The screen shows ({red}, {green}, {blue}).");
        }
        else
        {
            Assert.False(red > 60 && red > green * 3, $"The screen shows ({red}, {green}, {blue}).");
        }
    }

    [Fact]
    [Trait("Needs", "GPU")]
    [Trait("Speed", "Slow")]
    public void A_pictures_own_look_greys_what_its_camera_sees_at_its_lowest_quality()
    {
        var feed = ScreenBesideARedWall();
        var grey = new ArtLook { Name = "Grey", Finish = new PostSettings { Saturation = -1f } };
        _world.Spawn(
            new Camera(new Vector3(100f, 0f, 3f), new Vector3(100f, 0f, 0f)),
            new DrawsTo(feed) { Look = grey, Quality = PictureQuality.Lowest });
        using var window = Window();
        using var scene = Scene(window);

        var ((red, green, blue), messages) = Draw(scene, frames: 4);

        Assert.Equal(0, messages);
        Assert.True(red > 30 && Math.Abs(red - green) < 8 && Math.Abs(red - blue) < 8, $"The screen shows ({red}, {green}, {blue}).");
    }

    [Fact]
    [Trait("Needs", "GPU")]
    [Trait("Speed", "Slow")]
    public void A_picture_drawn_on_demand_keeps_what_it_showed_until_it_is_asked_again()
    {
        var feed = ScreenBesideARedWall();
        var camera = _world.Spawn(
            new Camera(new Vector3(100f, 0f, 3f), new Vector3(100f, 0f, 6f)),
            new DrawsTo(feed) { OnDemand = true });
        using var window = Window();
        using var scene = Scene(window);
        Draw(scene, frames: 2);

        // Turned to the wall, it still shows the sky it drew first, until asked.
        _world.Get<Camera>(camera) = new Camera(new Vector3(100f, 0f, 3f), new Vector3(100f, 0f, 0f));
        var (before, _) = Draw(scene, frames: 3);
        _world.Redraw(camera);
        var (after, messages) = Draw(scene, frames: 2);

        Assert.Equal(0, messages);
        Assert.False(before.Red > 60 && before.Red > before.Green * 3, $"Before it was asked, the screen shows {before}.");
        Assert.True(after.Red > 60 && after.Red > after.Green * 3, $"Once asked, the screen shows {after}.");
    }

    [Fact]
    [Trait("Needs", "GPU")]
    [Trait("Speed", "Slow")]
    public void A_screen_its_own_camera_sees_and_an_unloaded_picture_draw_without_a_validation_message()
    {
        var feed = _content.Picture(32, 32);
        var screen = _content.Mesh(Shapes.Quad(new Vector2(6f, 6f), Dark with { EmissiveTexture = feed.Texture }));
        var shown = _world.Spawn(Transform.At(Vector3.Zero), new Model(screen));
        _world.Spawn(new Camera(new Vector3(0f, 0f, 3f), Vector3.Zero));
        _world.Spawn(new Camera(new Vector3(0f, 0f, 3f), Vector3.Zero), new DrawsTo(feed));
        using var window = Window();
        using var scene = Scene(window);

        Assert.Equal(0, Draw(scene, frames: 4).Messages);

        // Its camera stays, still told to draw into it.
        _world.Destroy(shown);
        _content.Models.Unload(screen);
        _content.Unload(feed);

        Assert.Equal(0, Draw(scene, frames: 4).Messages);
    }
}
