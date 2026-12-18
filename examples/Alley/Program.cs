using System.Numerics;
using Rendition;
using Super;

Game.Run<AlleyGame>(new GameOptions { Title = "Alley", Width = 1600, Height = 900 });

public sealed class AlleyGame(World world, Content content) : IGame
{
    public void Load()
    {
        world.Spawn(new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One),
            new Model(content.Model("alley.glb")));

        // Match the 35 mm Blender camera after glTF converts +Y forward to -Z.
        var eye = new Vector3(0.32f, 1.48f, -0.65f);
        world.Spawn(new Camera(eye, eye + new Vector3(-0.20f, 0f, -1f), 0.5632f));
        world.Spawn(
            new Sun(Vector3.Normalize(new Vector3(-0.24f, 1f, 0.46f)), new Vector3(0.08f, 0.14f, 0.36f), CastsShadows: true),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.09f, 0.16f, 0.38f),
                Horizon = new Vector3(0.17f, 0.22f, 0.36f),
                Ground = new Vector3(0.06f, 0.045f, 0.08f),
                Brightness = 0.32f,
                Turbidity = 2.5f,
                Fog = new FogSettings(Density: 0.0045f, Height: 0f, Falloff: 0.12f, SunScatter: 0.1f),
            }),
            new Shadows(36f, Cascades: 2, SunSize: 0.03f),
            new AmbientOcclusion(0.95f, 1f),
            new MirrorPlane(0f));
        world.Spawn(new Finish(new PostSettings
        {
            Lens = new LensSettings { FocusDistance = 5.95f, Aperture = 1.6f, FocalLength = 35f },
            AutoExposure = false,
            Exposure = 1f,
            Bloom = 0.073f,
            Vignette = 0.28f,
            Contrast = 0.05f,
        }));

        // Low reflected light on the wet pavement.
        Light(0.74f, 8.85f, 0.62f, 2.3f, 0.012f, 0.62f, 3.65f);
        Light(-0.49f, 10.1f, 0.86f, 1.55f, 0.24f, 0.04f, 4.5f);

        Light(0.65f, 7.65f, 0.47f, 0.78f, 0.007f, 0.24f, 3.1f);
        Light(-0.25f, 8.25f, 0.51f, 0.93f, 0.19f, 0.032f, 3.4f);

        // Shop windows and cool fill along the bicycle.
        Light(-0.22f, 6.5f, 0.84f, 0.19f, 0.36f, 0.88f, 2.6f);
        Light(-0.74f, 4.65f, 1.03f, 1.28f, 0.48f, 0.16f, 2.65f, shadows: true);
        Light(0.1f, 5.3f, 1.6f, 0.28f, 0.39f, 0.84f, 3.8f);
        Light(-0.36f, 7.65f, 1.4f, 0.47f, 0.22f, 0.11f, 3f);

        // Paper lanterns, ramen sign, pavement sign and rear entrance.
        Light(-1.11f, 3.8f, 1.94f, 1.45f, 0.42f, 0.055f, 2.7f);
        Light(-0.82f, 6.17f, 2f, 2.9f, 1.1f, 0.28f, 3.4f, shadows: true);
        Light(-0.84f, 9.24f, 2f, 2.4f, 0.103f, 0.015f, 3f);
        Light(-0.82f, 12.16f, 2f, 2f, 0.09f, 0.014f, 3f);
        Light(1.24f, 4.87f, 1.84f, 2.2f, 0.008f, 0.42f, 2.3f, shadows: true);
        Light(1.18f, 5.46f, 1.9f, 1.5f, 0.008f, 0.28f, 2.5f);
        Light(-0.92f, 17.8f, 0.55f, 0.013f, 0.73f, 1.55f, 3f);
        Light(1.2f, 28.9f, 1.6f, 3f, 0.87f, 0.15f, 4f);

        Light(-0.9f, 32f, 2.1f, 0.27f, 0.57f, 1.38f, 4f);

        // Skylight through the canopy and hanging lamps.
        Light(0.32f, 7.1f, 3.85f, 1.48f, 3.6f, 9.4f, 5f);
        Light(0.25f, 14f, 4f, 0.34f, 0.62f, 1.74f, 4.7f);
        Light(-0.2f, 22f, 4f, 0.42f, 0.69f, 1.6f, 7f);
        Light(1.12f, 8.52f, 2.05f, 2.2f, 0.83f, 0.21f, 3.4f, shadows: true);
        Light(-1.03f, 13f, 2.3f, 1.8f, 0.64f, 0.14f, 4f);
        Light(1.04f, 15.46f, 2.14f, 2f, 0.76f, 0.17f, 4f);
        Light(1.1f, 21.13f, 2.33f, 2f, 0.71f, 0.18f, 4f);
        Light(-0.98f, 24f, 2.46f, 2f, 0.72f, 0.16f, 4f);
    }

    // Positions use Blender street coordinates, with distance measured down the alley.
    private void Light(float x, float distance, float height, float r, float g, float b, float range, bool shadows = false) =>
        world.Spawn(new PointLight(new Vector3(x, height, -distance), new Vector3(r, g, b), range)
        {
            Radius = 0.18f,
            Shadows = shadows,
        });

    public void Update(GameTime time) { }
}
