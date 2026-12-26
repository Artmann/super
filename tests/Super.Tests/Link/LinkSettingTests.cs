using System.Numerics;
using Super.Testing;

namespace Super.Tests.Link;

[SceneComponent]
internal readonly record struct Lantern(ModelRef Glass, float Oil = 1f, TextureRef? Soot = null, Quaternion Swing = default)
{
    [DegreesInFiles]
    public float Tilt { get; init; }

    public Wick Wick { get; init; } = new(1f, "white");
}

internal readonly record struct Wick(float Length, string Color);

[SceneComponent]
internal record struct Sworn(Ref<Oath> Oath, Entity? Lord = null);

internal sealed record Oath(string Id);

internal readonly struct Stamp(int number)
{
    public int Number { get; } = number;
}

[Collection(LinkCollection.Name)]
[Trait("Speed", "Slow")]
public class LinkSettingTests
{
    private const string Model = "models/glass.glb";

    /// <summary>What a program is told after it asked for something, with the answer first.</summary>
    private static string Ask(LinkProgram program, string request)
    {
        program.Send(request);
        return program.Until("ok", "refused")[^1];
    }

    private static MemoryContent Files()
    {
        var files = new MemoryContent { ["oaths/first.json"] = """{ "id": "first" }""" };
        files.AddModel(Model);
        return files;
    }

    [Fact]
    public void Changes_the_fields_it_is_given_and_shows_the_new_value_while_the_game_stands_still()
    {
        using var stage = new LinkStage();
        var entity = stage.World.Spawn(new Health(4, 2f));
        var (program, _) = stage.Watch();
        program.Send("pause");
        program.Until("ok 2");

        Assert.Equal("ok 3", Ask(program, $"set {LinkLines.Id(entity)} health {{\"amount\": 9}}"));

        Assert.Equal(new Health(9, 2f), stage.World.Get<Health>(entity));
        Assert.Equal($"set {LinkLines.Id(entity)} health {{\"amount\":9,\"shield\":2}}", program.Until("tick")[^2]);
        Assert.True(stage.Link.Paused);
    }

    [Fact]
    public void Leaves_what_only_code_can_give_as_it_is()
    {
        using var stage = new LinkStage(Files());
        var made = stage.Host.Content.Texture(new GeneratedTexture(1, 1, new byte[4]));
        var swing = Quaternion.CreateFromYawPitchRoll(1f, 0f, 0f);
        // The glass has no name, so it couldn't be written in a file either.
        var lantern = new Lantern(ModelRef.Sphere, 1f, made, swing) { Wick = new Wick(2f, "blue") };
        var entity = stage.World.Spawn(lantern);
        using var program = stage.Call();

        Assert.Equal("ok 1", Ask(program, $"set {LinkLines.Id(entity)} lantern {{\"oil\":0.5,\"tilt\":90,\"wick\":{{\"length\":3}}}}"));
        Assert.Equal(lantern with { Oil = 0.5f, Tilt = MathF.PI / 2f, Wick = new Wick(3f, "blue") }, stage.World.Get<Lantern>(entity));

        Assert.Equal("ok 2", Ask(program, $"set {LinkLines.Id(entity)} lantern {{\"glass\":\"{Model}\",\"soot\":null}}"));
        var now = stage.World.Get<Lantern>(entity);
        Assert.Equal((stage.Host.Content.Model(Model), null, swing), (now.Glass, now.Soot, now.Swing));
    }

    [Fact]
    public void Changes_a_transform_as_a_file_writes_it_and_the_fields_of_a_struct_with_no_names_of_its_own()
    {
        using var stage = new LinkStage();
        var entity = stage.World.Spawn(new Transform(Vector3.One, Quaternion.Identity, new Vector3(2f)), new Fuse(5f) { Thickness = 3f });
        using var program = stage.Call();

        Ask(program, $"set {LinkLines.Id(entity)} transform {{\"rotation\":[0,90,0]}}");
        Assert.Equal("ok 2", Ask(program, $"set {LinkLines.Id(entity)} fuse {{\"thickness\":1.5,\"lit\":true}}"));

        var transform = stage.World.Get<Transform>(entity);
        Assert.Equal((Vector3.One, new Vector3(2f)), (transform.Position, transform.Scale));
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, transform.Rotation), Vector3.UnitX) < 1e-5f);
        var fuse = stage.World.Get<Fuse>(entity);
        Assert.Equal((1.5f, true, 5f, 10f), (fuse.Thickness, fuse.Lit, fuse.Left, fuse.Heat));
    }

    [Fact]
    public void Names_entities_and_records_as_the_link_does()
    {
        using var stage = new LinkStage(Files());
        stage.Host.Content.LoadAll<Oath>("oaths");
        var lord = stage.World.Spawn(new Health(1));
        var knight = stage.World.Spawn(new Sworn(new Ref<Oath>("none")));
        using var program = stage.Call();

        Assert.Equal("ok 1", Ask(program, $"set {LinkLines.Id(knight)} sworn {{\"oath\":\"first\",\"lord\":\"{LinkLines.Id(lord)}\"}}"));
        Assert.Equal(new Sworn(new Ref<Oath>("first"), lord), stage.World.Get<Sworn>(knight));

        Assert.Equal("refused 2 \"sworn.oath points at last, but there is no Oath called that\"", Ask(program, $"set {LinkLines.Id(knight)} sworn {{\"oath\":\"last\"}}"));
        Assert.Equal("refused 3 \"sworn: #99.0 is not an entity in the game\"", Ask(program, $"set {LinkLines.Id(knight)} sworn {{\"lord\":\"#99.0\"}}"));
        Assert.Equal(new Sworn(new Ref<Oath>("first"), lord), stage.World.Get<Sworn>(knight));
    }

    [Fact]
    public void Gives_an_entity_a_component_it_did_not_have()
    {
        using var stage = new LinkStage(Files());
        var entity = stage.World.Spawn(Transform.Identity);
        using var program = stage.Call();

        Assert.Equal("ok 1", Ask(program, $"set {LinkLines.Id(entity)} hidden {{}}"));
        Assert.Equal("ok 2", Ask(program, $"set {LinkLines.Id(entity)} lantern {{\"glass\":\"{Model}\"}}"));

        Assert.True(stage.World.Has<Hidden>(entity));
        Assert.Equal(new Lantern(stage.Host.Content.Model(Model)), stage.World.Get<Lantern>(entity));
    }

    [Fact]
    public void Moves_an_entity_to_another_parent_but_not_to_one_below_it()
    {
        using var stage = new LinkStage();
        var top = stage.World.Spawn(Transform.Identity);
        var middle = stage.World.Spawn(Transform.Identity, new Parent(top));
        var low = stage.World.Spawn(Transform.Identity, new Parent(middle));
        using var program = stage.Call();

        string ring = $"\"{LinkLines.Id(middle)} can't be its own parent, or have one that's below it.\"";
        Assert.Equal($"refused 1 {ring}", Ask(program, $"set {LinkLines.Id(middle)} parent {{\"value\":\"{LinkLines.Id(low)}\"}}"));
        Assert.Equal($"refused 2 {ring}", Ask(program, $"set {LinkLines.Id(middle)} parent {{\"value\":\"{LinkLines.Id(middle)}\"}}"));
        Assert.Equal("ok 3", Ask(program, $"set {LinkLines.Id(low)} parent {{\"value\":\"{LinkLines.Id(top)}\"}}"));

        Assert.Equal(new Parent(top), stage.World.Get<Parent>(middle));
        Assert.Equal([middle, low], stage.World.Children(top).OrderBy(child => child.Id));
    }

    [Theory]
    [InlineData("set", "set takes an entity, a component and its fields, such as set #12.0 health {\\\"amount\\\":4}.")]
    [InlineData("set #0.0 health", "set takes an entity, a component and its fields, such as set #12.0 health {\\\"amount\\\":4}.")]
    [InlineData("set #0.1 health {}", "There's no entity #0.1 in the game.")]
    [InlineData("set 0 health {}", "There's no entity 0 in the game.")]
    [InlineData("set #-1.0 health {}", "There's no entity #-1.0 in the game.")]
    [InlineData("set #0.0 health {\"amount\":\"many\"}", "health.amount must be a number")]
    [InlineData("set #0.0 health {\"amount\":1.5}", "health.amount must be a whole number")]
    [InlineData("set #0.0 health {\"armour\":1}", "health.armour is not a field of Health")]
    [InlineData("set #0.0 health 5", "health must be an object")]
    [InlineData("set #0.0 stamp {\"number\":5}", "stamp.number can't be changed, as the game's code only gives it once.")]
    [InlineData("set #0.0 lantern {}", "lantern.glass is missing")]
    [InlineData("set #0.0 mind {\"mood\":\"calm\"}", "#0.0 has no mind to change, and mind is not a component scene files can write. Mark the struct Mind with [SceneComponent] first.")]
    public void Refuses_what_does_not_fit_and_changes_nothing(string request, string why)
    {
        using var stage = new LinkStage();
        var entity = stage.World.Spawn(new Health(4), new Stamp(1));
        using var program = stage.Call();

        Assert.Equal($"refused 1 \"{why}\"", Ask(program, request));

        Assert.Equal((new Health(4), 1), (stage.World.Get<Health>(entity), stage.World.Get<Stamp>(entity).Number));
        Assert.False(stage.World.Has<Mind>(entity) || stage.World.Has<Lantern>(entity));
    }

    [Fact]
    public void Refuses_what_is_not_JSON_and_goes_on()
    {
        using var stage = new LinkStage();
        var entity = stage.World.Spawn(new Health(4));
        using var program = stage.Call();

        Assert.StartsWith("refused 1 \"this is not valid JSON: ", Ask(program, $"set {LinkLines.Id(entity)} health {{\"amount\":"));
        Assert.Equal("ok 2", Ask(program, $"set {LinkLines.Id(entity)} health {{\"amount\":5}}"));
    }

    [Fact]
    public void Goes_on_when_the_games_own_code_fails_on_a_new_component()
    {
        using var stage = new LinkStage();
        stage.World.OnAdded<Hidden>(_ => throw new InvalidOperationException("no hiding"));
        var entity = stage.World.Spawn(new Health(4));
        using var program = stage.Call();

        Assert.Equal("refused 1 \"hidden: no hiding\"", Ask(program, $"set {LinkLines.Id(entity)} hidden {{}}"));
        Assert.Equal("ok 2", Ask(program, $"set {LinkLines.Id(entity)} health {{\"amount\":5}}"));
    }
}
