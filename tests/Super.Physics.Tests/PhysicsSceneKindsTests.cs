using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Physics.Tests;

/// <summary>Marks an entity in a file so a test can find it.</summary>
[SceneComponent]
internal record struct Tag(string Value);

/// <summary>Joints, ragdolls, cloth and model colliders in scene files, each against what code would build.</summary>
public class PhysicsSceneKindsTests
{
    private const string Plain = "using Super.Materials; public sealed class Plain : MaterialGraph { public override Material Build() => new Material(); }";

    private static readonly ModelCollision Cube = ModelCollision.Hull(TestShapes.Boxes((new Vector3(-0.5f), new Vector3(0.5f))).Points);

    /// <summary>A game with no physics, so a component is read as the file wrote it and nothing has stepped it.</summary>
    private sealed class Still(Content content) : IGame
    {
        public Content Content { get; } = content;

        public void Update(GameTime time)
        {
        }
    }

    /// <summary>Memory content with a cooked person beside it, since a rig needs a model's real bytes.</summary>
    private sealed class WithPerson(MemoryContent inner) : IContentFiles
    {
        private static readonly byte[] Person = new ModelData
        {
            Vertices = [],
            Indices = [],
            Parts = [],
            Materials = [],
            Textures = [],
            Skeleton = TestHumanoid.Rig.Skeleton,
            Clips = [.. TestHumanoid.Rig.Clips],
        }.ToBytes();

        // One joint, which is nobody.
        private static readonly byte[] Stick = new ModelData
        {
            Vertices = [],
            Indices = [],
            Parts = [],
            Materials = [],
            Textures = [],
            Skeleton = new Skeleton(["root"], [-1], [JointPose.Identity], [Matrix4x4.Identity], Matrix4x4.Identity),
        }.ToBytes();

        public ContentKind? KindOf(string name) => name is "person.glb" or "stick.glb" ? ContentKind.Model : inner.KindOf(name);

        public IReadOnlyList<string>? List(string folder) => inner.List(folder);

        public byte[] Read(string name) => name switch
        {
            "person.glb" => Person,
            "stick.glb" => Stick,
            _ => inner.Read(name),
        };
    }

    private static HeadlessRun<Still> Open(string entities)
    {
        var files = new MemoryContent
        {
            ["cook.json"] = """{ "rules": [{ "match": "*.material.*", "material": { "size": 16 } }] }""",
            ["plain.material.cs"] = Plain,
            ["scenes/hall.scene"] = $"{{ \"entities\": {entities} }}",
        };
        files.AddModel("rock.glb", Cube);
        files.AddModel("bare.glb");
        var run = HeadlessGame.Create<Still>(1, services => services.AddContentFiles(new WithPerson(files)));
        run.Scenes.Go("hall");
        run.Ticks(1);
        return run;
    }

    private static T Read<T>(string components)
        where T : struct
    {
        using var run = Open($"{{ \"thing\": {{ {components} }} }}");
        return Only<T>(run.World);
    }

    private static T Only<T>(World world)
        where T : struct
    {
        foreach (var row in world.Query<T>())
        {
            return row.First;
        }

        throw new InvalidOperationException($"The scene has no {typeof(T).Name}.");
    }

    private static string Mistake(string components) =>
        Assert.Single(Assert.Throws<ContentException>(() => Open($"{{ \"thing\": {{ {components} }} }}")).Problems);

    [Fact]
    public void A_joint_is_its_kind_with_what_that_kind_takes()
    {
        Assert.Equal(Joint.Fixed(), Read<Joint>(""" "joint": { "kind": "fixed" } """));
        Assert.Equal(Joint.Ball(new Vector3(0f, 1f, 0f)), Read<Joint>(""" "joint": { "kind": "ball", "anchor": [0, 1, 0] } """));
        Assert.Equal(
            Joint.Hinge(new Vector3(0.5f, 0f, 0f), Vector3.UnitY, minAngle: -90f, maxAngle: 45f),
            Read<Joint>(""" "joint": { "kind": "hinge", "anchor": [0.5, 0, 0], "axis": [0, 1, 0], "minAngle": -90, "maxAngle": 45 } """));
        Assert.Equal(Joint.Hinge(Vector3.Zero, Vector3.UnitX), Read<Joint>(""" "joint": { "kind": "hinge", "axis": [1, 0, 0] } """));
        Assert.Equal(
            Joint.Rope(new Vector3(0f, 1f, 0f), null, new Vector3(0f, -1f, 0f), 3f),
            Read<Joint>(""" "joint": { "kind": "rope", "anchor": [0, 1, 0], "otherAnchor": [0, -1, 0], "length": 3 } """));
        Assert.Equal(Joint.Rod(Vector3.Zero, null, Vector3.Zero, 2f), Read<Joint>(""" "joint": { "kind": "rod", "length": 2 } """));
    }

    [Fact]
    public void A_joint_names_the_other_entity_by_its_path()
    {
        using var run = Open("""
            {
              "wall": { "children": { "frame": { "tag": "frame" } } },
              "door": { "joint": { "kind": "hinge", "axis": [0, 1, 0], "to": "wall/frame" } }
            }
            """);
        Entity frame = default;
        foreach (var row in run.World.Query<Tag>())
        {
            frame = row.Entity;
        }

        Assert.True(run.World.IsAlive(frame));

        Assert.Equal(Joint.Hinge(Vector3.Zero, Vector3.UnitY, frame), Only<Joint>(run.World));
    }

    [Fact]
    public void A_joint_to_a_path_that_is_missing_is_a_content_error()
    {
        string mistake = Mistake(""" "joint": { "kind": "fixed", "to": "wall/frame" } """);

        Assert.StartsWith("scenes/hall.scene:1: thing joint.to", mistake);
        Assert.Contains("wall/frame", mistake);
    }

    [Theory]
    [InlineData(""" "kind": "hinge" """, "a hinge needs an axis")]
    [InlineData(""" "kind": "rope" """, "a rope needs a length")]
    [InlineData(""" "kind": "rod", "anchor": [0, 1, 0] """, "a rod needs a length")]
    public void A_joint_without_what_its_kind_needs_says_which(string joint, string expected) =>
        Assert.Equal($"scenes/hall.scene:1: thing joint: {expected}", Mistake($"\"joint\": {{ {joint} }}"));

    [Fact]
    public void A_ragdoll_is_a_humanoid_body_for_its_rig()
    {
        using var run = Open("""{ "thing": { "ragdoll": { "rig": "person.glb", "mass": 55, "mode": "simulated", "strength": 0.5, "blendSeconds": 1 } } }""");

        var ragdoll = Only<Ragdoll>(run.World);

        Assert.Same(run.Game.Content.Rig("person.glb"), ragdoll.Body.Rig);
        Assert.Equal(RagdollBody.Humanoid(TestHumanoid.Rig, 55f).Parts.Select(part => part.Joint), ragdoll.Body.Parts.Select(part => part.Joint));
        Assert.Equal((55f, RagdollMode.Simulated, 0.5f, 1f), (ragdoll.Body.Mass, ragdoll.Mode, ragdoll.Strength, ragdoll.BlendSeconds));
    }

    [Fact]
    public void A_ragdoll_left_to_itself_is_off_and_seventy_kilos()
    {
        var ragdoll = Read<Ragdoll>(""" "ragdoll": { "rig": "person.glb" } """);

        Assert.Equal((70f, RagdollMode.Off, 0f, 0.4f), (ragdoll.Body.Mass, ragdoll.Mode, ragdoll.Strength, ragdoll.BlendSeconds));
    }

    [Fact]
    public void A_ragdoll_on_a_rig_that_is_no_humanoid_is_a_mistake_in_the_file()
    {
        string mistake = Mistake(""" "ragdoll": { "rig": "stick.glb" } """);

        Assert.StartsWith("scenes/hall.scene:1: thing ragdoll: ", mistake);
    }

    [Fact]
    public void Cloth_is_a_sheet_of_a_named_fabric()
    {
        Assert.Equal(Cloth.Sheet(2f, 3f), Read<Cloth>(""" "cloth": { "width": 2, "height": 3 } """));
        Assert.Equal(
            Cloth.Sheet(1f, 1.5f, Fabric.Silk, ClothEdge.Left, 8f).Pointed(0.3f).Gathered(0.5f).CollidingWith(2),
            Read<Cloth>(""" "cloth": { "width": 1, "height": 1.5, "fabric": "silk", "pinned": ["left"], "cellsPerMetre": 8, "point": 0.3, "gather": 0.5, "collidesWith": 2 } """));
    }

    [Fact]
    public void A_sheet_can_be_sewn_on_by_more_than_one_edge()
    {
        Assert.Equal(ClothEdge.Left | ClothEdge.Right, Read<Cloth>(""" "cloth": { "width": 1, "height": 1, "pinned": ["left", "right"] } """).Pinned);
        Assert.Equal(ClothEdge.TopCorners | ClothEdge.TopMiddle, Read<Cloth>(""" "cloth": { "width": 1, "height": 1, "pinned": ["topCorners", "topMiddle"] } """).Pinned);
        Assert.Equal(ClothEdge.None, Read<Cloth>(""" "cloth": { "width": 1, "height": 1, "pinned": [] } """).Pinned);
    }

    [Theory]
    [InlineData("cotton")]
    [InlineData("silk")]
    [InlineData("wool")]
    [InlineData("canvas")]
    [InlineData("leather")]
    [InlineData("rubber")]
    public void Each_fabric_is_the_one_code_has_by_that_name(string name)
    {
        var expected = (Fabric)typeof(Fabric).GetProperty(char.ToUpperInvariant(name[0]) + name[1..])!.GetValue(null)!;

        Assert.Equal(expected, Read<Cloth>($"\"cloth\": {{ \"width\": 1, \"height\": 1, \"fabric\": \"{name}\" }}").Fabric);
    }

    [Fact]
    public void A_sheet_with_no_width_says_so_in_the_sheets_own_words()
    {
        Assert.Equal(
            "scenes/hall.scene:1: thing cloth: A sheet's width must be a finite number of metres above 0.",
            Mistake(""" "cloth": { "width": 0, "height": 1 } """));
    }

    [Fact]
    public void A_cloth_look_names_its_surface_and_its_rope()
    {
        using var run = Open("""{ "thing": { "clothLook": { "surface": "plain.material.cs", "thickness": 0.02, "rope": { "edges": "top", "radius": 0.01, "surface": "plain.material.cs" } } } }""");
        var plain = run.Game.Content.Surface("plain.material.cs");

        var look = Only<ClothLook>(run.World);

        Assert.Same(plain, look.Surface);
        Assert.Equal(0.02f, look.Thickness);
        Assert.Equal(new ClothRope(ClothEdge.Top, 0.01f, plain), look.Rope);
    }

    [Fact]
    public void A_collider_can_be_the_collision_cooked_beside_a_model()
    {
        using var run = Open("""{ "thing": { "collider": { "shape": "model", "model": "rock.glb", "layers": 4 } } }""");

        Assert.Equal(Collider.Model(run.Game.Content.Models.Collision("rock.glb"), 4), Only<Collider>(run.World));
    }

    [Fact]
    public void A_model_collider_without_a_model_or_with_one_that_has_no_collision_is_a_mistake()
    {
        Assert.Equal("scenes/hall.scene:1: thing collider: a model collider needs a model", Mistake(""" "collider": { "shape": "model" } """));
        Assert.Contains("bare.glb", Mistake(""" "collider": { "shape": "model", "model": "bare.glb" } """));
    }
}
