using System.Numerics;

namespace Rendition.Gpu.Tests;

// The point and spot lights' shadows share one atlas, and a frame draws again only the tiles whose light or casters
// moved. The rest keep the depths an earlier frame drew, so the atlas must keep its contents from frame to frame.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class ShadowAtlasGpuTests(GpuFixture gpu)
{
    private const int Size = 256;

    [Fact]
    public void A_still_lights_shadow_tile_kept_while_another_light_moves_shades_as_when_it_was_drawn()
    {
        int errors = gpu.ValidationErrors;
        var (quadVertices, quadIndices) = TestMeshes.Quad();
        var (cubeVertices, cubeIndices) = TestMeshes.Cube();
        var quad = gpu.Renderer.Assets.CreateMesh(quadVertices, quadIndices);
        var cube = gpu.Renderer.Assets.CreateMesh(cubeVertices, cubeIndices);
        try
        {
            gpu.RenderOneFrame(); // Uploads the meshes.
            DrawItem[] draws =
            [
                Draw(quad, quadIndices.Length, Matrix4x4.CreateScale(4f) * Matrix4x4.CreateTranslation(0f, 0f, -1f)),
                Draw(cube, cubeIndices.Length, Matrix4x4.CreateScale(0.3f)),
            ];

            // The still light's cube throws its shadow on the wall left of the cube, where this looks.
            var still = Spot(2101, new Vector3(0.6f, 0.3f, 1.5f), casts: true);
            var unshadowed = Shade(draws, [Spot(2101, still.Position, casts: false), Spot(2102, new Vector3(-0.6f, 0.3f, 1.5f), casts: true)]);
            var drawn = Shade(draws, [still, Spot(2102, new Vector3(-0.6f, 0.3f, 1.5f), casts: true)]);
            Assert.True(TestPixels.Brightness(unshadowed) - TestPixels.Brightness(drawn) > 10f,
                $"The cube's shadow should darken the wall: {TestPixels.Show(drawn)} against {TestPixels.Show(unshadowed)} unshadowed.");

            // The other light steps aside and back, so its tile is drawn again each frame and the still light's is kept.
            Shade(draws, [still, Spot(2102, new Vector3(-0.58f, 0.3f, 1.5f), casts: true)]);
            var kept = Shade(draws, [still, Spot(2102, new Vector3(-0.6f, 0.3f, 1.5f), casts: true)]);

            TestPixels.AssertNear(drawn, kept, 2f, "the wall in the still light's kept shadow");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(cube);
            gpu.Renderer.Assets.DestroyMesh(quad);
        }
    }

    [Fact]
    public void A_shadow_stays_when_more_lights_make_the_atlas_grow()
    {
        int errors = gpu.ValidationErrors;
        var (quadVertices, quadIndices) = TestMeshes.Quad();
        var (cubeVertices, cubeIndices) = TestMeshes.Cube();
        var quad = gpu.Renderer.Assets.CreateMesh(quadVertices, quadIndices);
        var cube = gpu.Renderer.Assets.CreateMesh(cubeVertices, cubeIndices);
        try
        {
            gpu.RenderOneFrame(); // Uploads the meshes.
            DrawItem[] draws =
            [
                Draw(quad, quadIndices.Length, Matrix4x4.CreateScale(4f) * Matrix4x4.CreateTranslation(0f, 0f, -1f)),
                Draw(cube, cubeIndices.Length, Matrix4x4.CreateScale(0.3f)),
            ];
            var still = Spot(2111, new Vector3(0.6f, 0.3f, 1.5f), casts: true);
            var alone = Shade(draws, [still]);

            // Dark lights that cast shadows: their tiles need the largest atlas, and they change nothing else.
            var others = Enumerable.Range(0, 80)
                .Select(i => Spot(2200 + i, new Vector3(-0.6f, 0.3f, 1.5f + i * 0.001f), casts: true) with { Radiance = new Vector3(1e-6f) });
            var among = Shade(draws, [still, .. others]);
            var kept = Shade(draws, [still]);

            TestPixels.AssertNear(alone, among, 2f, "the shadow in the frame the atlas grew");
            TestPixels.AssertNear(alone, kept, 2f, "the shadow in the grown atlas");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMesh(cube);
            gpu.Renderer.Assets.DestroyMesh(quad);
        }
    }

    // The wall where the still light's shadow falls, in a frame lit by the lights given.
    private Vector3 Shade(DrawItem[] draws, LocalLight[] lights)
    {
        var view = gpu.View(DebugView.None);
        view.LocalLights = lights;
        view.Lights = [];
        return TestPixels.Around(gpu.Renderer.Capture(view, draws, out _, out _), Size, 0.36f, 0.58f);
    }

    // A spot light pointing at the middle of the wall.
    private static LocalLight Spot(int key, Vector3 position, bool casts) => new()
    {
        Key = key,
        Position = position,
        Direction = Vector3.Normalize(new Vector3(0f, 0f, -1f) - position),
        Radiance = new Vector3(20f),
        Range = 10f,
        InnerAngle = 0.4f,
        OuterAngle = 0.7f,
        CastsShadow = casts,
    };

    private DrawItem Draw(MeshHandle mesh, int indexCount, Matrix4x4 transform) => new()
    {
        Mesh = mesh,
        IndexCount = (uint)indexCount,
        Material = gpu.Matte,
        Transform = transform,
    };
}
