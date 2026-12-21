using Rendition;

namespace Super;

/// <summary>
/// One video of <see cref="GameCapture"/>'s, from its first picture to the finished file, with the game's sound when
/// there is audio. The sound starts with the first picture, so the two line up. It waits beside the video as a .wav until
/// the video is done, then goes into it.
/// </summary>
internal sealed class VideoRecording(Audio? audio, string path, int framesPerSecond, int? height)
{
    private readonly PendingPictures _pending = new();
    private readonly VideoPace _pace = new(framesPerSecond);
    private byte[]? _last;
    private VideoFile? _video;
    private string? _soundPath;
    private bool _awaitsFirst;

    public string Path => path;

    /// <summary>How many times the frame about to be drawn, at this time in live play, goes in the video: see <see cref="VideoPace"/>.</summary>
    public int PicturesDue(double seconds) => _pace.Due(seconds);

    /// <summary>How long adding pictures has waited for ffmpeg since this was last called.</summary>
    public TimeSpan TakeWaited() => _video?.TakeWaited() ?? TimeSpan.Zero;

    /// <summary>
    /// Shows the last picture for as long as live play has gone on without drawing, as in a minimized window, so the
    /// video stays as long as the sound.
    /// </summary>
    public void Hold(double seconds)
    {
        if (!_pace.Started)
        {
            return;
        }

        for (int due = _pace.Due(seconds); due > 0 && _last is not null; due--)
        {
            _video!.Write(_last);
        }
    }

    /// <summary>
    /// Adds the picture the frame about to be drawn copies, which is read back while later frames are drawn.
    /// </summary>
    public void Follow(FrameCapture picture)
    {
        StartSound();
        _pending.Add(picture);
        _awaitsFirst = _video is null;
    }

    /// <summary>The oldest picture followed, once it has been read back, for <see cref="Add"/>.</summary>
    public FrameCapture? TakeReady() => _pending.TakeReady();

    /// <summary>
    /// Adds a frame of RGBA pixels, which must not be changed afterwards. False when it isn't the size of the frames
    /// before it, so the video can't go on.
    /// </summary>
    public bool Add(byte[] pixels, int frameWidth, int frameHeight)
    {
        _awaitsFirst = false;
        StartSound();
        if (_video is null)
        {
            GameCapture.CreateFolderFor(path);
            _video = new VideoFile(path, frameWidth, frameHeight, framesPerSecond, height);
        }

        if (_video.Width != frameWidth || _video.Height != frameHeight)
        {
            return false;
        }

        _video.Write(pixels);
        _last = pixels;
        return true;
    }

    /// <summary>
    /// Ends the sound and finishes the file. Without a video, as when ffmpeg didn't start or no picture was read back in
    /// time, no sound is left either. One line says so when it was the picture that didn't come.
    /// </summary>
    /// <param name="log">Where that line goes; the console error by default.</param>
    public void Finish(TextWriter? log = null)
    {
        if (_awaitsFirst)
        {
            (log ?? Console.Error).WriteLine($"The recording stopped before its first picture was ready, so {path} wasn't saved.");
        }

        try
        {
            // Only a sound this recording started; another may belong to someone else.
            if (_soundPath is not null)
            {
                audio!.Device.StopRecording();
            }
        }
        finally
        {
            if (_video is not null)
            {
                _video.Finish(_soundPath);
            }
            else if (_soundPath is not null)
            {
                File.Delete(_soundPath);
            }
        }
    }

    private void StartSound()
    {
        if (audio is null || _soundPath is not null)
        {
            return;
        }

        string wav = System.IO.Path.ChangeExtension(path, ".wav");
        GameCapture.CreateFolderFor(wav);
        audio.Device.StartRecording(wav);
        _soundPath = wav;
    }
}
