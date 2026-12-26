using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Super;

/// <summary>
/// One program on the game's link. One thread reads what it asks for and another sends what it's told, so the game's
/// own thread only ever takes from one queue and adds to another. When the program doesn't keep up, lines are dropped
/// and counted, and worlds are passed over: the game never waits for it.
/// The two threads wait on the socket's asynchronous calls, as those can be cancelled. Closing a socket while a thread is
/// in one of its blocking calls can wait for good on a Mac.
/// </summary>
internal sealed class LinkCaller : IDisposable
{
    /// <summary>How many requests wait for the game before the program that sends them has to.</summary>
    private const int MostRequests = 1000;

    private readonly NetworkStream _stream;
    private readonly BlockingCollection<string> _requests = new(MostRequests);
    private readonly LinkOutbox _said = new();
    private readonly AutoResetEvent _work = new(false);
    private readonly LinkComponents _components;
    private readonly WorldCopy _world;
    private readonly CancellationTokenSource _ended = new();
    private volatile bool _watchesLog;

    /// <param name="values">How components are written.</param>
    /// <param name="hello">What it's told first.</param>
    public LinkCaller(Socket socket, JsonSerializerOptions values, params ReadOnlySpan<string> hello)
    {
        _stream = new NetworkStream(socket, ownsSocket: true);
        _components = new LinkComponents(values);
        _world = new WorldCopy(_components);
        foreach (string line in hello)
        {
            Say(line);
        }
    }

    /// <summary>Whether it has left, or its line broke.</summary>
    public bool Gone => _ended.IsCancellationRequested;

    /// <summary>Whether it asked for what the game prints. The game's threads look at it as they print.</summary>
    public bool WatchesLog
    {
        get => _watchesLog;
        set => _watchesLog = value;
    }

    /// <summary>Reads and sends from now on, on two threads of its own, until it leaves.</summary>
    public void Start()
    {
        new Thread(Read) { IsBackground = true, Name = "Super link reader" }.Start();
        new Thread(Send) { IsBackground = true, Name = "Super link sender" }.Start();
    }

    /// <summary>The next thing it asked for, if there is one.</summary>
    public bool TryTake([MaybeNullWhen(false)] out string request) => _requests.TryTake(out request);

    /// <summary>Tells it a line, from any thread.</summary>
    public void Say(string line)
    {
        _said.Add(line);
        _work.Set();
    }

    /// <summary>
    /// Shows it the world at the end of a tick, on the game's thread. Returns false, having done nothing, while it's
    /// still being told of an earlier one.
    /// </summary>
    /// <param name="afresh">Whether to tell it of everything there is, and not only of what changed.</param>
    public bool TryShow(World world, Scene? open, long tick, bool afresh)
    {
        if (_world.Filled)
        {
            return false;
        }

        _world.Fill(world, open, tick, afresh);
        _work.Set();
        return true;
    }

    public void Dispose()
    {
        _ended.Cancel();
        _requests.CompleteAdding();
        _stream.Dispose();
        _work.Set();
    }

    private void Read()
    {
        try
        {
            using var reader = new StreamReader(_stream, Encoding.UTF8);
            while (reader.ReadLineAsync(_ended.Token).AsTask().GetAwaiter().GetResult() is { } line)
            {
                _requests.Add(line);
            }
        }
        catch (Exception left) when (left is IOException or InvalidOperationException or OperationCanceledException)
        {
            // It's gone, or the game is.
        }

        Dispose();
    }

    private void Send()
    {
        var lines = new LinkLines();
        var entities = new LinkEntities(_components);
        try
        {
            while (!Gone)
            {
                _work.WaitOne();

                // Looked at before the lines are, so what was said before a world was shown is sent before it.
                bool shown = _world.Filled;
                _said.Empty(lines);
                if (shown)
                {
                    if (_world.Afresh)
                    {
                        _components.ForgetAll();
                        entities = new LinkEntities(_components);
                    }

                    entities.Write(_world, lines);
                    _world.Release();
                }

                _stream.WriteAsync(lines.Written, _ended.Token).AsTask().GetAwaiter().GetResult();
                lines.Clear();
            }
        }
        catch (Exception left) when (left is IOException or ObjectDisposedException or OperationCanceledException)
        {
            Dispose();
        }
        catch (Exception problem)
        {
            // Comparing calls the game's own code, off its thread. What goes wrong there ends the link and not the game.
            Dispose();
            Console.Error.WriteLine($"The game's link broke and hung up: {problem}");
        }
    }
}
