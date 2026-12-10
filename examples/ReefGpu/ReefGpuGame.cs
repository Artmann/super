using Reef;
using Super;
using Super.Ui;

namespace ReefGpu;

/// <summary>
/// Reef's coral and fish, with the schooling on the GPU: compute shaders sort the fish into a grid, steer each one by its
/// neighbours and write where it swims, and the renderer draws the fish from there, so the CPU never touches a fish after
/// the start.
/// </summary>
internal sealed class ReefGpuGame(World world, ReefSettings settings, GameRandom random, GameTime time, Content content, GameStats stats) : IGame
{
    private readonly ReefScene _scene = new(world, settings, random, time, content);
    private Shoal _shoal = null!;

    public UiView? Ui { get; } = StatsPanel.InCorner(stats, settings, "Reef GPU");

    public void Load()
    {
        _scene.Load();
        var models = settings.FishModels(content);
        var (fish, schools) = StartingFish.Place(settings, random.Stream("fish"));
        _shoal = new Shoal(settings, models, fish, schools, random.Stream("schools"));
    }

    public void Update(GameTime gameTime)
    {
        _shoal.Update(gameTime.TickSeconds);
        _scene.Update(gameTime);
    }

    public void Draw(View view) => _shoal.Draw(view.Effects.ShaderInputs);
}
