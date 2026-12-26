using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Super.Testing;

namespace Super.Tests.Link;

/// <summary>These tests take over the console, which belongs to the whole process, and wait for real threads.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LinkCollection
{
    public const string Name = "Game link";
}

/// <summary>A game with a link and a program that calls it, through a real socket.</summary>
internal sealed class LinkStage : IDisposable
{
    private const int TicksPerSecond = 50;

    private readonly string _folder = Directory.CreateTempSubdirectory("link").FullName;
    private readonly LinkConsole _console = new();
    private readonly List<LinkProgram> _programs = [];

    public LinkStage(MemoryContent? files = null, bool keepsRunning = false)
    {
        Host = new GameHost<Quiet>(1, TicksPerSecond, services => services.AddContentFiles(files ?? new MemoryContent()))
        {
            KeepsRunningAfterErrors = keepsRunning,
            Errors = TextWriter.Null,
        };
        World = (World)Host.GetService(typeof(World));
        Scenes = (Scenes)Host.GetService(typeof(Scenes));
        Path = System.IO.Path.Combine(_folder, "game");
        Link = GameLink.Open(Path, "My \"game\"", Host, Scenes, _console);
    }

    public string Path { get; }

    public GameHost<Quiet> Host { get; }

    public World World { get; }

    public Scenes Scenes { get; }

    public GameLink Link { get; }

    public FixedStepClock Clock { get; } = new(TicksPerSecond);

    /// <summary>One frame that lasts just as long as a tick.</summary>
    public int Frame() => Link.Step(Clock, 1.0001 / TicksPerSecond);

    public LinkProgram Call()
    {
        var program = new LinkProgram(Path, () => Frame());
        _programs.Add(program);
        return program;
    }

    /// <summary>A program that was told of the world as it is, and what it was told, with the tick last.</summary>
    public (LinkProgram Program, List<string> Told) Watch()
    {
        var program = Call();
        program.Send("watch entities");
        program.Until("ok 1");
        return (program, program.Until("tick"));
    }

    /// <summary>Plays one tick with the game paused and gives what was told of it. The lines between are left out.</summary>
    public List<string> Step(LinkProgram program)
    {
        program.Send("step");
        program.Until("ok");
        return program.Until("tick");
    }

    public void Dispose()
    {
        _programs.ForEach(program => program.Dispose());
        Link.Dispose();
        _console.Dispose();
        Host.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    internal sealed class Quiet : IGame
    {
        public Action? Each { get; set; }

        public void Update(GameTime time) => Each?.Invoke();
    }
}

/// <summary>A program on a game's link, as a script would be: it sends lines and reads lines.</summary>
internal sealed class LinkProgram : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly Socket _socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly StreamReader _reader;
    private Task<string?>? _next;

    public LinkProgram(string path, Action meanwhile)
    {
        Meanwhile = meanwhile;
        _socket.Connect(new UnixDomainSocketEndPoint(path));
        _reader = new StreamReader(new NetworkStream(_socket), Encoding.UTF8);
    }

    /// <summary>What goes on while it waits for a line: the game's frames, unless the test plays those itself.</summary>
    public Action Meanwhile { get; set; }

    public void Send(string line) => _socket.Send(Encoding.UTF8.GetBytes(line + "\n"));

    /// <summary>The next line, or null when the game has hung up.</summary>
    public string? Next()
    {
        _next ??= _reader.ReadLineAsync();
        var limit = DateTime.UtcNow + Limit;
        while (!_next.Wait(1))
        {
            Assert.True(DateTime.UtcNow < limit, "The game said nothing more.");
            Meanwhile();
        }

        string? line = _next.Result;
        _next = null;
        return line;
    }

    /// <summary>The lines up to one that starts with one of these, and that one.</summary>
    public List<string> Until(params string[] starts)
    {
        var lines = new List<string>();
        while (true)
        {
            string line = Next() ?? throw new InvalidOperationException($"The game hung up before saying {string.Join(" or ", starts)}, after {string.Join(" / ", lines)}.");
            lines.Add(line);
            if (starts.Any(start => line == start || line.StartsWith(start + " ", StringComparison.Ordinal)))
            {
                return lines;
            }
        }
    }

    /// <summary>Says that it has no more to ask, and still listens.</summary>
    public void EndAsking() => _socket.Shutdown(SocketShutdown.Send);

    /// <summary>Every line until the game hangs up.</summary>
    public List<string> Rest()
    {
        var lines = new List<string>();
        while (Next() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    public void Dispose()
    {
        _reader.Dispose();
        _socket.Dispose();
    }
}
