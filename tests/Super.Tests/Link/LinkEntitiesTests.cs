using System.Numerics;
using Super.Testing;

namespace Super.Tests.Link;

internal enum Mood
{
    Calm,
    VeryAngry,
}

internal sealed record Tool(string Id, int Power);

internal sealed class Path3(List<Vector3> points)
{
    public List<Vector3> Points { get; } = points;
}

internal record struct Health(int Amount, float? Shield = null);

internal record struct Mind(Mood Mood, Entity Target, Tool Holds, Path3 Way, Vector2 Look)
{
    public readonly bool IsAngry => Mood == Mood.VeryAngry;
}

/// <summary>Only shows what it works out, as it keeps its field to itself.</summary>
internal readonly struct Sealed(int number)
{
    public int Double => number * 2;
}

internal readonly struct Faulty(int number)
{
    public int Number => number > 0 ? throw new InvalidOperationException("not today") : number;
}

[Collection(LinkCollection.Name)]
[Trait("Speed", "Slow")]
public class LinkEntitiesTests
{
    private const string Yard = """
        {
          "entities": {
            "big door": {
              "transform": { "position": [1, 2, 3], "rotation": [0, 90, 0], "scale": 2 },
              "children": { "handle": { "model": "models/handle.glb" } },
            },
            "lamp": { "scene": "props/lamp" },
          },
        }
        """;

    private const string Lamp = """{ "entities": { "post": { "transform": {}, "children": { "flame": { "transform": {} } } } } }""";

    /// <summary>The lines about an entity, by its ID, without the verb and the ID.</summary>
    private static string[] About(List<string> told, string verb, Entity entity) =>
        [.. told.Where(line => line == $"{verb} {LinkLines.Id(entity)}" || line.StartsWith($"{verb} {LinkLines.Id(entity)} ", StringComparison.Ordinal))
            .Select(line => line[$"{verb} {LinkLines.Id(entity)}".Length..].Trim())];

    [Fact]
    public void Names_the_entities_of_scene_files_and_writes_values_as_those_do()
    {
        var files = new MemoryContent { ["scenes/yard.json"] = Yard, ["scenes/props/lamp.json"] = Lamp };
        files.AddModel("models/handle.glb");
        using var stage = new LinkStage(files);
        stage.Scenes.Go("yard");
        stage.Frame();
        var placed = stage.Scenes.Current!.Spawn("props/lamp");
        var door = stage.Scenes.Current.Find("big door")!.Value;
        var handle = stage.Scenes.Current.Find("big door/handle")!.Value;
        var flame = stage.Scenes.Current.Find("lamp/flame")!.Value;

        var (_, told) = stage.Watch();

        Assert.Equal(["yard \"big door\""], About(told, "spawn", door));
        Assert.Equal(["yard \"big door/handle\""], About(told, "spawn", handle));
        Assert.Equal(["yard lamp/flame"], About(told, "spawn", flame));
        Assert.Equal(["props/lamp post"], About(told, "spawn", placed));
        Assert.Equal(["transform {\"position\":[1,2,3],\"rotation\":[0,90,0],\"scale\":2}"], About(told, "set", door));
        Assert.Contains("model {\"value\":\"models/handle.glb\"}", About(told, "set", handle));
        Assert.Contains($"parent {{\"value\":\"{LinkLines.Id(door)}\"}}", About(told, "set", handle));
    }

    [Fact]
    public void Tells_of_the_games_own_components_and_none_the_engine_keeps_for_itself()
    {
        using var stage = new LinkStage();
        var target = stage.World.Create();
        var mind = new Mind(Mood.VeryAngry, target, new Tool("axe", 3), new Path3([Vector3.One]), new Vector2(1f, 0.5f));
        var number = new Sealed(21);
        Assert.True(mind.IsAngry, "It works that out, so it isn't sent.");
        var entity = stage.World.Spawn(
            Transform.At(new Vector3(float.NaN, 0f, 0f)),
            mind,
            new Health(4),
            number);
        stage.World.Add(entity, new Model(ModelRef.Sphere));
        stage.World.Add(entity, new Faulty(1));
        stage.Frame();

        var (_, told) = stage.Watch();

        Assert.Equal([""], About(told, "spawn", target));
        Assert.Empty(About(told, "set", target));
        Assert.Equal(
        [
            "faulty \"<Faulty can't be shown: not today>\"",
            "health {\"amount\":4}",
            $"mind {{\"mood\":\"veryAngry\",\"target\":\"{LinkLines.Id(target)}\",\"holds\":\"axe\",\"way\":\"<Path3>\",\"look\":[1,0.5]}}",
            "model {\"value\":\"sphere\"}",
            $"sealed {{\"double\":{number.Double}}}",
            "transform {\"position\":[\"NaN\",0,0],\"rotation\":[0,0,0],\"scale\":1}",
        ], About(told, "set", entity).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Sends_only_what_changed_after_the_first_list()
    {
        using var stage = new LinkStage();
        var still = stage.World.Spawn(Transform.Identity, new Health(1), new Mind(Mood.Calm, default, new Tool("saw", 1), new Path3([]), default));
        var moving = stage.World.Spawn(Transform.Identity, new Health(2));
        var leaving = stage.World.Spawn(new Health(3));
        var (program, first) = stage.Watch();
        Assert.Equal(3, first.Count(line => line.StartsWith("spawn ", StringComparison.Ordinal)));
        stage.Step(program);

        Assert.Equal([$"tick {stage.Host.Time.Tick + 1}"], stage.Step(program));

        stage.World.Get<Transform>(moving).Position.Y = 0.25f;
        stage.World.Remove<Health>(moving);
        stage.World.Add(still, new Health(9));
        stage.World.Destroy(leaving);
        var changed = stage.Step(program);
        Assert.Equal(
        [
            $"destroy {LinkLines.Id(leaving)}",
            $"set {LinkLines.Id(still)} health {{\"amount\":9}}",
            $"set {LinkLines.Id(moving)} transform {{\"position\":[0,0.25,0],\"rotation\":[0,0,0],\"scale\":1}}",
            $"unset {LinkLines.Id(moving)} health",
        ], changed.SkipLast(1).Order(StringComparer.Ordinal));

        // The same value again after it was taken away is news.
        stage.World.Add(moving, new Health(2));
        Assert.Equal([$"set {LinkLines.Id(moving)} health {{\"amount\":2}}"], stage.Step(program).SkipLast(1));
    }

    [Fact]
    public void Tells_an_entity_from_the_one_that_had_its_id_before()
    {
        using var stage = new LinkStage();
        var old = stage.World.Spawn(new Health(5));
        var (program, _) = stage.Watch();
        stage.Step(program);

        stage.World.Destroy(old);
        var next = stage.World.Spawn(new Health(5));
        Assert.Equal(old.Id, next.Id);

        Assert.Equal(
            [$"destroy {LinkLines.Id(old)}", $"spawn {LinkLines.Id(next)}", $"set {LinkLines.Id(next)} health {{\"amount\":5}}"],
            stage.Step(program).SkipLast(1));
    }

    [Fact]
    public void Tells_of_everything_again_when_it_is_asked_again()
    {
        using var stage = new LinkStage();
        var entity = stage.World.Spawn(new Health(5));
        var (program, first) = stage.Watch();
        program.Send("pause");
        program.Until("ok 2");

        program.Send("unwatch entities");
        program.Send("watch entities");
        program.Until("ok 4");

        // The game stands still, so nothing but the question brings this.
        Assert.Equal(first.SkipLast(1), program.Until("tick").SkipLast(1));
        Assert.Single(About(first, "set", entity));
    }
}
