namespace Super.Ui;

/// <summary>The rule every way of setting the interface scale shares.</summary>
internal static class InterfaceScale
{
    /// <summary>Refuses a scale that isn't a number above zero.</summary>
    public static void Check(float value)
    {
        if (!(value > 0f) || !float.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The interface scale must be a number above zero.");
        }
    }
}
