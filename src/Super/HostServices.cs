using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Super;

/// <summary>
/// The services a game runs on, as <see cref="GameHost{TGame}"/> registers them, and the throwaway folder that stands
/// in for the player's own when none is given.
/// </summary>
internal sealed class HostServices : IDisposable
{
    private const int HeadlessAudioSeed = 1;

    private readonly string? _throwawayFolder;

    private HostServices(ServiceProvider provider, GameTime time, string? throwawayFolder)
    {
        Provider = provider;
        Time = time;
        _throwawayFolder = throwawayFolder;
    }

    public ServiceProvider Provider { get; }

    /// <summary>The clock the game's ticks count on.</summary>
    public GameTime Time { get; }

    /// <param name="seed">Seeds <see cref="GameRandom"/>.</param>
    /// <param name="ticksPerSecond">How many ticks <see cref="GameTime"/> counts in a second.</param>
    /// <param name="configure">Registers the game's own services, last, so they can replace the ones here.</param>
    /// <param name="userDataFolder">
    /// Where <see cref="UserData"/> keeps its files. Left empty, it's a throwaway folder that's
    /// deleted afterwards, so a test or a screenshot never touches the player's own settings.
    /// </param>
    /// <param name="savesFolder">
    /// Where <see cref="Saves"/> keeps its slots. Left empty, it's a <c>saves</c> folder inside the user data folder, so
    /// the player's saves sit with their settings and a run without a window uses the throwaway folder.
    /// </param>
    /// <param name="audioSeed">
    /// Seeds audio's own randomness, such as pitch variation and ambience timing. Null gives the fixed seed 1, so
    /// headless runs, screenshots and recordings sound the same every time.
    /// </param>
    /// <param name="graphics">How the game is drawn. Left empty, everything is on.</param>
    // The game is made by the service provider through its constructor, which the trimmer must keep.
    public static HostServices Build<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TGame>(
        int seed, int ticksPerSecond, Action<IServiceCollection>? configure, string? userDataFolder = null, int? audioSeed = null,
        Graphics? graphics = null, string? savesFolder = null)
        where TGame : class, IGame
    {
        var time = new GameTime(ticksPerSecond);
        var services = new ServiceCollection();
        string? throwawayFolder = userDataFolder is null ? Path.Combine(Path.GetTempPath(), "super-user-data-" + Guid.NewGuid().ToString("N")) : null;
        services.AddSingleton(new UserData(userDataFolder ?? throwawayFolder!));
        services.AddSingleton(new Saves(savesFolder ?? Path.Combine(userDataFolder ?? throwawayFolder!, "saves")));
        services.AddSingleton(time);
        services.AddSingleton(new GameRandom(seed));
        services.AddSingleton<IContentFiles>(provider => CookedFolder.BesideProgram([.. provider.GetServices<IContentSource>()]));
        services.AddSingleton<Content>();
        services.AddSingleton(provider => new Audio(provider.GetRequiredService<Content>(), audioSeed ?? HeadlessAudioSeed, provider.GetRequiredService<UserData>()));
        services.AddSingleton(graphics ?? new Graphics());
        services.AddSingleton<GameDisplay>();
        services.AddSingleton<Gpu>();
        services.AddSingleton<Input>();
        services.AddSingleton(typeof(Actions<>));
        services.AddSingleton<StateChanges>();
        services.AddSingleton(typeof(States<>));
        services.AddSingleton(provider => new GameCapture(provider.GetRequiredService<Audio>()));
        services.AddSingleton<Transitions>();
        services.AddSingleton<SplitScreen>();
        services.AddSingleton<ArtStyle>();
        services.AddSingleton<Director>();
        services.AddSingleton<World>();
        services.AddSingleton<Scenes>();
        services.AddSingleton<Systems>();
        services.AddSingleton<Grids>();
        services.AddSingleton<InnerGames>();
        AddInsight(services);
        AddHooks(services);
        services.AddSingleton<TGame>();

        // This comes last so a game or a test can replace the services above. Audio is the exception for a game: it
        // is sealed with an internal constructor, so only this factory builds it, reading sounds through whichever
        // Content ends up registered.
        configure?.Invoke(services);

        return new HostServices(services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }), time, throwawayFolder);
    }

    /// <summary>What shows whoever writes the game how it is getting on.</summary>
    private static void AddInsight(ServiceCollection services)
    {
        services.AddSingleton<GameStats>();
        services.AddSingleton<ReloadStatus>();
        services.AddSingleton<DebugDraw>();
    }

    /// <summary>What the loop calls around each tick, state change and frame, in the order they run.</summary>
    private static void AddHooks(ServiceCollection services)
    {
        services.AddSingleton<ITickHook>(provider => provider.GetRequiredService<World>());
        services.AddSingleton<ITickHook>(provider => provider.GetRequiredService<DebugDraw>());
        services.AddSingleton<ITickHook>(provider => provider.GetRequiredService<InnerGames>());
        services.AddSingleton<ITickHook, WorldMovers>();
        services.AddSingleton<ITickHook, WorldRigSteps>();
        services.AddSingleton<IStateHook>(provider => provider.GetRequiredService<World>());
        services.AddSingleton<IDrawHook, SoundSync>();
        services.AddSingleton<IDrawHook, InterfaceSounds>();
        services.AddSingleton<IDrawHook>(provider => provider.GetRequiredService<ArtStyle>());
        services.AddSingleton<IDrawHook>(provider => provider.GetRequiredService<InnerGames>());
    }

    /// <summary>Disposes the services, then deletes the throwaway folder, if there is one.</summary>
    public void Dispose()
    {
        Provider.Dispose();
        if (_throwawayFolder is not null && Directory.Exists(_throwawayFolder))
        {
            Directory.Delete(_throwawayFolder, recursive: true);
        }
    }
}
