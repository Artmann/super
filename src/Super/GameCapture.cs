using Rendition;

namespace Super;

/// <summary>
/// Saves what the game draws, from anywhere in a game's code. The pictures come straight
/// from the renderer, so other windows and overlays can never end up in them.
/// With no window there are no pictures to capture, so a headless run saves no screenshots,
/// no video and no .wav: the sound only starts with the first picture.
/// </summary>
public sealed class GameCapture : IDisposable
{
    private const string VideoExtension = ".mp4";

    private readonly List<(string Path, bool NeutralLut)> _screenshots = [];
    private readonly Audio? _audio;
    private VideoRecording? _recording;

    public GameCapture()
    {
    }

    /// <summary>With the game's audio, a recording carries its sound.</summary>
    internal GameCapture(Audio? audio)
    {
        _audio = audio;
    }

    /// <summary>
    /// Whether a video is being recorded. Live play keeps its own frame rate meanwhile: the video leaves frames out, or
    /// shows some again, to keep to its own.
    /// </summary>
    public bool IsRecording => _recording is not null;

    internal bool WantsFrame => IsRecording || WantsScreenshot;

    /// <summary>Whether a screenshot waits for the next frame, which is then read back at once.</summary>
    internal bool WantsScreenshot => _screenshots.Count > 0;

    /// <summary>
    /// Saves the next frame as a PNG. With <paramref name="neutralLut"/>, a strip of every colour a colour table holds,
    /// 1024 by 32 pixels, is stamped in its top left
    /// corner: grade the picture in an image editor, crop the strip out and save it as a <c>.lut.png</c> for
    /// <c>Content.Lut</c>. Turn <see cref="GraphicsPicture.ColorLut"/> off for that frame, or the table in use is
    /// graded twice; <c>--neutral-lut</c> does.
    /// </summary>
    public void Screenshot(string path, bool neutralLut = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _screenshots.Add((path, neutralLut));
    }

    /// <summary>Saves every frame to an mp4 until <see cref="StopRecording"/>. This needs ffmpeg.</summary>
    /// <param name="height">
    /// The video's height in pixels: each frame is scaled to it and keeps its shape. Null keeps the window's size.
    /// The game still draws at the window's size, so a larger height adds no detail. At most 8192, and the first frame
    /// throws if the video would be wider than 16384 pixels.
    /// </param>
    /// <exception cref="PlatformNotSupportedException">In a browser, which can't run ffmpeg.</exception>
    public void StartRecording(string path, int framesPerSecond = 60, int? height = null)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException(
                "A browser can't record a video: recording needs ffmpeg, which runs only on the desktop.");
        }

        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesPerSecond);
        if (height is { } given)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(given, nameof(height));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(given, VideoFile.MaxOutputHeight, nameof(height));
        }

        if (!path.EndsWith(VideoExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Videos are saved as {VideoExtension}, so '{path}' won't work.", nameof(path));
        }

        if (_recording is not null)
        {
            throw new InvalidOperationException($"Already recording {_recording.Path}.");
        }

        _recording = new VideoRecording(_audio, path, framesPerSecond, height);
    }

    /// <summary>
    /// Finishes the video, and waits for the file to be complete. In live play the last couple of frames, which the GPU
    /// is still working on, are left out. It includes the game's sound; if ffmpeg can't add
    /// it, the video is kept without sound and the sound is left beside it as a .wav.
    /// </summary>
    public void StopRecording()
    {
        var recording = _recording;
        _recording = null;
        recording?.Finish();
    }

    public void Dispose() => StopRecording();

    /// <summary>
    /// Records the frame of live play that <paramref name="renderer"/> is about to draw, as often as the video needs it to
    /// keep its own rate, which can be never. Without a renderer nothing is drawn, and the video holds its last picture.
    /// </summary>
    internal void FollowLive(double seconds, Renderer? renderer)
    {
        if (renderer is null)
        {
            Record(recording => recording.Hold(seconds));
            return;
        }

        // Asking again before the frame is drawn gives the same picture, which then counts that many times.
        for (int due = PicturesDue(seconds); due > 0; due--)
        {
            Follow(renderer.RequestCapture());
        }
    }

    /// <summary>How many times the video needs the frame about to be drawn, at this time in live play. None when nothing is recording.</summary>
    internal int PicturesDue(double seconds) => _recording?.PicturesDue(seconds) ?? 0;

    /// <summary>
    /// How long live play has waited for ffmpeg since this was last called. That time mustn't count as play: the video
    /// would need more pictures for it, which would wait longer still.
    /// </summary>
    internal TimeSpan TakeWaited() => _recording?.TakeWaited() ?? TimeSpan.Zero;

    /// <summary>
    /// Records the frame about to be drawn from <paramref name="picture"/>, which is read back while later frames are
    /// drawn. <see cref="AcceptRead"/> puts it in the video then.
    /// </summary>
    internal void Follow(FrameCapture picture) => Record(recording => recording.Follow(picture));

    /// <summary>Puts the pictures that have been read back since the last frame in the video, in the order they were drawn.</summary>
    internal void AcceptRead()
    {
        while (_recording?.TakeReady() is { } picture)
        {
            AddToVideo(picture.Pixels, picture.Width, picture.Height);
        }
    }

    /// <summary>
    /// Takes a finished frame of RGBA pixels, which must not be changed afterwards, for the screenshots waiting for one
    /// and, unless the video follows the frame already, for the video.
    /// </summary>
    internal void Accept(byte[] pixels, int width, int height, bool toVideo = true)
    {
        foreach (var (path, neutralLut) in _screenshots)
        {
            CreateFolderFor(path);
            PngFile.Write(path, neutralLut ? NeutralLutStrip.Stamped(pixels, width, height) : pixels, width, height);
        }

        _screenshots.Clear();
        if (toVideo)
        {
            AddToVideo(pixels, width, height);
        }
    }

    private void AddToVideo(byte[] pixels, int width, int height) => Record(recording =>
    {
        if (!recording.Add(pixels, width, height))
        {
            Console.Error.WriteLine($"The window changed size, so {recording.Path} stops here.");
            StopRecording();
        }
    });

    /// <summary>
    /// Hands the recording a frame, if there is one. If its sound or video won't start, it stops with nothing left
    /// running: no ffmpeg, no open .wav and no half-made files.
    /// </summary>
    private void Record(Action<VideoRecording> add)
    {
        if (_recording is not { } recording)
        {
            return;
        }

        try
        {
            add(recording);
        }
        catch
        {
            StopRecording();
            throw;
        }
    }

    internal static void CreateFolderFor(string path)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }
    }
}
