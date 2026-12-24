using Super;
using Super.Ui;

namespace Reef;

/// <summary>A wide view of thousands of schooling fish over a coral reef.</summary>
internal sealed class ReefGame(World world, ReefSettings settings, GameRandom random, GameTime time, Content content, GameStats stats, Systems systems) : IGame
{
    public const float SwimAmplitude = 0.09f; // Of the model's length, which the transform scales to the real one.

    private readonly ReefScene _scene = new(world, settings, random, time, content);
    private readonly Systems _systems = systems.Add<Boids>();

    internal World World => world;

    internal ReefSettings Settings => settings;

    // Made once: the panel reads what it shows through selectors, so Super is handed the same view every frame and
    // only runs the panel again when a number in it changes.
    public UiView? Ui { get; } = StatsPanel.InCorner(stats, settings, "Reef");

    public void Load()
    {
        _scene.Load();
        var models = settings.FishModels(content);
        var (fish, schools) = StartingFish.Place(settings, random.Stream("fish"));
        foreach (var start in fish)
        {
            world.Spawn(
                Transform.Facing(start.Position, start.Velocity, settings.Species[start.Species].Length),
                new Velocity(start.Velocity),
                new Fish(start.Species, start.School),
                new Model(models[start.Species]),
                new Swim(SwimAmplitude, 1f, start.Phase));
        }

        SchoolTargets.Spawn(world, settings, random.Stream("schools"), schools);
    }

    public void Update(GameTime gameTime)
    {
        _systems.Update(gameTime);
        _scene.Update(gameTime);
    }
}
