using System.Numerics;

namespace Rendition.Gpu.Tests;

// A cube with morph targets over a floor the sun throws its shadow on. Each test draws it morphed, and beside that a
// cube whose vertices were moved to the same place by hand, and the two pictures must match, shadow and shading too.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class MorphGpuTests(GpuFixture gpu)
{
    private const int Size = 256;
    private static readonly string[] Names = ["stretch", "lean"];

    // Stretch lifts the cube's upper corners by 0.4 and lean moves them 0.5 to the right, turning the normals of the
    // front to face up a little.
    private static readonly Vector3 Lift = new(0f, 0.4f, 0f);
    private static readonly Vector3 Lean = new(0.5f, 0f, 0f);
    private static readonly Vector3 Turn = new(0f, 0.6f, 0f);

    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(0f, 1f)]
    [InlineData(0.5f, 0.25f)]
    [InlineData(-0.5f, 1.5f)]
    public void Weights_move_the_vertices_by_their_share_of_each_target_added_up(float stretch, float lean)
    {
        int errors = gpu.ValidationErrors;
        byte[] rest = Picture(Cube(), [], []);
        byte[] expected = Picture(Cube(stretch, lean), [], []);
        byte[] morphed = Picture(Cube(), [Matrix4x4.Identity], [stretch, lean]);

        Assert.True(Differing(rest, expected) > 1000, "The moved cube looks like the one at rest.");
        AssertSame(expected, morphed);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Morphs_come_before_the_skin()
    {
        // The skin turns the cube a quarter over, so what a target lifts goes sideways.
        int errors = gpu.ValidationErrors;
        var turn = Matrix4x4.CreateRotationZ(MathF.PI / 2f);
        byte[] expected = Picture(Cube(1f, 0.5f), [turn], []);
        byte[] morphed = Picture(Cube(), [turn], [1f, 0.5f]);

        Assert.True(Differing(Picture(Cube(), [turn], []), expected) > 1000, "The moved cube looks like the one at rest.");
        AssertSame(expected, morphed);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_planar_reflection_shows_the_morphed_shape()
    {
        int errors = gpu.ValidationErrors;
        byte[] rest = Picture(Cube(), [], [], mirror: true);
        byte[] expected = Picture(Cube(1f, 0f), [], [], mirror: true);
        byte[] morphed = Picture(Cube(), [Matrix4x4.Identity], [1f, 0f], mirror: true);

        // The cube stands in the upper half and its reflection in the lower.
        int lower = rest.Length / 2;
        Assert.True(Differing(rest[lower..], expected[lower..]) > 500, "The moved cube's reflection looks like the one at rest.");
        AssertSame(expected, morphed);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Copies_in_one_frame_have_weights_of_their_own_beside_a_mesh_made_later()
    {
        // The second model's table goes after the first's, in a buffer the frames before have already used.
        int errors = gpu.ValidationErrors;
        Picture(Cube(), [Matrix4x4.Identity], [1f, 0f]);
        var assets = gpu.Renderer.Assets;
        var first = assets.CreateModel(Model(Cube()));
        gpu.RenderOneFrame();
        var second = assets.CreateModel(Model(Cube()));
        var lifted = assets.CreateModel(Model(Cube(1f, 0f), morphs: false));
        var leant = assets.CreateModel(Model(Cube(0f, 1f), morphs: false));
        try
        {
            var bones = new Matrix4x4[4];
            bones[0] = bones[2] = Matrix4x4.Identity;
            assets.Morph(first[0].Mesh, bones.AsSpan(0, 2), [1f, 0f]);
            assets.Morph(second[0].Mesh, bones.AsSpan(2, 2), [0f, 1f]);
            var (left, right) = (Placed(-0.6f), Placed(0.5f));

            byte[] expected = Capture([lifted[0] with { Transform = left }, leant[0] with { Transform = right }], []);
            byte[] morphed = Capture(
                [first[0] with { Transform = left, Bones = new BoneRange(0, 2) }, second[0] with { Transform = right, Bones = new BoneRange(2, 2) }], bones);

            AssertSame(expected, morphed);
        }
        finally
        {
            foreach (var model in (DrawItem[][])[first, second, lifted, leant])
            {
                assets.DestroyModel(model);
            }
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_morph_that_moves_a_shape_blurs_it_as_sliding_it_does_and_one_held_does_not()
    {
        // One target slides the whole cube half a metre right. Drawn at weight 0 and then 1, it moved as far as a cube
        // slid there, so motion blur smears both alike.
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var cube = Cube();
        var slide = new MorphTargets(["slide"], [.. cube.Select((_, vertex) => new MorphDelta(vertex, 0, Lean))]);
        var model = assets.CreateModel(Model(cube, targets: slide));
        try
        {
            var item = model[0] with { Key = 1 };
            var there = Matrix4x4.CreateTranslation(Lean);
            byte[] still = Moving(item with { Transform = there }, item with { Transform = there }, []);
            byte[] slid = Moving(item, item with { Transform = there }, []);
            var bones = new Matrix4x4[2];
            bones[0] = Matrix4x4.Identity;
            assets.Morph(item.Mesh, bones, [1f]);
            byte[] morphed = Moving(item, item with { Bones = new BoneRange(0, 2) }, bones);

            int blurred = Differing(still, slid);
            Assert.True(blurred > 500, $"Sliding the cube changed only {blurred} pixels.");
            AssertSame(slid, morphed);

            // Held at weight 1 it stands still, since last frame's weights are last frame's.
            var held = item with { Bones = new BoneRange(0, 2) };
            AssertSame(still, Moving(held, held, bones, bones));
        }
        finally
        {
            assets.DestroyModel(model);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private byte[] Moving(DrawItem before, DrawItem now, Matrix4x4[] bones, Matrix4x4[]? bonesBefore = null)
    {
        var view = gpu.View(DebugView.None) with { Off = RenderEffects.All & ~(RenderEffects.MotionBlur | RenderEffects.Materials | RenderEffects.EnvironmentLight) };
        view.Environment.Intensity = 1f;
        view.Bones = bonesBefore ?? [];
        gpu.Renderer.Render(view, [before]);
        gpu.Renderer.Render(view, [before]);
        view.Bones = bones;
        return gpu.Renderer.Capture(view, [now], out _, out _);
    }

    // The cube's vertices, with its targets' work done by hand to these shares.
    private static Vertex[] Cube(float stretch = 0f, float lean = 0f)
    {
        var (vertices, _) = TestMeshes.Cube();
        foreach (ref var vertex in vertices.AsSpan())
        {
            vertex.SetSkin([(0, 1f)]);
            vertex.Normal += vertex.Normal.Z > 0.5f ? lean * Turn : Vector3.Zero;
            vertex.Position += vertex.Position.Y > 0f ? stretch * Lift + lean * Lean : Vector3.Zero;
        }

        return vertices;
    }

    private ModelData Model(Vertex[] vertices, bool morphs = true, MorphTargets? targets = null)
    {
        var (_, indices) = TestMeshes.Cube();
        var deltas = new List<MorphDelta>();
        for (int v = 0; v < vertices.Length; v++)
        {
            bool upper = vertices[v].Position.Y > 0f;
            if (upper)
            {
                deltas.Add(new MorphDelta(v, 0, Lift));
            }

            var turn = vertices[v].Normal.Z > 0.5f ? Turn : Vector3.Zero;
            if (upper || turn != Vector3.Zero)
            {
                deltas.Add(new MorphDelta(v, 1, upper ? Lean : Vector3.Zero, turn));
            }
        }

        return new ModelData
        {
            Vertices = vertices,
            Indices = indices,
            Parts = [new ModelPart { IndexCount = (uint)indices.Length }],
            Materials = [new ModelMaterial { BaseColor = new Vector4(0.7f, 0.5f, 0.3f, 1f), Roughness = 0.7f, BaseColorTexture = -1, NormalTexture = -1, SurfaceTexture = -1, EmissiveTexture = -1, HeightTexture = -1, DetailColorTexture = -1, DetailNormalTexture = -1 }],
            Textures = [],
            Morphs = targets ?? (morphs ? new MorphTargets(Names, [.. deltas]) : null),
        };
    }

    private static Matrix4x4 Placed(float x) => Matrix4x4.CreateScale(0.6f) * Matrix4x4.CreateTranslation(x, 0f, 0f);

    // The picture of a cube in the middle, skinned by these matrices, if any, and morphed by these weights, if any.
    private byte[] Picture(Vertex[] vertices, Matrix4x4[] skin, float[] weights, bool mirror = false)
    {
        var assets = gpu.Renderer.Assets;
        var model = assets.CreateModel(Model(vertices, morphs: weights.Length > 0));
        try
        {
            Matrix4x4[] bones = [.. skin, .. new Matrix4x4[MorphTargets.WeightMatrices(weights.Length)]];
            if (weights.Length > 0)
            {
                assets.Morph(model[0].Mesh, bones, weights);
            }

            return Capture([model[0] with { Transform = Placed(0f), Bones = new BoneRange(0, bones.Length) }], bones, mirror);
        }
        finally
        {
            assets.DestroyModel(model);
        }
    }

    private byte[] Capture(DrawItem[] draws, Matrix4x4[] bones, bool mirror = false)
    {
        var (vertices, indices) = TestMeshes.Cube();
        var assets = gpu.Renderer.Assets;
        var shiny = assets.CreateMaterial(new Material { BaseColor = Vector4.One, Roughness = 0.02f, Metallic = 1f });
        var floor = assets.CreateDrawItem(vertices, indices, mirror ? shiny : gpu.Matte) with
        {
            Transform = Matrix4x4.CreateScale(4f, 0.1f, 4f) * Matrix4x4.CreateTranslation(0f, -0.55f, 0f),
        };
        try
        {
            var view = gpu.View(DebugView.None);
            view.View = Matrix4x4.CreateLookAt(new Vector3(0f, 0.9f, 3f), Vector3.Zero, Vector3.UnitY);
            view.CameraPosition = new Vector3(0f, 0.9f, 3f);
            view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.EnvironmentLight | RenderEffects.SunShadows);
            view.Environment.Intensity = 0.4f;
            view.Lights = new[] { new DirectionalLight { Direction = Vector3.Normalize(new Vector3(-0.6f, 1f, 0.5f)), Radiance = new Vector3(2.5f), CastsShadow = true } };
            view.Shadows = new ShadowSettings { Radius = 4f };
            view.Bones = bones;
            if (mirror)
            {
                view.Extras = view.Extras with { ReflectionPlane = new ReflectionPlane(-0.5f) };
                view.Off &= ~(RenderEffects.PlanarReflections | RenderEffects.Specular);
                view.View = Matrix4x4.CreateLookAt(view.CameraPosition, new Vector3(0f, -0.6f, 0f), Vector3.UnitY);
                // The mirror takes its size from the frame before.
                gpu.Renderer.Render(view, [floor, .. draws]);
            }

            return gpu.Renderer.Capture(view, [floor, .. draws], out _, out _);
        }
        finally
        {
            assets.DestroyMesh(floor.Mesh);
            assets.DestroyMaterial(shiny);
        }
    }

    private static int Differing(byte[] a, byte[] b, int by = 8)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            count += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > by ? 1 : 0;
        }

        return count;
    }

    // Rounding can put a pixel on an edge in one picture and not the other.
    private static void AssertSame(byte[] expected, byte[] actual)
    {
        int differing = Differing(expected, actual);
        Assert.True(differing <= Size * Size / 2000, $"{differing} pixels differ from the shape moved by hand.");
    }
}
