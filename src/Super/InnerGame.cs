using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Rendition;
using Super.Ui;

namespace Super;

/// <summary>How an inner game is made: its picture's size in pixels, and what it starts with.</summary>
public sealed record InnerGameOptions(int Width, int Height)
{
    /// <summary>Seeds the inner game's <see cref="GameRandom"/>.</summary>
    public int Seed { get; init; }

    /// <summary>How the inner game is drawn. Left empty, everything is on, whatever the outer game's settings are.</summary>
    public Graphics? Graphics { get; init; }
}

/// <summary>
/// Runs games inside the game: each has a world, input, interface, content and light of its own, plays a tick for each
/// of the outer game's, and is drawn into a picture the outer game shows in its interface or on a surface. Ask for it
/// in your game's constructor. The inner games still running end with your game. See docs/inner-games.md.
/// </summary>
public sealed class InnerGames : ITickHook, IDrawHook, IDisposable
{
    private readonly List<InnerGame> _games = [];
    private readonly Content _content;
    private readonly GameTime _time;
    private readonly Action<IServiceCollection> _shared;

    public InnerGames(Content content, GameTime time, UserData userData, Saves saves)
    {
        _content = content;
        _time = time;
        _shared = inner =>
        {
            inner.AddSingleton(userData);
            inner.AddSingleton(saves);
            inner.AddSingleton(content.Store.Files);
            inner.AddSingleton(provider =>
            {
                var own = new Content(provider.GetRequiredService<IContentFiles>());
                own.Data.Mistakes = content.Data.Mistakes; // So --check-content finds the inner game's too.
                return own;
            });
        };
        // The window draws the pictures of the games in this list.
        content.Store.Inner = _games;
    }

    /// <summary>The inner games that are running, in the order they were started.</summary>
    public IReadOnlyList<InnerGame> Running => _games;

    /// <summary>
    /// Starts a game of type <typeparamref name="TGame"/> inside this one and loads it. Super makes it as it makes the
    /// outer game, so it asks for what it needs in its constructor, and gets services of its own, all but the player's
    /// <see cref="UserData"/> and <see cref="Saves"/>, which are the outer game's. <paramref name="services"/> registers
    /// more, or replaces those, such as what the outer game hands it. Its sound is off. Starting one reads its content
    /// and, in a window, waits for the GPU the first time it is drawn, so start it while loading. Dispose it to end it.
    /// </summary>
    public InnerGame<TGame> Start<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TGame>(
        InnerGameOptions options, Action<IServiceCollection>? services = null)
        where TGame : class, IGame
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Height);
        var host = new GameHost<TGame>(options.Seed, _time.TicksPerSecond, inner =>
        {
            _shared(inner);
            services?.Invoke(inner);
        }, graphics: options.Graphics);
        (host.ScreenWidth, host.ScreenHeight) = (options.Width, options.Height);
        var game = new InnerGame<TGame>(this, host);
        var item = new TextureItem(null, null, _content.Store.Files, TextureKind.Color, false) { Inner = game };
        game.Texture = TextureRef.Of(_content.Store.AddReusable(item));
        game.Image = new GameImage(options.Width, options.Height, game.Texture.Index) { Generation = game.Texture.Generation };
        _games.Add(game);
        return game;
    }

    /// <summary>Plays a tick of every inner game that isn't paused, before the outer game's Update.</summary>
    void ITickHook.BeforeUpdate()
    {
        // A copy, as an inner game's Update may end another.
        foreach (var game in _games.ToArray())
        {
            game.Tick();
        }
    }

    /// <summary>Runs the Draw of each inner game that isn't hidden. The window then draws their pictures.</summary>
    void IDrawHook.AfterDraw(View view)
    {
        // A copy, as an inner game's Draw may end another.
        foreach (var game in _games.ToArray())
        {
            if (!game.Hidden)
            {
                game.Draw(view.Blend);
            }
        }
    }

    /// <summary>
    /// Lets an inner game's picture go and stops drawing it. The picture goes first: while a model still names it,
    /// unloading it throws, and the game stays as it was.
    /// </summary>
    internal void End(InnerGame game)
    {
        if (_games.Contains(game))
        {
            _content.Unload(game.Texture);
            _games.Remove(game);
        }
    }

    /// <summary>
    /// Ends every inner game still running, when the outer game goes. Their pictures go with the outer game's content,
    /// so a model that still shows one doesn't stop them: they leave the list first, so ending them lets no picture go.
    /// </summary>
    public void Dispose()
    {
        var games = _games.ToArray();
        _games.Clear();
        foreach (var game in games)
        {
            game.Dispose();
        }
    }
}

/// <summary>
/// A game running inside the game, from <see cref="InnerGames.Start"/>. Show its picture with <see cref="Image"/> or
/// <see cref="Texture"/>; it is black until the inner game is first drawn. Dispose it to end it.
/// </summary>
public abstract class InnerGame : IDisposable
{
    private readonly InnerGames _owner;
    private readonly GameLoop _loop;
    private bool _disposed;

    /// <summary>What draws the picture, once the window has made it. Null without a window, as in a test.</summary>
    private SceneRenderer? _scene;

    private protected InnerGame(InnerGames owner, GameLoop loop)
    {
        _owner = owner;
        _loop = loop;
    }

    /// <summary>
    /// The picture as an image for the interface, the size the inner game was started at or last given with
    /// <see cref="InnerGame{TGame}.Resize"/>, which is also its screen. Its pixels live on the GPU, so they can't be read.
    /// </summary>
    public GameImage Image { get; internal set; } = null!;

    /// <summary>The picture as a texture, for a surface, a particle or a shader.</summary>
    public TextureRef Texture { get; internal set; }

    /// <summary>Stops the inner game's ticks while true. Its picture is still drawn, so its interface stays live.</summary>
    public bool Paused { get; set; }

    /// <summary>
    /// Stops the inner game's Draw and its picture while true, for one nobody can see: the picture keeps what it last
    /// showed and costs nothing. Its ticks still play unless it is <see cref="Paused"/>.
    /// </summary>
    public bool Hidden { get; set; }

    /// <summary>
    /// When set, this is the inner game's player: each of its ticks plays what's due on the script, counting from the
    /// tick it was set. Set it again to play it from the start.
    /// </summary>
    public InputScript? Script
    {
        get => _loop.Script;
        set => _loop.Script = value;
    }

    /// <summary>The inner game's own clock: how many of its ticks have played.</summary>
    public GameTime Time => _loop.Time;

    /// <summary>
    /// Raised before any of the inner game's code runs for a tick or for a frame, and <see cref="Left"/> after it.
    /// For an outer game that keeps something for the whole process pointed at the game that is running, such as a
    /// static the inner game's code reads.
    /// </summary>
    public event Action? Entering;

    /// <summary>Raised after the inner game's code has run for a tick or for a frame, even when it threw.</summary>
    public event Action? Left;

    /// <summary>Takes the renderer the window made for the picture, and tells the inner game which GPU it draws on.</summary>
    internal void Drawn(SceneRenderer scene, GpuInfo gpu)
    {
        _scene = scene;
        Fill(gpu);
    }

    /// <summary>Plays one tick, unless the game is paused.</summary>
    internal void Tick()
    {
        if (!Paused && !_disposed)
        {
            Entering?.Invoke();
            try
            {
                _loop.Tick();
            }
            finally
            {
                Left?.Invoke();
            }
        }
    }



    /// <summary>
    /// Runs the game's Draw and lays out its interface for the picture. A paused game is drawn as its last tick left
    /// it, since nothing moves on to blend towards.
    /// </summary>
    internal void Draw(float blend)
    {
        Entering?.Invoke();
        try
        {
            _loop.Draw(Paused ? 1f : blend);
        }
        finally
        {
            Left?.Invoke();
        }
    }

    /// <summary>Draws the last Draw into the picture, with the inner game's graphics settings as they are now.</summary>
    internal void Render(float seconds)
    {
        if (_scene is not { } scene || _disposed)
        {
            return;
        }

        RendererGraphics.Apply(scene, _loop.Graphics, hidden: false);
        scene.Render(_loop.View, _loop.Content, Image.Width, Image.Height, seconds);
    }

    /// <summary>Tells the inner game which GPU draws it.</summary>
    private protected abstract void Fill(GpuInfo info);

    /// <summary>
    /// Ends the inner game. Its picture goes with the next frame. Unload the models that show the picture first: while
    /// one still names it, this throws and the game plays on.
    /// </summary>
    /// <exception cref="InvalidOperationException">A model still names the picture.</exception>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _owner.End(this);
        _disposed = true;
        DisposeHost();
    }

    private protected abstract void DisposeHost();
}

/// <summary>An inner game of a known type, for reaching the game itself.</summary>
public sealed class InnerGame<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TGame> : InnerGame
    where TGame : class, IGame
{
    private readonly GameHost<TGame> _host;

    internal InnerGame(InnerGames owner, GameHost<TGame> host)
        : base(owner, host)
    {
        _host = host;
    }

    /// <summary>The inner game, as Super made it.</summary>
    public TGame Game => _host.Game;

    /// <summary>
    /// Gives the picture another size in pixels, and the game a screen that size, while it plays on. <see cref="InnerGame.Image"/>
    /// becomes another image, so show that one from now on, while <see cref="InnerGame.Texture"/> stays right. The picture is
    /// made again when the game is next drawn, which waits for the GPU, but keeps the renderer and all it has loaded, so
    /// it takes a small part of the time starting the game again would. Until then the picture keeps what it showed.
    /// </summary>
    public void Resize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (width == Image.Width && height == Image.Height)
        {
            return;
        }

        (_host.ScreenWidth, _host.ScreenHeight) = (width, height);
        Image = new GameImage(width, height, Texture.Index) { Generation = Texture.Generation };
    }

    private protected override void Fill(GpuInfo info) => _host.Gpu.Fill(info);

    private protected override void DisposeHost() => _host.Dispose();
}
