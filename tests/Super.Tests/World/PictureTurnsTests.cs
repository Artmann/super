using Rendition;
using Super.Testing;

namespace Super.Tests;

public class PictureTurnsTests
{
    private readonly Content _content = new(new MemoryContent());
    private readonly PictureTurns _turns = new();

    private (Entity Camera, DrawsTo To, Camera Shot) Shot(int id, DrawsTo? to = null) =>
        (new Entity(id, 0), to ?? new DrawsTo(_content.Picture(8, 8)), default);

    // Chooses for one frame and gives the ids of the cameras that draw, smallest first.
    private int[] Frame((Entity Camera, DrawsTo To, Camera Shot)[] shots, int most = 4)
    {
        var copy = shots.ToArray();
        int count = _turns.Choose(copy, most, _content);
        return copy[..count].Select(shot => shot.Camera.Id).Order().ToArray();
    }

    [Fact]
    public void Cameras_drawn_each_frame_all_draw_every_frame()
    {
        var shots = new[] { Shot(1), Shot(2), Shot(3) };

        Assert.Equal([1, 2, 3], Frame(shots));
        Assert.Equal([1, 2, 3], Frame(shots));
        Assert.Equal([1, 2, 3], Frame(shots));
    }

    [Fact]
    public void Four_cameras_drawn_every_fourth_frame_take_turns_one_a_frame()
    {
        var shots = Enumerable.Range(0, 4).Select(id => Shot(id, new DrawsTo(_content.Picture(8, 8)) { Every = 4 })).ToArray();

        // All draw the first frame, as none has a picture yet; from then on one a frame, in turn.
        Assert.Equal([0, 1, 2, 3], Frame(shots));
        int[][] after = [.. Enumerable.Range(0, 8).Select(_ => Frame(shots))];

        Assert.Equal([[3], [2], [1], [0], [3], [2], [1], [0]], after);
    }

    [Fact]
    public void A_camera_drawn_on_demand_draws_once_then_only_when_asked()
    {
        var world = new World();
        var camera = world.Spawn(new DrawsTo(_content.Picture(8, 8)) { OnDemand = true });
        (Entity, DrawsTo, Camera)[] Now() => [(camera, world.Get<DrawsTo>(camera), default)];

        Assert.Equal([camera.Id], Frame(Now()));
        Assert.Empty(Frame(Now()));
        Assert.Empty(Frame(Now()));

        // Asking twice before a frame draws it once.
        world.Redraw(camera);
        world.Redraw(camera);

        Assert.Equal([camera.Id], Frame(Now()));
        Assert.Empty(Frame(Now()));
    }

    [Fact]
    public void Past_the_most_a_frame_the_cameras_left_out_draw_first_next_frame()
    {
        var shots = new[] { Shot(1), Shot(2), Shot(3) };

        var first = Frame(shots, most: 2);
        var second = Frame(shots, most: 2);

        Assert.Equal(2, first.Length);
        int leftOut = Assert.Single(new[] { 1, 2, 3 }.Except(first));
        Assert.Contains(leftOut, second);
        Assert.Equal(2, second.Length);
    }

    [Fact]
    public void No_camera_draws_when_none_may()
    {
        Assert.Empty(Frame([Shot(1)], most: 0));
    }

    [Fact]
    public void A_picture_skipping_frames_has_no_anti_aliasing_or_occlusion_history()
    {
        var picture = _content.Picture(8, 8);

        Assert.Equal(RenderEffects.None, PictureShots.Leaves(new DrawsTo(picture) { Every = 1 }));
        Assert.Equal(
            RenderEffects.AntiAliasing | RenderEffects.OcclusionHistory,
            PictureShots.Leaves(new DrawsTo(picture) { Every = 2 }));
        Assert.Equal(
            RenderEffects.AntiAliasing | RenderEffects.OcclusionHistory,
            PictureShots.Leaves(new DrawsTo(picture) { OnDemand = true }));
    }

    [Fact]
    public void A_picture_can_leave_out_particles_and_decals()
    {
        var picture = new Content().Picture(8, 8);

        Assert.Equal(RenderEffects.Particles, PictureShots.Leaves(new DrawsTo(picture) { NoParticles = true }));
        Assert.Equal(RenderEffects.Decals, PictureShots.Leaves(new DrawsTo(picture) { NoDecals = true }));
    }

    [Fact]
    public void A_picture_cant_be_drawn_every_negative_frames()
    {
        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => new DrawsTo(_content.Picture(8, 8)) { Every = -1 });

        Assert.StartsWith("A picture can't be drawn every fewer than 0 frames.", problem.Message);
    }

    [Fact]
    public void Redrawing_an_entity_without_a_picture_explains_why_not()
    {
        var world = new World();
        var entity = world.Spawn(default(Camera));

        var problem = Assert.Throws<ArgumentException>(() => world.Redraw(entity));

        Assert.StartsWith($"Entity {entity.Id} has no DrawsTo, so it has no picture to draw.", problem.Message);
    }

    [Fact]
    public void Picture_cameras_a_frame_go_from_0_to_64_and_low_draws_2()
    {
        var drawing = new GraphicsDrawing { PictureCameras = 0 };
        drawing.PictureCameras = 64;

        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => drawing.PictureCameras = 65);

        Assert.StartsWith("Picture cameras can be from 0 to 64 a frame.", problem.Message);
        Assert.Equal(4, new Graphics().Drawing.PictureCameras);
        Assert.Equal(2, Graphics.For(GraphicsQuality.Low).Drawing.PictureCameras);
    }
}
