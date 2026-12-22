using System.Numerics;
using Rendition;

namespace Super.Tests;

public class EmptySceneTests
{
    private const RenderEffects OnSurfaces = RenderEffects.AmbientOcclusion | RenderEffects.ScreenBounce | RenderEffects.Reflections;

    [Fact]
    public void A_view_with_an_interface_over_a_colour_is_empty()
    {
        var view = new FrameView { Extras = new FrameExtras { Overlay = new OverlayQuad[1] } };

        Assert.True(EmptyScene.Is(view, default));
    }

    [Theory]
    [InlineData("particles")]
    [InlineData("simulated particles")]
    [InlineData("decals")]
    [InlineData("grass")]
    [InlineData("lines")]
    [InlineData("grids")]
    [InlineData("placed parts")]
    [InlineData("fog")]
    [InlineData("a fog volume")]
    [InlineData("water")]
    [InlineData("a picture camera")]
    [InlineData("a picture from above")]
    [InlineData("a split")]
    [InlineData("a debug view")]
    public void Anything_in_the_world_makes_it_not_empty(string thing)
    {
        var view = new FrameView();
        switch (thing)
        {
            case "particles": view.Extras.Particles = new Particle[1]; break;
            case "simulated particles": view.Extras.Simulated = new SimulatedParticleDraw[1]; break;
            case "decals": view.Extras.Decals = new DecalDraw[1]; break;
            case "grass": view.Extras.Grass = new GrassDraw[1]; break;
            case "lines": view.Extras.Lines = new LineDraw[1]; break;
            case "grids": view.Extras.GridOverlays = new GridOverlayDraw[1]; break;
            case "placed parts": view.Extras.ShaderInputs = new FrameShaderInputs([], [], placed: new PlacedDraw[1]); break;
            case "fog": view.Weather.Fog = new FogSettings(0.01f); break;
            case "a fog volume": view.Extras.FogVolumes = new FogVolumeDraw[1]; break;
            case "water": view.Weather.Water = view.Weather.Water with { Absorption = Vector3.One }; break;
            case "a picture camera": view.Extras.Pictures = new PictureCamera[1]; break;
            case "a picture from above": view.Extras.OverheadCapture = default(OverheadCapture); break;
            case "a split": view.Picture.Split = default(SplitSettings); break;
            case "a debug view": view.Picture.DebugView = DebugView.Hidden; break;
            default: throw new ArgumentException(thing);
        }

        Assert.False(EmptyScene.Is(view, default));
    }

    [Fact]
    public void Draws_only_pictures_see_count_too()
    {
        Assert.False(EmptyScene.Is(new FrameView(), new FrameDrawList(new DrawItem[1], sceneCount: 0)));
    }

    [Fact]
    public void A_plain_background_needs_no_smoothing_or_blur()
    {
        Assert.Equal(OnSurfaces | RenderEffects.AntiAliasing | RenderEffects.MotionBlur, EmptyScene.Off(new FrameView(), upscales: false));
    }

    [Fact]
    public void A_sky_a_light_or_an_upscaler_keeps_the_smoothing()
    {
        var sky = new FrameView { Environment = new EnvironmentSettings { ShowAsBackground = true } };

        Assert.Equal(OnSurfaces, EmptyScene.Off(sky, upscales: false));
        Assert.Equal(OnSurfaces, EmptyScene.Off(new FrameView { Lights = new DirectionalLight[1] }, upscales: false));
        Assert.Equal(OnSurfaces, EmptyScene.Off(new FrameView { LocalLights = new LocalLight[1] }, upscales: false));
        Assert.Equal(OnSurfaces, EmptyScene.Off(new FrameView(), upscales: true));
    }
}
