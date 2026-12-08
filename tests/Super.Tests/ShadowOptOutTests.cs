using System.Numerics;
using Rendition;
using Rendition.Passes;


namespace Super.Tests;

/// <summary>A surface that casts no shadow at all: its flag, the shadow pass, and what the sun's shadows are fitted to.</summary>
public class ShadowOptOutTests
{
    [Fact]
    public void A_surface_with_no_shadows_sets_the_flag()
    {
        var flags = SurfaceMaterials.FlagsOf(new Surface { Features = SurfaceFeatures.NoShadows });

        Assert.Equal(MaterialFlags.NoShadows, flags & MaterialFlags.NoShadows);
        Assert.Equal(MaterialFlags.None, SurfaceMaterials.FlagsOf(new Surface()) & MaterialFlags.NoShadows);
    }

    [Fact]
    public void A_material_with_no_shadows_is_left_out_of_the_shadow_pass_only()
    {
        Assert.False(SceneDraws.Belongs(new DrawItem(), MaterialFlags.NoShadows, ScenePass.Shadow));
        Assert.True(SceneDraws.Belongs(new DrawItem(), MaterialFlags.NoShadows, ScenePass.Opaque));
    }

    [Fact]
    public void A_material_with_no_light_shadows_stays_in_the_shadow_pass()
    {
        Assert.True(SceneDraws.Belongs(new DrawItem(), MaterialFlags.NoLightShadows, ScenePass.Shadow));
    }

    [Fact]
    public void The_suns_shadows_are_not_fitted_to_a_draw_that_casts_none()
    {
        DrawItem[] draws = [At(new Vector3(1f, 0f, 0f), material: 1), At(new Vector3(2f, 0f, 0f), material: 2)];
        var measured = new DrawBalls();

        measured.Measure(draws, [default, new PartDetail(Vector3.Zero, 0.5f, [])], castsNoShadow: material => material == new MaterialHandle(2));

        Assert.Equal(2, measured.Balls.Length);
        Assert.Equal(1, measured.Casters.Length);
        Assert.Equal(1f, measured.Casters[0].X);
    }

    private static DrawItem At(Vector3 position, int material) => new()
    {
        IndexCount = 300,
        Material = new MaterialHandle(material),
        Transform = Matrix4x4.CreateTranslation(position),
        Detail = new DetailHandle(1),
    };
}
