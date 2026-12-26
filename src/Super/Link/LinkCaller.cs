using System.Net.Sockets;
using System.Text.Json;

namespace Super;

/// <summary>
/// One program on the game's link. One thread reads what it asks for and another sends what it's told, so the game's
/// own thread only ever takes from one queue and adds to another. When the program doesn't keep up, printed lines are
/// dropped and counted, and worlds are passed over: the game never waits for it.
/// The two threads wait on the socket's asynchronous calls, as those can be cancelled. Closing a socket while a thread is
/// in one of its blocking calls can wait for good on a Mac.
/// </summary>
internal sealed class LinkCaller : IDisposable
{
    private readonly NetworkStream _stream;
    private readonly LinkOutbox _said = new();
    private readonly AutoResetEvent _work = new(false);
    private readonly CancellationTokenSource _ended = new();
    private volatile bool _ending;

    /// <param name="values">How components are written.</param>
    /// <param name="hello">What it's told first.</param>
    public LinkCaller(Socket socket, JsonSerializerOptions values, params ReadOnlySpan<string> hello)
    {
        _stream = new NetworkStream(socket, ownsSocket: true);
        Asked = new LinkInbox(_stream, _said);
        World = new LinkWorld(values);
        foreach (string line in hello)
        {
            Say(line);
        }
    }

    /// <summary>What it asked for.</summary>
    public LinkInbox Asked { get; }

    /// <summary>What it's shown of the world.</summary>
    public LinkWorld World { get; }

    /// <summary>Whether it has left, or its line broke.</summary>
    public bool Gone => _ended.IsCancellationRequested;

    /// <summary>Whether it asked for what the game prints. The game's threads look at it as they print.</summary>
    public bool WatchesLog
    {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }

    /// <summary>Reads and sends from now on, on two threads of its own, until it leaves.</summary>
    public void Start()
    {
        new Thread(Read) { IsBackground = true, Name = "Super link reader" }.Start();
        new Thread(Send) { IsBackground = true, Name = "Super link sender" }.Start();
    }

    /// <summary>Tells it a line, from any thread.</summary>
    public void Say(string line)
    {
        _said.Say(line);
        _work.Set();
    }

    /// <summary>Tells it a line the game printed, from any thread. It's dropped when too many wait already.</summary>
    public void Print(string line)
    {
        _said.Print(line);
        _work.Set();
    }

    /// <summary>Shows it the world, as <see cref="LinkWorld.TryShow"/> says.</summary>
    public bool TryShow(World world, Scene? open, long tick, bool afresh)
    {
        if (!World.TryShow(world, open, tick, afresh))
        {
            return false;
        }

        _work.Set();
        return true;
    }

    /// <summary>Hangs up once everything it was told so far is sent.</summary>
    public void End()
    {
        _ending = true;
        _work.Set();
    }

    /// <summary>Waits until it's gone, for at most this long. Returns whether it is.</summary>
    public bool WaitUntilGone(TimeSpan most) => _ended.Token.WaitHandle.WaitOne(most);

    /// <summary>Hangs up at once.</summary>
    public void Dispose()
    {
        _ended.Cancel();
        Asked.Close();
        _stream.Dispose();
        _work.Set();
    }

    private void Read()
    {
        // One that has no more to ask may still want its answers.
        if (!Asked.Read(_ended.Token))
        {
            Dispose();
        }
    }

    private void Send()
    {
        try
        {
            SendAll();
        }
        catch (Exception left) when (left is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // It's gone, or the game is.
        }
        catch (Exception problem)
        {
            // Comparing calls the game's own code, off its thread. What goes wrong there ends the link and not the game.
            Dispose();
            Console.Error.WriteLine($"The game's link broke and hung up: {problem}");
        }

        Dispose();
    }

    private void SendAll()
    {
        var lines = new LinkLines();
        for (bool last = false; !last;)
        {
            _work.WaitOne();
            last = _ending;

            // Looked at before the lines are, so what was said before a world was shown is sent before it.
            bool shown = World.Waits;
            _said.Empty(lines);
            if (shown)
            {
                World.Write(lines);
            }

            _stream.WriteAsync(lines.Written, _ended.Token).AsTask().GetAwaiter().GetResult();
            lines.Clear();
        }
    }
}
