using System.Net.Sockets;
using System.Text.Json;

namespace Super;

/// <summary>
/// Takes the calls on a game's link, one at a time, on a thread of its own. It listens on a socket that is a file, so
/// nothing is ever open on the network, and who may call is who may open the file.
/// </summary>
internal sealed class LinkListener : IDisposable
{
    /// <summary>How long a game that ends waits for its last lines to be sent.</summary>
    private static readonly TimeSpan LastWords = TimeSpan.FromSeconds(0.5);

    /// <summary>How long a call waits to see whether the program on the line is just leaving.</summary>
    private static readonly TimeSpan Leaving = TimeSpan.FromSeconds(0.5);

    /// <summary>How long it waits for one that has asked all it wanted and is still being told the last of it.</summary>
    private static readonly TimeSpan Finishing = TimeSpan.FromSeconds(5);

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

    /// <summary>
    /// Starts to listen at a path, where there must be no file, unless it's one a game that was killed listened at. What stops it is a mistake in the options.
    /// </summary>
    /// <param name="values">How components are written to who calls.</param>
    /// <param name="hello">What everyone who calls is told first, starting with the version.</param>
    public static LinkListener Open(string path, JsonSerializerOptions values, string[] hello)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            Bind(socket, path);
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
            throw new ArgumentException($"--link can't listen at '{path}'. It needs a path of at most about 100 letters, in a folder that's there, with no file at it and no other game listening there. {problem.Message}", problem);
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
        if (_onLine is { Gone: false } caller)
        {
            caller.End();
            caller.WaitUntilGone(LastWords);
            caller.Dispose();
        }

        try
        {
            File.Delete(_path);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // Its folder is gone, or it can't be taken away. It does no harm there.
        }
    }

    /// <summary>Takes the path, also from a game that ended without taking its file away.</summary>
    private static void Bind(Socket socket, string path)
    {
        var place = new UnixDomainSocketEndPoint(path);
        try
        {
            socket.Bind(place);
        }
        catch (SocketException taken) when (taken.SocketErrorCode == SocketError.AddressAlreadyInUse && IsLeftBehind(path, place))
        {
            File.Delete(path);
            socket.Bind(place);
        }
    }

    /// <summary>Whether what's at the path is a socket that nobody listens at any more, and not a file of someone's.</summary>
    private static bool IsLeftBehind(string path, UnixDomainSocketEndPoint place)
    {
        try
        {
            if (OperatingSystem.IsWindows() && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                return false;
            }

            // Only a socket can't be opened as a file. Asked to write too, as opening a pipe only to read would wait.
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            // A socket, so the next question is whether someone answers.
        }

        try
        {
            using var call = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            call.Connect(place);
            return false;
        }
        catch (SocketException silent)
        {
            return silent.SocketErrorCode == SocketError.ConnectionRefused;
        }
    }

    /// <summary>Whether the program on the line is on its way out, waiting a little to see. One that calls again at once is.</summary>
    private static bool IsLeaving(LinkCaller caller) =>
        caller.WaitUntilGone(Leaving) || (caller.Asked.IsDone && caller.WaitUntilGone(Finishing));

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

            if (_onLine is { Gone: false } there && !IsLeaving(there))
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
