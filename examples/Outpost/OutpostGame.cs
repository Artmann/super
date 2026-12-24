using System.Numerics;
using Super;
using Super.Ui;

namespace OutpostExample;

public sealed class OutpostGame(Scenery scenery, Field field, World world, Waves waves, Scenes scenes, Systems systems, States<Screen> screen, Actions<Control> actions, GameRandom random, Look look) : IGame
{
    // Each tick the player builds, the waves send enemies out, the enemies walk, the towers shoot, the shots fly and
    // the game may end, in that order. Each system returns its changes, and these rules are asked about all of them.
    private readonly Systems _systems = systems
        .Add<Building>().Add<Waves>().Add<Enemies>().Add<Towers>().Add<Shots>().Add<Outcome>()
        .Always<Player>("gold never goes below zero", player => player.Gold >= 0)
        .Always<Tower>("a tower stands on grass", tower => !field.IsRoad(tower.X, tower.Z));

    public Camera Camera => scenery.Camera;

    public UiView? Ui => screen.Current switch
    {
        Screen.Title => new Banner("Outpost", "Click or press Space to start"),
        Screen.Won => new Banner("You held the outpost!", "Press R to play again"),
        Screen.Lost => new Banner("The outpost fell", "Press R to play again"),
        _ => new ZStack { new HealthBars(Enemies.Wounded(world.ReadOnly)), new Hud(world.Only<Player>(), world.Only<Wave>().Number, Waves.Count) },
    };

    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        // Starts the game, for screenshots: --script start
        ["start"] = new InputScript().Press(Control.Start),
        // Starts, then builds a tower on the middle tile and one by the first bend: --script towers
        ["towers"] = new InputScript().Press(Control.Start).Wait(1).Click(new Vector2(640, 360)).Wait(1).Click(new Vector2(411, 261)).Wait(5),
    };

    public void Load()
    {
        look.Load();

        actions.Bind(Control.Build, MouseButton.Left);
        actions.Bind(Control.Start, Key.Space, MouseButton.Left);
        actions.Bind(Control.Restart, Key.R);

        scenes.Go(Build);
        screen.OnEnter(Screen.Playing, NewGame);
    }

    public void Update(GameTime time)
    {
        switch (screen.Current)
        {
            case Screen.Title when actions.Pressed(Control.Start):
            case Screen.Won or Screen.Lost when actions.Pressed(Control.Restart):
                screen.Set(Screen.Playing);
                break;
            case Screen.Playing:
                _systems.Update(time);
                break;
        }
    }

    /// <summary>The scenery, and what a new game starts with.</summary>
    private void Build(Scene scene)
    {
        scenery.Build(scene);
        scene.Spawn(Player.Start);
        scene.Spawn(waves.Start);
        scene.Spawn(new Dice(random.Stream("enemies").State));
    }

    /// <summary>
    /// Everything back to how a game starts. Runs each time the game enters Playing. Building the scene again takes
    /// away every enemy, tower and shot and starts the player and the waves afresh, since they were all spawned into it.
    /// </summary>
    private void NewGame() => scenes.Rebuild();
}
