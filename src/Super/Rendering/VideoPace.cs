namespace Super;

/// <summary>
/// Says how many pictures a video needs from each frame of live play, so the game draws at its own rate and the video
/// keeps its own. Frames are left out when the game draws faster than the video, and shown again when it draws slower.
/// </summary>
internal sealed class VideoPace(int framesPerSecond)
{
    // How far past its turn, in pictures, a frame is taken or taken twice. Half a picture to each side of 1 would do for
    // steady frames; the wider range keeps a game that draws at the video's own rate from skipping and repeating
    // frames whenever one comes a little early or late.
    private const double Least = 0.25;
    private const double Twice = 1.75;

    private double? _start;
    private long _taken;

    /// <summary>Whether the video has begun, which the first <see cref="Due"/> does.</summary>
    public bool Started => _start is not null;

    /// <summary>How many times the frame drawn at this time, in seconds of play, goes in the video.</summary>
    public int Due(double seconds)
    {
        _start ??= seconds;
        double behind = ((seconds - _start.Value) * framesPerSecond) - _taken + 1;
        int due = behind switch
        {
            < Least => 0,
            < Twice => 1,
            _ => (int)(behind + Least),
        };
        _taken += due;
        return due;
    }
}
