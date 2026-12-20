using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

/// <summary>Simulated particles drawn with sprites through a scene renderer in a hidden window, alone, as the dynamic mesh ones are.</summary>
[Collection(DynamicMeshRenderTests.Name)]
public class SimulatedSpriteRenderTests
{
    private readonly Content _content = new(new MemoryContent());
    private readonly World _world = new();
    private readonly View _view = new();

    public SimulatedSpriteRenderTests()
    {
        _view.Sources = (_content, _world);
    }

    private TextureRef Solid(byte red, byte green, byte blue) =>
        _content.Texture(new GeneratedTexture(4, [.. Enumerable.Range(0, 16).SelectMany(_ => new[] { red, green, blue, (byte)255 })]));

    // One unlit particle 10 m across that lives for the whole test, filling the window the camera at 3 m looks through.
    private static ParticleEmitter Filling(TextureRef texture) => new ParticleEmitter(count: 1, lifetime: 100f, lifetimeSpread: 0f)
        .Simulated()
        .Size(10f, 10f, Easing.Linear, spread: 0f)
        .Sprite(new ParticleSprite(texture) { Unlit = true, StartAngle = 0f });

    // Draws a tick's frame at a time in a hidden 64 by 64 window, each twice as a screenshot settling does, and gives the
    // last one's middle pixel and the validation messages.
    private ((byte Red, byte Green, byte Blue) Middle, int Messages) Draw(SceneRenderer scene, int frames)
    {
        byte[] pixels = [];
        int width = 0;
        int height = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            _view.Begin(0f, tick: frame, tickSeconds: 1f / 60f);
            WorldFrame.Describe(_view, _world);
            scene.Capture(_view, _content, 64, 64, 0f, out _, out _);
            pixels = scene.Capture(_view, _content, 64, 64, 0f, out width, out height);
        }

        int at = (((height / 2) * width) + (width / 2)) * 4;
        return ((pixels[at], pixels[at + 1], pixels[at + 2]), scene.Renderer.ValidationErrors);
    }

    // A green texture is loaded first and the scene's own textures sit on the GPU too, so the red one's place in the
    // content isn't its slot on the GPU.
    [Fact]
    [Trait("Needs", "GPU")]
    [Trait("Speed", "Slow")]
    public void A_simulated_sprite_draws_with_its_own_texture_not_the_one_at_its_place_in_the_content()
    {
        Solid(0, 255, 0);
        var emitter = Filling(Solid(255, 0, 0)).Burst();
        _world.Spawn(new Camera(new Vector3(0f, 0f, 3f), Vector3.Zero));
        _world.Spawn(Transform.At(Vector3.Zero), new Emitter(emitter));
        using var window = OperatingSystem.IsMacOS() ? null : new OsWindow(new WindowSetup("Simulated sprite test", 64, 64) { Hidden = true });
        using var scene = new SceneRenderer(new RendererOptions
        {
            Surface = window is null ? RendererSurface.Headless : RendererSurface.Window(window.Handle),
            Width = 64,
            Height = 64,
            EnableValidation = true,
            DisableRayTracing = true,
        });

        var ((r, g, b), messages) = Draw(scene, frames: 60);

        Assert.Equal(0, messages);
        Assert.True(r > 150 && g < 60 && b < 60, $"The particle shows ({r}, {g}, {b}).");
    }
}
