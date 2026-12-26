using System.Net.Sockets;
using System.Text.Json;

namespace Super;

/// <summary>
/// Takes the calls on a game's link, one at a time, on a thread of its own. It listens on a socket that is a file, so
/// nothing is ever open on the network, and who may call is who may open the file.
/// </summary>
internal sealed class LinkListener : IDisposable
{
    private readonly string _path;
    private readonly Socket _socket;
    private readonly JsonSerializerOptions _values;
    private readonly string[] _hello;
    private readonly CancellationTokenSource _ended = new();
    private volatile LinkCaller? _onLine;

    private LinkListener(string path, Socket socket, JsonSerializerOptions values, string[] hello)
    {
        _path = path;
        _socket = socket;
        _values = values;
        _hello = hello;
    }

    /// <summary>Who called last, who may be gone by now, or null when nobody has.</summary>
    public LinkCaller? OnLine => _onLine;

    /// <summary>Stops a game that wasn't run from source, such as a published one, whose players get no link.</summary>
    public static void RequireSource(IContentFiles files)
    {
        if (files is not CookedFolder { Dev: not null })
        {
            throw new ArgumentException($"--link only works in a game with content that's run from source, where the build writes {DevSettings.FileName} beside it. A published game has no link.");
        }
    }

    /// <summary>Starts to listen at a path, where there must be no file yet. What stops it is a mistake in the options.</summary>
    /// <param name="values">How components are written to who calls.</param>
    /// <param name="hello">What everyone who calls is told first, starting with the version.</param>
    public static LinkListener Open(string path, JsonSerializerOptions values, string[] hello)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(path));
            if (!OperatingSystem.IsWindows())
            {
                // Before it listens, so nobody else on the machine gets in. On Windows the folder's own rights say who may.
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            socket.Listen();
        }
        catch (Exception problem) when (problem is SocketException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            socket.Dispose();
            throw new ArgumentException($"--link can't listen at '{path}'. It needs a path of at most about 100 letters, in a folder that's there, with no file at it yet. {problem.Message}", problem);
        }

        var listener = new LinkListener(path, socket, values, hello);
        new Thread(listener.Answer) { IsBackground = true, Name = "Super link" }.Start();
        return listener;
    }

    /// <summary>Stops listening, hangs up and takes the file away.</summary>
    public void Dispose()
    {
        _ended.Cancel();
        _socket.Dispose();
        _onLine?.Dispose();
        File.Delete(_path);
    }

    private void Answer()
    {
        while (true)
        {
            Socket call;
            try
            {
                // Cancelled when the game ends. Closing the socket doesn't end a blocking call on every system.
                call = _socket.AcceptAsync(_ended.Token).AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ended) when (ended is SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // The game ended.
                return;
            }

            if (_onLine is { Gone: false })
            {
                Refuse(call);
                continue;
            }

            var caller = new LinkCaller(call, _values, _hello);
            _onLine = caller;
            caller.Start();
        }
    }

    private void Refuse(Socket call)
    {
        try
        {
            using var stream = new NetworkStream(call, ownsSocket: true);
            stream.Write(System.Text.Encoding.UTF8.GetBytes($"{_hello[0]}\nrefused 0 \"Another program is on this game's link.\"\n"));
        }
        catch (IOException)
        {
            // It left before it heard.
        }
    }
}
