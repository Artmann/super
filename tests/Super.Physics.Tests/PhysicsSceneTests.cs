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
        var files = new MemoryContent { ["scenes/hall.scene"] = $"{{ \"entities\": {{ \"thing\": {{ {components} }} }} }}" };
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

        Assert.Equal([$"scenes/hall.scene:1: thing collider: {expected}"], error.Problems);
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
    public void A_saved_body_keeps_what_the_game_set_and_one_of_another_kind_is_the_files()
    {
        static string With(string body) => $"{{ \"entities\": {{ \"thing\": {{ \"body\": {{ {body} }} }} }} }}";
        var files = new MemoryContent { ["scenes/hall.scene"] = With(""" "kind": "static", "mass": 3 """) };
        using var run = HeadlessGame.Create<Hall>(1, services => services.AddContentFiles(files));
        run.Scenes.Go("hall");
        run.Ticks(1);
        var thing = run.Scenes.Current!.Find("thing")!.Value;
        void Save(string body)
        {
            files["scenes/hall.scene"] = With(body);
            Assert.True(run.Game.Content.Data.Reload(new StringWriter()));
            run.Ticks(1);
        }

        // A static body doesn't know the mass that its file has.
        Save(""" "kind": "dynamic", "mass": 3 """);
        Assert.Equal(Body.Dynamic(mass: 3f), run.World.Get<Body>(thing));

        run.World.Add(thing, Body.Dynamic(mass: 3f, friction: 0.9f));
        Save(""" "kind": "dynamic", "mass": 8 """);
        Assert.Equal(Body.Dynamic(mass: 8f, friction: 0.9f), run.World.Get<Body>(thing));
    }

    [Fact]
    public void A_saved_joint_goes_to_the_entity_its_file_names_now()
    {
        const string Post = "\"transform\": {}, \"collider\": { \"shape\": \"ball\", \"radius\": 1 }, \"body\": { \"kind\": \"static\" }";
        static string To(string name) =>
            $"{{ \"entities\": {{ \"first\": {{ {Post} }}, \"second\": {{ {Post} }}, \"thing\": {{ {Post}, \"joint\": {{ \"kind\": \"fixed\", \"to\": \"{name}\" }} }} }} }}";
        var files = new MemoryContent { ["scenes/hall.scene"] = To("second") };
        using var run = HeadlessGame.Create<Hall>(1, services => services.AddContentFiles(files));
        run.Scenes.Go("hall");
        run.Ticks(1);
        var scene = run.Scenes.Current!;
        // The world's first entity is what one that isn't known yet is read as, so it must not count as the same.
        Assert.Equal(default(Entity), scene.Find("first"));

        files["scenes/hall.scene"] = To("first");
        Assert.True(run.Game.Content.Data.Reload(new StringWriter()));
        run.Ticks(1);

        Assert.Equal(scene.Find("first"), run.World.Get<Joint>(scene.Find("thing")!.Value).To);
    }

    [Fact]
    public void Colliders_and_bodies_are_written_as_files_have_them()
    {
        using var run = Open(""" "hidden": {} """);
        var content = run.Game.Content;
        var options = SceneJson.Options(content.Data.Options, _ => default, content, _ => null);

        void Writes(string expected, object component)
        {
            var type = content.Data.Scenes.Components.Types.All.Single(type => type.Type == component.GetType());
            var written = new SceneWriter(options).Write(type, component, (field, why) => Assert.Fail($"{field} {why}"));
            Assert.Equal(expected, written.ToJsonString());
            Assert.Equal(component, new SingleComponent(content, options).Make(written, type));
        }

        Writes("""{"shape":"box","size":[1,2,3],"offset":[0,1,0],"layers":4}""", Collider.Box(new Vector3(1f, 2f, 3f), Vector3.UnitY, 4));
        Writes("""{"shape":"ball","radius":0.5}""", Collider.Ball(0.5f));
        Writes("""{"shape":"capsule","radius":0.25,"height":1.5}""", Collider.Capsule(1.5f, 0.25f));
        Writes("""{"kind":"static","friction":0.25}""", Body.Static.WithSurface(0.25f, 0f));
        Writes("""{"kind":"kinematic","collidesWith":2}""", Body.Kinematic.CollidingWith(2));
        Writes(
            """{"kind":"dynamic","mass":3,"friction":0.25,"bounciness":0.5,"drag":0,"angularDrag":1,"gravityScale":0,"lockRotation":true,"continuous":true,"collidesWith":6}""",
            Body.Dynamic(3f, 0.25f, 0.5f, 0f, 1f, 0f, true, true, 6));

        // What has a maker in code is written as the fields that maker takes.
        Writes("""{"kind":"fixed"}""", Joint.Fixed());
        Writes("""{"kind":"ball","anchor":[0,1,0]}""", Joint.Ball(Vector3.UnitY));
        Writes("""{"kind":"hinge","anchor":[0,1,0],"axis":[1,0,0],"minAngle":-45,"maxAngle":45}""", Joint.Hinge(Vector3.UnitY, Vector3.UnitX, null, -45f, 45f));
        Writes("""{"kind":"rope","anchor":[0,1,0],"otherAnchor":[1,0,0],"length":2}""", Joint.Rope(Vector3.UnitY, null, Vector3.UnitX, 2f));
        Writes("""{"kind":"rod","anchor":[0,1,0],"otherAnchor":[1,0,0],"length":2}""", Joint.Rod(Vector3.UnitY, null, Vector3.UnitX, 2f));
        Writes("""{"velocity":[1,0,2],"jump":true}""", new Walking { Velocity = new Vector3(1f, 0f, 2f), Jump = true });
        Writes(
            """{"width":2,"height":3,"fabric":"silk","pinned":["top","left"],"point":0.5,"gather":0.25,"collidesWith":2}""",
            Cloth.Sheet(2f, 3f, Fabric.Silk, ClothEdge.Top | ClothEdge.Left).Pointed(0.5f).Gathered(0.25f).CollidingWith(2));
        var thick = Cloth.Sheet(1f, 1f, Fabric.Silk with { Drag = 2f });
        Assert.Equal("was made in a way that only code can", Assert.Throws<NotSupportedException>(() => Writes("", thick)).Message);

        var ground = Collider.Heightfield(new Super.Terrain.Heightfield((_, _) => 0f, 1f), 0, 0, 1);
        Assert.Throws<NotSupportedException>(() => Writes("", ground));
    }

    [Fact]
    public void The_link_shows_the_fields_that_a_file_has_for_the_shape_or_kind_there_is()
    {
        using var run = Open(""" "hidden": {} """);
        var options = LinkValues.Options(run.Game.Content);

        string Shown<T>(T component) => System.Text.Json.JsonSerializer.Serialize(component, options);

        Assert.Equal("""{"shape":"ball","radius":0.5,"offset":[0,0,0],"layers":1}""", Shown(Collider.Ball(0.5f)));
        Assert.Equal("""{"shape":"box","size":[1,1,1],"offset":[0,0,0],"layers":1}""", Shown(Collider.Box(Vector3.One)));
        Assert.Equal("""{"kind":"static","friction":0.5,"bounciness":0,"collidesWith":65535}""", Shown(Body.Static));
        Assert.StartsWith("""{"kind":"dynamic","mass":2,"friction":0.5,""", Shown(Body.Dynamic(2f)));
        // No file can write this one, so it's shown as code has it.
        Assert.StartsWith("""{"shape":"heightfield",""", Shown(Collider.Heightfield(new Super.Terrain.Heightfield((_, _) => 0f, 1f), 0, 0, 1)));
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
            ["scenes/hall.scene"] = """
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

        Assert.Equal([$"scenes/hall.scene:1: thing collider: {expected}"], error.Problems);
    }

    [Fact]
    public void A_body_with_no_kind_is_a_mistake_and_not_one_that_never_falls()
    {
        var error = Assert.Throws<ContentException>(() => Open(""" "body": { "mass": 20 } """));

        Assert.Equal(["scenes/hall.scene:1: thing body.kind is missing"], error.Problems);
    }
}
