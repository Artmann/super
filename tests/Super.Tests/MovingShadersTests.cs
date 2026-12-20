using System.Numerics;
using Rendition;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Super.Tests;

public class MovingShadersTests
{
    private static readonly ShadowView Tile = new(Matrix4x4.CreateTranslation(1f, 2f, 3f), Vector3.Zero, 10f, 0, 0, 256);
    private static readonly MaterialHandle Plain = new(1);
    private static readonly MaterialHandle Waving = new(2);
    private static readonly MaterialHandle Shaking = new(3);
    private static readonly SurfaceShaderHandle Wave = new(4);
    private static readonly SurfaceShaderHandle Shake = new(5);
    private static readonly MaterialHandle Cutting = new(6);
    private static readonly SurfaceShaderHandle Cut = new(7);

    [Fact]
    public void Only_a_material_whose_shader_has_a_vertex_part_moves()
    {
        var moving = Moving();

        Assert.False(moving.Moves(Plain));
        Assert.True(moving.Moves(Waving));
        Assert.True(moving.Moves(Shaking));
    }

    [Fact]
    public void A_material_whose_shader_cuts_its_own_shadow_moves_until_the_shader_is_held()
    {
        var moving = Moving();

        Assert.True(moving.Moves(Cutting));

        moving.Hold([Cut]);

        Assert.False(moving.Moves(Cutting));
    }

    [Fact]
    public void A_shader_held_still_moves_nothing_and_the_others_still_do()
    {
        var moving = Moving();

        moving.Hold([Shake]);

        Assert.True(moving.Moves(Waving));
        Assert.False(moving.Moves(Shaking));
    }

    [Fact]
    public void A_shader_is_held_only_for_the_frames_that_name_it()
    {
        var moving = Moving();
        moving.Hold([Wave, Shake]);

        moving.Hold([Wave]);
        Assert.False(moving.Moves(Waving));
        Assert.True(moving.Moves(Shaking));

        moving.Hold([]);
        Assert.True(moving.Moves(Waving));
    }

    // Glass numbers its shaders apart, so one of them can share an opaque shader's index.
    [Fact]
    public void A_transparent_shader_held_still_holds_no_opaque_one_with_its_number()
    {
        var moving = Moving();

        moving.Hold([Shake with { Transparent = true }]);

        Assert.True(moving.Moves(Shaking));
    }

    [Fact]
    public void More_shaders_than_it_has_room_for_are_all_held()
    {
        var facts = new Dictionary<int, MaterialFacts>();
        var shaders = new SurfaceShaderHandle[9];
        for (int i = 0; i < shaders.Length; i++)
        {
            shaders[i] = new SurfaceShaderHandle(10 + i);
            facts[i] = Facts(shader: 10 + i, moves: true);
        }

        var moving = new MovingShaders(material => facts[material.Index]);
        moving.Hold(shaders);

        Assert.All(Enumerable.Range(0, shaders.Length), index => Assert.False(moving.Moves(new MaterialHandle(index))));
    }

    [Fact]
    public void Holding_shaders_and_asking_allocates_nothing()
    {
        var moving = Moving();
        SurfaceShaderHandle[] still = [Shake];
        moving.Hold(still);
        moving.Moves(Shaking);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            moving.Hold(still);
            moving.Moves(Shaking);
            moving.Moves(Waving);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // A surface that wobbles now and then: its tile is drawn every frame while it moves, once more when it is held
    // still, and kept from then on.
    [Fact]
    public void A_tile_with_a_caster_held_still_is_drawn_once_more_and_then_kept()
    {
        var moving = Moving();
        var cache = new ShadowTileCache();
        DrawItem[] casters = [Caster(Plain), Caster(Shaking)];

        Assert.True(Frame(cache, moving, casters, still: []));
        Assert.True(Frame(cache, moving, casters, still: []));

        Assert.True(Frame(cache, moving, casters, still: [Shake]));
        Assert.False(Frame(cache, moving, casters, still: [Shake]));
        Assert.False(Frame(cache, moving, casters, still: [Shake]));

        Assert.True(Frame(cache, moving, casters, still: []));
    }

    // One frame with one tile, and whether that tile is drawn.
    private static bool Frame(ShadowTileCache cache, MovingShaders moving, DrawItem[] casters, SurfaceShaderHandle[] still)
    {
        moving.Hold(still);
        cache.Begin(0);
        bool drawn = cache.NeedsDrawing(Tile, casters, default, _ => 0, moving.Moves);
        cache.End();
        return drawn;
    }

    private static MovingShaders Moving()
    {
        var facts = new Dictionary<int, MaterialFacts>
        {
            [Plain.Index] = Facts(shader: 0, moves: false),
            [Waving.Index] = Facts(Wave.Index, moves: true),
            [Shaking.Index] = Facts(Shake.Index, moves: true),
            [Cutting.Index] = Facts(Cut.Index, moves: false, cuts: true),
        };
        return new MovingShaders(material => facts[material.Index]);
    }

    private static MaterialFacts Facts(int shader, bool moves, bool cuts = false) =>
        new(MaterialFlags.None, shader, Cutouts: false, Wind: 0f, Fade: null, Glows: false, Subsurface: false, ShadowShape: 0, Moves: moves, Toon: false, CutsShadows: cuts);

    private static DrawItem Caster(MaterialHandle material) => new()
    {
        Mesh = new MeshHandle(1),
        IndexCount = 36,
        Material = material,
        Transform = Matrix4x4.Identity,
    };
}
