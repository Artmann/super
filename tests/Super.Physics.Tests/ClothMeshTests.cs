using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Physics.Tests;

public class ClothMeshTests
{
    private const float Tick = 1f / 60f;

    private static readonly Vector3 Top = new(0f, 5f, 0f);

    private readonly World _world = new();
    private readonly Content _content = new(new MemoryContent());

    /// <summary>A 1 by 1 metre sheet with 2 cells each way, hung by its top edge: 9 points.</summary>
    private Entity Flag() => _world.Spawn(Transform.At(Top), Cloth.Sheet(1f, 1f, cellsPerMetre: 2f));

    [Fact]
    public void WriteMesh_gives_the_mesh_ClothLook_draws()
    {
        using var physics = new Physics(_world);
        var flag = Flag();
        for (int i = 0; i < 30; i++)
        {
            physics.Step(Tick);
        }

        var into = _content.Models.DynamicMesh(new Surface());
        Assert.True(physics.Cloth.WriteMesh(flag, into, thickness: 0.1f));

        // What the look's own drawing makes of the same points.
        var drawn = _content.Models.DynamicMesh(new Surface());
        var look = new ClothMesh(_world.Get<Cloth>(flag), new ClothLook(new Surface()) { Thickness = 0.1f }, drawn, null);
        look.Blend(physics.Cloth.Points(flag), physics.Cloth.Points(flag), 1f);
        look.Write();

        Assert.Equal(18 + 16, into.VertexCount);
        Assert.Equal(drawn.Vertices.ToArray().Select(vertex => (vertex.Position, vertex.Normal, vertex.Uv)), into.Vertices.ToArray().Select(vertex => (vertex.Position, vertex.Normal, vertex.Uv)));
        Assert.Equal(drawn.Indices.ToArray(), into.Indices.ToArray());

        // The sheet has fallen from rest, so the mesh is of where it is, not where it started.
        Assert.NotEqual(new Vector3(0f, 4f, 0.05f), into.Vertices[7].Position);
    }

    [Fact]
    public void A_thin_sheet_has_both_sides_and_no_rim()
    {
        using var physics = new Physics(_world);
        var flag = Flag();
        physics.Sync();
        var into = _content.Models.DynamicMesh(new Surface());

        Assert.True(physics.Cloth.WriteMesh(flag, into));

        Assert.Equal(18, into.VertexCount);
        Assert.Equal(8 * 3 * 2, into.IndexCount);
        Assert.Equal(new Vector3(-0.5f, 5f, 0f), into.Vertices[0].Position);
        Assert.Equal(Vector3.UnitZ, into.Vertices[4].Normal);
        Assert.Equal(-Vector3.UnitZ, into.Vertices[9 + 4].Normal);
    }

    [Fact]
    public void Blend_draws_the_sheet_between_the_last_two_steps()
    {
        using var physics = new Physics(_world);
        var flag = Flag();

        // Lying flat, the sheet starts to swing down, so its bottom edge moves each step.
        _world.Get<Transform>(flag) = new Transform(Top, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f), Vector3.One);
        for (int i = 0; i < 20; i++)
        {
            physics.Step(Tick);
        }

        var last = physics.Cloth.Points(flag)[7];
        var into = _content.Models.DynamicMesh(new Surface());
        physics.Cloth.WriteMesh(flag, into, blend: 1f);
        var atLast = into.Vertices[7].Position;
        physics.Cloth.WriteMesh(flag, into, blend: 0f);
        var before = into.Vertices[7].Position;
        physics.Cloth.WriteMesh(flag, into, blend: 0.5f);
        var half = into.Vertices[7].Position;

        Assert.Equal(last, atLast);
        Assert.True(Vector3.Distance(before, last) > 1e-4f, "The sheet should have moved in its last step.");
        Assert.True(Vector3.Distance((before + last) / 2f, half) < 1e-5f, $"Expected half way between {before} and {last}, got {half}.");
    }

    [Fact]
    public void Changing_the_thickness_lays_the_mesh_out_again()
    {
        using var physics = new Physics(_world);
        var flag = Flag();
        physics.Sync();
        var into = _content.Models.DynamicMesh(new Surface());

        physics.Cloth.WriteMesh(flag, into);
        Assert.Equal(18, into.VertexCount);
        physics.Cloth.WriteMesh(flag, into, thickness: 0.1f);

        Assert.Equal(18 + 16, into.VertexCount);
        Assert.Equal(0.05f, into.Vertices[4].Position.Z, 1e-5f);
    }

    [Fact]
    public void An_entity_with_no_cloth_writes_nothing()
    {
        using var physics = new Physics(_world);
        var crate = _world.Spawn(Transform.At(Top));
        var unsynced = Flag();
        var into = _content.Models.DynamicMesh(new Surface());

        Assert.False(physics.Cloth.WriteMesh(crate, into));
        Assert.False(physics.Cloth.WriteMesh(unsynced, into));

        Assert.Equal(0, into.VertexCount);
    }

    [Fact]
    public void A_blend_outside_0_to_1_and_a_thickness_below_0_throw()
    {
        using var physics = new Physics(_world);
        var flag = Flag();
        physics.Sync();
        var into = _content.Models.DynamicMesh(new Surface());

        var blend = Assert.Throws<ArgumentOutOfRangeException>(() => physics.Cloth.WriteMesh(flag, into, blend: 1.5f));
        var thickness = Assert.Throws<ArgumentOutOfRangeException>(() => physics.Cloth.WriteMesh(flag, into, thickness: -1f));

        Assert.StartsWith("A cloth's blend runs from 0, the step before the last, to 1, the last.", blend.Message);
        Assert.StartsWith("A cloth's drawn thickness must be a finite number of metres, 0 or more.", thickness.Message);
    }
}
