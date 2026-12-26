namespace Super;

/// <summary>
/// What cooked assets were named by, for writing them as they were read. Null for one made in code, which has no name.
/// It's safe while the game goes on, as the list of assets only grows and a slot in it is only ever replaced whole.
/// </summary>
internal static class AssetNames
{
    /// <summary>A built-in shape goes by its name, such as <c>sphere</c>, as a scene file names it.</summary>
    public static string? Of(ModelRef model, Content content) =>
        model.Index <= 0 ? ModelRef.ShapeNames.ElementAtOrDefault(-model.Index) : ItemAt(model.Index, content) as string;

    public static string? Of(TextureRef texture, Content content) => (ItemAt(texture.Index, content) as TextureItem)?.Name;

    /// <summary>The name content gave a value out by, such as a material or an effect, so a file can name it again.</summary>
    public static string? Of<T>(T value, Content content)
        where T : notnull
    {
        // ponytail: looks through every name, as only writing a scene asks. Keep a second table if it shows.
        foreach (var (key, known) in content.Store.Named)
        {
            if (key.Kind == typeof(T) && known.Equals(value))
            {
                return key.Name;
            }
        }

        return null;
    }

    private static object? ItemAt(int index, Content content) => content.Store.Items.ElementAtOrDefault(index - 1);
}
