using System.Numerics;

namespace Rendition.Gpu.Tests;

// The sun's shadow stays where it is on the ground while the camera moves, and a caster far up-sun still casts into
// the near cascade. Each test lights a floor with one sun and nothing else, with the fixed shadow filter, so nothing
// but the shadow map decides what the floor reads.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class ShadowStabilityGpuTests(GpuFixture gpu)
{
    private const int Size = 256;
    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(1f, 2f, 0.5f));
    private static readonly DirectionalLight[] Suns = [new() { Direction = Sun, Radiance = new Vector3(3f), CastsShadow = true }];

    // Everything off but the sun's shadows, the materials and culling. Soft shadows are off too, so the filter has no noise.
    private const RenderEffects Plain = RenderEffects.All
        & ~(RenderEffects.SunShadows | RenderEffects.Materials | RenderEffects.Culling | RenderEffects.Specular);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_post_s_shadow_reads_the_same_on_the_ground_as_the_camera_moves(bool glass)
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = TestMeshes.Cube();
        var cube = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte);
        // Half-clear glass keeps about half of the map's texels, in an ordered pattern.
        var material = glass
            ? gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 0.5f), Flags = MaterialFlags.Transparent })
            : gpu.Matte;
        gpu.RenderOneFrame(); // Uploads the mesh.
        try
        {
            DrawItem[] draws =
            [
                Floor(cube),
                cube with { Material = material, Transform = Matrix4x4.CreateScale(1f, 2f, 1f) * Matrix4x4.CreateTranslation(0f, 1f, 0f) },
            ];

            // A line on the floor from the sunlit side into the post's shadow, which falls towards -x and -z.
            var from = new Vector3(-2.2f, 0f, -0.9f);
            var to = new Vector3(-0.7f, 0f, -0.15f);
            var target = new Vector3(-1.2f, 0f, -0.4f);
            var eye = target + new Vector3(0f, 3f, 2f);
            float[] still = Profile(eye, target, draws, from, to);
            Assert.True(still[0] - still[^1] > 40f, $"The line should run from sunlight, {still[0]:F0}, into the shadow, {still[^1]:F0}.");

            // The map's texels are 12.5 cm, far wider than a pixel, and each step moves the camera a third of one, so
            // the map moves on by a whole texel every few steps.
            for (int step = 1; step <= 12; step++)
            {
                var moved = new Vector3(0.0417f * step, 0f, 0.031f * step);
                float[] profile = Profile(eye + moved, target + moved, draws, from, to);
                float most = 0f;
                for (int i = 0; i < still.Length; i++)
                {
                    most = MathF.Max(most, MathF.Abs(still[i] - profile[i]));
                }

                Assert.True(most <= 4f, $"After {step} steps the floor reads up to {most:F1} levels differently.");
            }

            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(cube.Mesh);
            if (glass)
            {
                gpu.Renderer.Assets.DestroyMaterial(material);
            }
        }
    }

    [Fact]
    public void A_slab_thirty_radii_up_sun_shadows_the_floor_in_the_near_cascade()
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = TestMeshes.Cube();
        var cube = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte);
        gpu.RenderOneFrame(); // Uploads the mesh.
        try
        {
            // A slab a metre across, 120 m towards the sun from the middle of the picture: 30 of the cascade's 4 m radii.
            var slab = cube with { Transform = Matrix4x4.CreateScale(1f, 0.2f, 1f) * Matrix4x4.CreateTranslation(Sun * 120f) };
            var eye = new Vector3(0f, 3f, 0.5f);

            byte[] open = gpu.Renderer.Capture(View(eye, Vector3.Zero, radius: 4f), [Floor(cube)], out _, out _);
            byte[] shaded = gpu.Renderer.Capture(View(eye, Vector3.Zero, radius: 4f), [Floor(cube), slab], out _, out _);

            float lit = TestPixels.BrightnessAround(open, Size, 0.5f);
            float under = TestPixels.BrightnessAround(shaded, Size, 0.5f);
            float beside = TestPixels.BrightnessAround(shaded, Size, 0.1f, 0.1f);
            Assert.True(lit - under > 40f, $"The slab should shadow the middle of the floor: {under:F0} against {lit:F0} without it.");
            Assert.True(MathF.Abs(lit - beside) <= 2f, $"Beside the shadow the floor reads {beside:F0}, not the {lit:F0} it does without the slab.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(cube.Mesh);
        }
    }

    private static DrawItem Floor(DrawItem cube) =>
        cube with { Transform = Matrix4x4.CreateScale(60f, 0.1f, 60f) * Matrix4x4.CreateTranslation(0f, -0.05f, 0f) };

    private FrameView View(Vector3 eye, Vector3 target, float radius)
    {
        var view = gpu.View(DebugView.None);
        view.View = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);
        view.CameraPosition = eye;
        view.Lights = Suns;
        view.Shadows = new ShadowSettings { Radius = radius, Cascades = 1, ContactLength = 0f, Center = target };
        view.Off = Plain;
        return view;
    }

    // The green of 64 points along a line on the floor, each read where the view shows it, between the pixels round it.
    private float[] Profile(Vector3 eye, Vector3 target, DrawItem[] draws, Vector3 from, Vector3 to)
    {
        var view = View(eye, target, radius: 128f);
        var viewProjection = view.View * view.Projection;
        byte[] pixels = gpu.Renderer.Capture(view, draws, out _, out _);
        float[] profile = new float[64];
        for (int i = 0; i < profile.Length; i++)
        {
            var clip = Vector4.Transform(new Vector4(Vector3.Lerp(from, to, i / (profile.Length - 1f)), 1f), viewProjection);
            float x = (clip.X / clip.W * 0.5f + 0.5f) * Size - 0.5f;
            float y = (clip.Y / clip.W * 0.5f + 0.5f) * Size - 0.5f;
            int left = (int)MathF.Floor(x);
            int top = (int)MathF.Floor(y);
            float across = x - left;
            float down = y - top;
            profile[i] = float.Lerp(
                float.Lerp(Green(pixels, left, top), Green(pixels, left + 1, top), across),
                float.Lerp(Green(pixels, left, top + 1), Green(pixels, left + 1, top + 1), across),
                down);
        }

        return profile;
    }

    private static float Green(byte[] pixels, int x, int y) => pixels[(y * Size + x) * 4 + 1];
}
