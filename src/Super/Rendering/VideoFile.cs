using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Super;

/// <summary>Streams finished frames to ffmpeg, which turns them into an mp4.</summary>
internal sealed class VideoFile
{
    /// <summary>The tallest a video can be scaled to.</summary>
    internal const int MaxOutputHeight = 8192;

    // libx264 encodes no wider picture.
    private const int MaxOutputWidth = 16384;

    private readonly string _path;
    private readonly Process _ffmpeg;
    private readonly FrameWriter _frames;
    private readonly List<string> _errors = [];

    /// <param name="outputHeight">The video's height; see <see cref="Filter"/>. Null keeps the frames' size.</param>
    public VideoFile(string path, int width, int height, int framesPerSecond, int? outputHeight = null)
    {
        Width = width;
        Height = height;
        _path = path;
        CheckOutputWidth(width, height, outputHeight);

        try
        {
            _ffmpeg = Process.Start(CreateStartInfo(path, width, height, framesPerSecond, outputHeight))
                ?? throw new InvalidOperationException("Could not start ffmpeg.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException(
                "Recording needs ffmpeg on the PATH. Install it with: winget install Gyan.FFmpeg", exception);
        }

        _ffmpeg.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is { } text)
            {
                lock (_errors)
                {
                    _errors.Add(text);
                }
            }
        };
        _ffmpeg.BeginErrorReadLine();
        _frames = new FrameWriter(_ffmpeg.StandardInput.BaseStream);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Adds a frame of RGBA pixels, which must not be changed afterwards: ffmpeg gets it on another thread.</summary>
    public void Write(byte[] pixels) => _frames.Write(pixels);

    /// <summary>How long <see cref="Write"/> has waited for ffmpeg since this was last called.</summary>
    public TimeSpan TakeWaited() => _frames.TakeWaited();

    /// <summary>
    /// Waits for ffmpeg to finish the file. With a WAV of the game's sound, adds it to the video afterwards: see
    /// <see cref="AddSound"/>.
    /// </summary>
    public void Finish(string? soundPath = null)
    {
        FinishVideo();
        if (soundPath is not null)
        {
            AddSound(_path, soundPath);
        }
    }

    /// <summary>
    /// Muxes the sound into the video without re-encoding the picture, then deletes the WAV. If that fails the video
    /// stays as it was, the WAV is left where it is, and one line says so.
    /// </summary>
    /// <param name="run">For tests: runs ffmpeg with these arguments and returns its error, or null on success.</param>
    /// <param name="log">Where the failure line goes; the console error by default.</param>
    internal static void AddSound(string videoPath, string soundPath, Func<IReadOnlyList<string>, string?>? run = null, TextWriter? log = null)
    {
        string temp = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(videoPath))!,
            Path.GetFileNameWithoutExtension(videoPath) + ".with-sound" + Path.GetExtension(videoPath));
        string? error;
        try
        {
            error = (run ?? RunFfmpeg)(
                ["-nostdin", "-y", "-hide_banner", "-loglevel", "error", "-i", videoPath, "-i", soundPath, "-c:v", "copy", "-c:a", "aac", "-shortest", temp]);
            if (error is null)
            {
                File.Move(temp, videoPath, overwrite: true);
                TryDelete(soundPath); // the sound is in the video now; a WAV that stays behind is no failure
                return;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error = exception.Message;
        }

        TryDelete(temp);
        (log ?? Console.Error).WriteLine($"Couldn't add sound to {videoPath}: {error}. The sound is in {soundPath}.");
    }

    private static string? RunFfmpeg(IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start ffmpeg.");
            string errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? null : $"ffmpeg failed with exit code {process.ExitCode}: {errors.Trim()}";
        }
        catch (Win32Exception)
        {
            return "ffmpeg isn't on the PATH";
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temp file isn't worth failing over.
        }
    }

    private void FinishVideo()
    {
        int exitCode;
        try
        {
            _frames.Finish();
        }
        finally
        {
            _ffmpeg.WaitForExit();
            exitCode = _ffmpeg.ExitCode;
            _ffmpeg.Dispose();
        }

        if (exitCode != 0)
        {
            throw new InvalidOperationException($"ffmpeg failed with exit code {exitCode}: {string.Join(' ', _errors)}");
        }
    }

    /// <summary>
    /// What ffmpeg does to each frame. With an output height other than the frames', it scales them to that height and
    /// keeps their shape. Most players need even dimensions, so an odd one is padded by a pixel.
    /// </summary>
    internal static string Filter(int height, int? outputHeight)
    {
        const string even = "pad=ceil(iw/2)*2:ceil(ih/2)*2";
        return outputHeight is { } scaled && scaled != height
            ? $"scale=-2:{scaled.ToString(CultureInfo.InvariantCulture)}:flags=lanczos,{even}"
            : even;
    }

    /// <summary>
    /// Throws when a video scaled to this height would be too wide to encode. ffmpeg would only say so once the
    /// recording stops, with nothing saved.
    /// </summary>
    internal static void CheckOutputWidth(int width, int height, int? outputHeight)
    {
        if (outputHeight is not { } scaled)
        {
            return;
        }

        long outputWidth = (long)width * scaled / height;
        if (outputWidth > MaxOutputWidth)
        {
            throw new InvalidOperationException(FormattableString.Invariant(
                $"A {width}x{height} window recorded {scaled} pixels high makes a video {outputWidth} pixels wide, and the most is {MaxOutputWidth}. Record with a smaller height."));
        }
    }

    private static ProcessStartInfo CreateStartInfo(string path, int width, int height, int framesPerSecond, int? outputHeight)
    {
        var info = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
        };

        string[] arguments =
        [
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "rawvideo", "-pixel_format", "rgba",
            "-video_size", $"{width}x{height}",
            "-framerate", framesPerSecond.ToString(CultureInfo.InvariantCulture),
            "-i", "-",

            "-vf", Filter(height, outputHeight),
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "16", "-pix_fmt", "yuv420p",
            "-movflags", "+faststart",
            path,
        ];
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return info;
    }
}
