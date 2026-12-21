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
    private string? _videoPath;
    private readonly Audio? _audio;
    private VideoFile? _video;
    private string? _soundPath;

    public GameCapture()
    {
    }

    /// <summary>With the game's audio, a recording carries its sound.</summary>
    internal GameCapture(Audio? audio)
    {
        _audio = audio;
    }

    /// <summary>
    /// While this is true each frame moves the game on by exactly one video frame. A
    /// slow capture slows the game down rather than making the video stutter.
    /// </summary>
    public bool IsRecording => _videoPath is not null;

    internal int FramesPerSecond { get; private set; }

    private int? _videoHeight;

    internal bool WantsFrame => IsRecording || _screenshots.Count > 0;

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

        if (IsRecording)
        {
            throw new InvalidOperationException($"Already recording {_videoPath}.");
        }

        _videoPath = path;
        _videoHeight = height;
        FramesPerSecond = framesPerSecond;
    }

    /// <summary>
    /// Finishes the video, and waits for the file to be complete. It includes the game's sound; if ffmpeg can't add
    /// it, the video is kept without sound and the sound is left beside it as a .wav.
    /// </summary>
    public void StopRecording()
    {
        var video = _video;
        string? soundPath = _soundPath;
        _video = null;
        _videoPath = null;
        _soundPath = null;
        try
        {
            _audio?.Device.StopRecording();
        }
        finally
        {
            video?.Finish(soundPath);
        }
    }

    public void Dispose() => StopRecording();

    /// <summary>Takes a finished frame of RGBA pixels.</summary>
    internal void Accept(byte[] pixels, int width, int height)
    {
        foreach (var (path, neutralLut) in _screenshots)
        {
            CreateFolderFor(path);
            PngFile.Write(path, neutralLut ? NeutralLutStrip.Stamped(pixels, width, height) : pixels, width, height);
        }

        _screenshots.Clear();

        if (_videoPath is null)
        {
            return;
        }

        if (_video is null)
        {
            CreateFolderFor(_videoPath);
            _video = Begin(width, height);
        }
        else if (_video.Width != width || _video.Height != height)
        {
            Console.Error.WriteLine($"The window changed size, so {_videoPath} stops here.");
            StopRecording();
            return;
        }

        _video.Write(pixels);
    }

    /// <summary>
    /// Starts the sound, then the video. If either won't start, the recording stops with nothing left running: no
    /// ffmpeg, no open .wav and no half-made files.
    /// </summary>
    private VideoFile Begin(int width, int height)
    {
        string videoPath = _videoPath!;
        string? soundPath = null;
        try
        {
            if (_audio is not null)
            {
                // The sound starts with the first picture, so the two line up. It waits beside the video until
                // the video is done, then goes into it.
                string wav = Path.ChangeExtension(videoPath, ".wav");
                _audio.Device.StartRecording(wav);
                soundPath = wav;
            }

            var video = new VideoFile(videoPath, width, height, FramesPerSecond, _videoHeight);
            _soundPath = soundPath;
            return video;
        }
        catch
        {
            _videoPath = null;

            // Only a sound this capture started is stopped; one that failed to start may belong to someone else.
            if (soundPath is not null)
            {
                _audio!.Device.StopRecording();
                File.Delete(soundPath);
            }

            throw;
        }
    }

    private static void CreateFolderFor(string path)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }
    }
}
