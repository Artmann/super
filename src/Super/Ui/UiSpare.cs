namespace Super.Ui;

/// <summary>
/// Things layout needs for a moment, such as a list to work in, kept between frames so a steady frame makes none.
/// Take one, use it, clear it and give it back. Layout goes down the tree, so each level takes its own while the
/// levels above still hold theirs. They're kept per thread, as each thread lays out its own trees.
/// </summary>
internal static class UiSpare<T>
    where T : class, new()
{
    [ThreadStatic]
    private static Stack<T>? s_free;

    public static T Take() => s_free is { Count: > 0 } free ? free.Pop() : new T();

    /// <summary>Gives it back. Clear it first, so it doesn't keep a tree that's gone alive.</summary>
    public static void Return(T spare) => (s_free ??= new Stack<T>()).Push(spare);
}
