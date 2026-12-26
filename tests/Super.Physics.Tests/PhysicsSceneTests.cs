using System.Numerics;
using System.Xml.Linq;
using Super.Testing;

namespace Super.Physics.Tests;

/// <summary>Physics components in scene files, found through the reference from these tests to Super.Physics.</summary>
public class PhysicsSceneTests
{
    private sealed class Hall(Content content, World world) : IGame
    {
        public Content Content { get; } = content;

        public Physics Physics { get; } = new(world);

        public void Update(GameTime time) => Physics.Step(1f / time.TicksPerSecond);
    }

    private static HeadlessRun<Hall> Open(string components)
    {
        var files = new MemoryContent { ["scenes/hall.json"] = $"{{ \"entities\": {{ \"thing\": {{ {components} }} }} }}" };
        var run = HeadlessGame.Create<Hall>(1, services => services.AddContentFiles(files));
        run.Scenes.Go("hall");
        run.Ticks(1);
        return run;
    }

    private static T Read<T>(string components)
        where T : struct
    {
        using var run = Open(components);
        foreach (var row in run.World.Query<T>())
        {
            return row.First;
        }

        throw new InvalidOperationException($"The scene has no {typeof(T).Name}.");
    }

    [Fact]
    public void A_collider_has_a_shape_and_its_sizes()
    {
        Assert.Equal(Collider.Box(new Vector3(1f, 2f, 3f), Vector3.UnitY, 4), Read<Collider>(""" "collider": { "shape": "box", "size": [1, 2, 3], "offset": [0, 1, 0], "layers": 4 } """));
        Assert.Equal(Collider.Ball(0.5f), Read<Collider>(""" "collider": { "shape": "ball", "radius": 0.5 } """));
        Assert.Equal(Collider.Capsule(1.8f, 0.3f), Read<Collider>(""" "collider": { "shape": "capsule", "height": 1.8, "radius": 0.3 } """));
    }

    [Theory]
    [InlineData("box", "a box needs a size")]
    [InlineData("ball", "a ball needs a radius")]
    [InlineData("capsule", "a capsule needs a height")]
    public void A_collider_without_its_shapes_size_says_which(string shape, string expected)
    {
        var error = Assert.Throws<ContentException>(() => Open($"\"collider\": {{ \"shape\": \"{shape}\" }}"));

        Assert.Equal([$"scenes/hall.json:1: thing collider: {expected}"], error.Problems);
    }

    [Fact]
    public void A_body_starts_from_its_kind()
    {
        Assert.Equal(Body.Static, Read<Body>(""" "body": { "kind": "static" } """));
        Assert.Equal(Body.Kinematic, Read<Body>(""" "body": { "kind": "kinematic" } """));
        Assert.Equal(Body.Dynamic(), Read<Body>(""" "body": { "kind": "dynamic" } """));
        Assert.Equal(
            Body.Dynamic(mass: 5f, bounciness: 0.5f, lockRotation: true, collidesWith: 2),
            Read<Body>(""" "body": { "kind": "dynamic", "mass": 5, "bounciness": 0.5, "lockRotation": true, "collidesWith": 2 } """));
        Assert.Equal(Body.Static.WithSurface(0.9f, 0.1f).CollidingWith(3), Read<Body>(""" "body": { "kind": "static", "friction": 0.9, "bounciness": 0.1, "collidesWith": 3 } """));
    }

    [Fact]
    public void Characters_jumpers_and_triggers_start_as_code_makes_them()
    {
        Assert.Equal(new Character(), Read<Character>(""" "character": {} """));
        Assert.Equal(new Character(StepHeight: 0.5f), Read<Character>(""" "character": { "stepHeight": 0.5 } """));
        Assert.Equal(new Jumper(JumpSpeed: 7f), Read<Jumper>(""" "jumper": { "jumpSpeed": 7 } """));
        Assert.Equal(new Walking(), Read<Walking>(""" "walking": {} """));
        Assert.Equal(new Walking { Velocity = new Vector3(1f, 0f, 2f), Jump = true }, Read<Walking>(""" "walking": { "velocity": [1, 0, 2], "jump": true } """));
        Assert.Equal(new Trigger(), Read<Trigger>(""" "trigger": {} """));
        Assert.Equal(new Trigger(2), Read<Trigger>(""" "trigger": { "detects": 2 } """));
    }

    [Fact]
    public void A_file_cannot_write_what_a_walk_gave()
    {
        var error = Assert.Throws<ContentException>(() => Open(""" "walking": { "last": {} } """));

        Assert.Contains("walking.last is not a field of Walking", error.Message);
    }

    [Fact]
    public void A_crate_from_a_file_falls_onto_a_floor_from_a_file()
    {
        var files = new MemoryContent
        {
            ["scenes/hall.json"] = """
                {
                  "entities": {
                    "floor": { "transform": { "position": [0, -0.5, 0] }, "collider": { "shape": "box", "size": [10, 1, 10] }, "body": { "kind": "static" } },
                    "crate": { "transform": { "position": [0, 3, 0] }, "collider": { "shape": "box", "size": [1, 1, 1] }, "body": { "kind": "dynamic" } },
                  },
                }
                """,
        };
        using var run = HeadlessGame.Create<Hall>(1, services => services.AddContentFiles(files));
        run.Scenes.Go("hall");

        run.Ticks(180);

        var heights = new List<float>();
        foreach (var row in run.World.Query<Body, Transform>())
        {
            heights.Add(row.Second.Position.Y);
        }

        Assert.Equal(0.5f, heights.Max(), 0.05f);
    }

    [Fact]
    public void The_trim_descriptor_keeps_every_component_of_physics()
    {
        using var stream = typeof(Collider).Assembly.GetManifestResourceStream("ILLink.Descriptors.xml");
        Assert.NotNull(stream);
        var kept = XDocument.Load(stream).Descendants("type").Select(type => (string)type.Attribute("fullname")!);

        var needed = SceneComponentTypes.Of(typeof(PhysicsSceneTests).Assembly).All
            .SelectMany(component => new[] { component.Type, component.Written })
            .Where(type => type.Assembly == typeof(Collider).Assembly)
            .Select(type => type.FullName!)
            // A cloth look's rope is read into too, though it's a field's type and no component.
            .Append(typeof(ClothRope).FullName!)
            .Distinct();

        Assert.Equal(needed.Order(StringComparer.Ordinal), kept.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(""" "shape": "ball", "radius": 0 """, "a ball's radius must be above 0")]
    [InlineData(""" "shape": "capsule", "height": -1, "radius": 0.3 """, "a capsule's height must be above 0")]
    [InlineData(""" "shape": "box", "size": [0, 1, 1] """, "a box's size must be above 0 each way")]
    public void A_collider_with_a_size_of_nothing_says_so_in_the_file(string collider, string expected)
    {
        var error = Assert.Throws<ContentException>(() => Open($"\"collider\": {{ {collider} }}"));

        Assert.Equal([$"scenes/hall.json:1: thing collider: {expected}"], error.Problems);
    }

    [Fact]
    public void A_body_with_no_kind_is_a_mistake_and_not_one_that_never_falls()
    {
        var error = Assert.Throws<ContentException>(() => Open(""" "body": { "mass": 20 } """));

        Assert.Equal(["scenes/hall.json:1: thing body.kind is missing"], error.Problems);
    }
}
