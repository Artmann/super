namespace Rendition;

/// <summary>
/// Counts the clean probes refreshed since something the probes see last changed, which tells when the bounce of light
/// has built up: once every probe has had <paramref name="refreshesPerProbe"/> of them.
/// </summary>
internal sealed class ProbeBounce(int refreshesPerProbe)
{
    private long _refreshes;

    /// <summary>Whether any refresh has been counted, so there is a count to start again.</summary>
    public bool Counting => _refreshes > 0;

    public void Refreshed() => _refreshes++;

    /// <summary>Starts the count again, as something the probes see has changed.</summary>
    public void Restart() => _refreshes = 0;

    /// <summary>Whether the refreshes counted are enough for this many <paramref name="probes"/>.</summary>
    public bool BuiltUp(long probes) => _refreshes >= refreshesPerProbe * probes;
}
