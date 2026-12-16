namespace Rendition.Gpu.D3D12;

/// <summary>How the backend says what failed once it has started, and what it can't do yet.</summary>
internal static class D3D12Errors
{
    /// <summary>What the backend can't do yet, in the words the renderer shows when it gets that far.</summary>
    public static NotSupportedException Unsupported(string doing) => new($"Direct3D 12 can't {doing} yet.");

    /// <summary>Throws saying what failed when <paramref name="result"/> is a failure.</summary>
    public static void Check(int result, string doing)
    {
        if (result < 0)
        {
            throw new InvalidOperationException($"Direct3D 12 couldn't {doing} (0x{result:X8}).");
        }
    }
}
