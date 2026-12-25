using System.Numerics;
using Rendition;

namespace Super.Tests;

public sealed class MorphTargetTests
{
    private static readonly string[] Names = ["smile", "blink"];

    [Fact]
    public void A_table_says_where_each_vertexs_deltas_start_and_then_lists_them_by_vertex()
    {
        // Four vertices need five starts, which fit in the table's first matrix, so the deltas start in the second.
        var targets = new MorphTargets(Names,
        [
            new MorphDelta(3, 0, new Vector3(7f, 8f, 9f)),
            new MorphDelta(1, 1, new Vector3(1f, 2f, 3f), new Vector3(4f, 5f, 6f), new Vector3(0.1f, 0.2f, 0.3f)),
            new MorphDelta(1, 0, Vector3.UnitX),
        ]);

        var table = targets.Table(vertexCount: 4);

        Assert.Equal(4, table.Length);
        Assert.Equal([1f, 1f, 3f, 3f, 4f], [table[0].M11, table[0].M12, table[0].M13, table[0].M14, table[0].M21]);
        Assert.Equal(new Vector4(1f, 0f, 0f, 0f), table[1].X);
        Assert.Equal(new Vector4(1f, 2f, 3f, 1f), table[2].X);
        Assert.Equal(new Vector4(4f, 5f, 6f, 0f), table[2].Y);
        Assert.Equal(new Vector4(0.1f, 0.2f, 0.3f, 0f), table[2].Z);
        Assert.Equal(new Vector4(7f, 8f, 9f, 0f), table[3].X);
    }

    [Fact]
    public void Weights_go_after_the_skin_matrices_which_still_move_a_point_as_before()
    {
        // Two joints, then 17 weights, which take two matrices.
        var bones = new Matrix4x4[4];
        bones[0] = Matrix4x4.CreateTranslation(1f, 2f, 3f);
        bones[1] = Matrix4x4.CreateTranslation(4f, 5f, 6f);
        var weights = new float[17];
        (weights[0], weights[5], weights[16]) = (0.5f, 0.25f, 0.75f);

        MorphTargets.Write(bones, table: 40000, weights);

        Assert.Equal((40000f, 2f), (bones[0].M14, bones[0].M24));
        Assert.Equal(new Vector3(1f, 2f, 3f), Vector3.Transform(Vector3.Zero, bones[0]));
        Assert.Equal(Matrix4x4.CreateTranslation(4f, 5f, 6f), bones[1]);
        Assert.Equal((0.5f, 0.25f, 0.75f), (bones[2].M11, bones[2].M22, bones[3].M11));
    }

    [Fact]
    public void Weights_without_a_skin_matrix_before_them_are_refused()
    {
        var problem = Assert.Throws<ArgumentException>(() => MorphTargets.Write(new Matrix4x4[1], table: 5, [1f]));

        Assert.Contains("1 weights need 1 matrices after at least one skin matrix, not 1 in all.", problem.Message);
    }

    [Theory]
    [InlineData(0, 2, "A delta is for vertex 0 and target 2, but there are 2 targets.")]
    [InlineData(-1, 0, "A delta is for vertex -1 and target 0, but there are 2 targets.")]
    [InlineData(4, 1, "Target blink moves vertex 4 twice.")]
    public void A_delta_that_cant_be_is_refused(int vertex, int target, string expected)
    {
        var problem = Assert.Throws<ArgumentException>(
            () => new MorphTargets(Names, [new MorphDelta(4, 1, Vector3.One), new MorphDelta(vertex, target, Vector3.One)]));

        Assert.Contains(expected, problem.Message);
    }

    [Fact]
    public void A_delta_for_a_vertex_the_mesh_hasnt_got_is_refused()
    {
        var targets = new MorphTargets(Names, [new MorphDelta(4, 0, Vector3.One)]);

        var problem = Assert.Throws<ArgumentException>(() => targets.Table(vertexCount: 4));

        Assert.Contains("A morph target moves vertex 4, but the mesh has 4.", problem.Message);
    }

    [Fact]
    public void The_culling_ball_reaches_as_far_as_a_vertexs_targets_can_take_it_together()
    {
        // Vertex 0 goes 3 with one target and 4 with the other. Vertex 1 goes 5 with one.
        var targets = new MorphTargets(Names, [new MorphDelta(0, 0, 3f * Vector3.UnitX), new MorphDelta(0, 1, 4f * Vector3.UnitY), new MorphDelta(1, 0, 5f * Vector3.UnitX)]);

        Assert.Equal(7f, targets.Reach);
        Assert.Equal((18f, Vector3.Zero), Grown(new PartDetail(Vector3.Zero, 2f, [], 0f, Vector3.One).Grown(2f, targets.Reach)));

        static (float, Vector3) Grown(PartDetail part) => (part.Radius, part.HalfSize);
    }

    [Fact]
    public void A_freed_tables_place_goes_to_the_next_that_fits_and_the_rest_stay()
    {
        var tables = new MorphTables();
        int first = tables.Add(Filled(3, 1f));
        int second = tables.Add(Filled(2, 2f));
        tables.Remove(first);

        int large = tables.Add(Filled(4, 3f));
        int small = tables.Add(Filled(1, 4f));

        Assert.Equal((0, 3, 5, 0), (first - MorphTables.First, second - MorphTables.First, large - MorphTables.First, small - MorphTables.First));
        Assert.Equal(9, tables.Length);
        Assert.Equal(4, tables.Version);
        var into = new Matrix4x4[9];
        tables.CopyTo(into);
        Assert.Equal([4f, 0f, 0f, 2f, 2f, 3f, 3f, 3f, 3f], into.Select(matrix => matrix.M11));
    }

    [Fact]
    public void A_model_file_keeps_its_targets_and_its_clips_weights()
    {
        var vertex = new Vertex();
        vertex.SetSkin([(1, 1f)]);
        var skeleton = Animation.TestRig.Skeleton().WithMorphs(Names).WithBounds([vertex]);
        var bytes = new ModelData
        {
            Vertices = [vertex, vertex, vertex],
            Indices = [0, 1, 2],
            Parts = [new ModelPart { IndexCount = 3 }],
            Materials = [new ModelMaterial { BaseColor = Vector4.One }],
            Textures = [],
            Skeleton = skeleton,
            Clips = [Animation.TestRig.Idle().WithMorphWeights([0f, 1f, 0.5f, 0f]), Animation.TestRig.Move()],
            Morphs = new MorphTargets(Names, [new MorphDelta(2, 1, Vector3.One, Vector3.UnitY, Vector3.UnitZ)]),
        }.ToBytes();

        var model = ModelFile.Read(new MemoryStream(bytes), "face");
        var (rig, clips) = ModelFile.ReadRig(new MemoryStream(bytes), "face");

        Assert.Equal(Names, model.Morphs!.Names);
        Assert.Equal(new MorphDelta(2, 1, Vector3.One, Vector3.UnitY, Vector3.UnitZ), Assert.Single(model.Morphs.Deltas));
        Assert.Equal(Names, rig!.Morphs);
        Assert.NotNull(rig.Bounds);
        Assert.Equal([0f, 1f, 0.5f, 0f], clips[0].MorphWeights);
        Assert.Empty(clips[1].MorphWeights);
    }

    [Fact]
    public void Every_copy_of_a_skeleton_keeps_its_targets_and_human_bones()
    {
        var bones = HumanoidBones.Find(["a", "b"], [-1, 0], new Dictionary<HumanBone, int> { [HumanBone.RightToes] = 1 });
        var plain = Animation.TestRig.Skeleton();
        var both = plain.WithHumanoid(bones).WithMorphs(Names);

        Skeleton[] copies =
        [
            both, plain.WithMorphs(Names).WithHumanoid(bones), both.WithLimits([]), both.WithSockets([]), both.WithBounds([]),
        ];

        Assert.All(copies, copy =>
        {
            Assert.Equal(Names, copy.Morphs);
            Assert.Equal([(HumanBone.RightToes, 1)], copy.Humanoid.Found);
        });
    }

    private static Matrix4x4[] Filled(int count, float value) => [.. Enumerable.Repeat(new Matrix4x4 { M11 = value }, count)];
}
