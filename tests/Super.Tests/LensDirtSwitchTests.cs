using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

public class LensDirtSwitchTests
{
    [Fact]
    [Trait("Needs", "GPU")]
    [Trait("Speed", "Slow")]
    public void The_graphics_switch_draws_the_picture_with_a_clean_lens()
    {
        var content = new Content(new MemoryContent());
        var dirt = content.Texture(new GeneratedTexture(1, 1, [255, 255, 255, 255]));
        var clean = new PostSettings { Tonemapper = Tonemapper.None };
        var dirty = clean with { Lens = new() { Dirt = new LensDirt(dirt, 1f) } };
        var graphics = new Graphics();
        using var window = OperatingSystem.IsMacOS() ? null : new OsWindow(new WindowSetup("Lens dirt test", 64, 64) { Hidden = true });
        using var scene = new SceneRenderer(new RendererOptions
        {
            Surface = window is null ? RendererSurface.Headless : RendererSurface.Window(window.Handle),
            Width = 64,
            Height = 64,
            DisableRayTracing = true,
        });

        byte[] withoutDirt = Shot(clean);
        byte[] withDirt = Shot(dirty);
        graphics.Picture.LensDirt = false;
        byte[] switchedOff = Shot(dirty);

        Assert.True(withDirt[0] > withoutDirt[0] + 20, $"The dirt took the picture from {withoutDirt[0]} to only {withDirt[0]}.");
        // The dither moves every frame, so a pixel may round the other way.
        Assert.InRange(switchedOff[0], withoutDirt[0] - 2, withoutDirt[0] + 2);

        byte[] Shot(PostSettings finish)
        {
            var view = new View();
            view.Camera(Vector3.UnitZ, Vector3.Zero);
            view.Surroundings.Background(new Vector3(0.1f));
            view.Effects.Finish(finish);
            RendererGraphics.Apply(scene, graphics, hidden: true);
            return scene.Capture(view, content, 64, 64, 0f, out _, out _);
        }
    }
}
