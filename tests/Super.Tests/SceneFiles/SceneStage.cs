using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>Says which entity of a scene is which, since the names in a file don't reach the world.</summary>
[SceneComponent]
internal record struct Tag(string Value);

[SceneComponent]
internal record struct Opens(Entity Value);

/// <summary>A game with nothing in it but its content, to open scenes in.</summary>
internal sealed class SceneStage : IDisposable
{
    public SceneStage(MemoryContent files, params string[] models)
    {
        foreach (string model in models)
        {
            files.AddModel(model);
        }

        Run = HeadlessGame.Create<Quiet>(1, services => services.AddContentFiles(files));
    }

    /// <summary>Over files of any kind, such as memory content with cooked models beside it.</summary>
    public SceneStage(IContentFiles files) => Run = HeadlessGame.Create<Quiet>(1, services => services.AddContentFiles(files));

    public HeadlessRun<Quiet> Run { get; }

    public World World => Run.World;

    public Content Content => Run.Game.Content;

    /// <summary>Goes to a scene and plays the tick that builds it.</summary>
    public SceneStage Open(string name)
    {
        Run.Scenes.Go(name);
        Run.Ticks(1);
        return this;
    }

    /// <summary>Goes to a scene built in code and plays the tick that builds it.</summary>
    public SceneStage Open(Action<Scene> build)
    {
        Run.Scenes.Go(build);
        Run.Ticks(1);
        return this;
    }

    /// <summary>The one entity with this tag.</summary>
    public Entity this[string tag] => Assert.Single(All(tag));

    public List<Entity> All(string tag)
    {
        var found = new List<Entity>();
        foreach (var row in World.Query<Tag>())
        {
            if (row.First.Value == tag)
            {
                found.Add(row.Entity);
            }
        }

        return found;
    }

    /// <summary>Where the entity ends up in the world, through its parents.</summary>
    public Vector3 PlaceOf(Entity entity) => WorldFrame.WorldMatrix(World, entity, 1f).Translation;

    public void Dispose() => Run.Dispose();

    /// <summary>What a scene file's mistakes are when a game asks for it.</summary>
    public static IReadOnlyList<string> Mistakes(MemoryContent files, string name = "room")
    {
        using var stage = new SceneStage(files);
        return Assert.Throws<ContentException>(() => stage.Run.Scenes.Go(name)).Problems;
    }

    /// <summary>What's wrong with a scene of one entity called thing, written on the second line.</summary>
    public static IReadOnlyList<string> Mistakes(string thing) =>
        Mistakes(new MemoryContent { ["scenes/room.scene"] = $"{{ \"entities\": {{\n\"thing\": {thing}\n}} }}" });

    internal sealed class Quiet(Content content) : IGame
    {
        public Content Content { get; } = content;

        public void Update(GameTime time)
        {
        }
    }
}
