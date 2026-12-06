namespace Super;

/// <summary>Files read from disk while the game runs, outside the cooked content.</summary>
internal static class LooseFiles
{
    /// <summary>The file's bytes. A file that can't be read stops here with a <see cref="ContentException"/> naming it.</summary>
    public static byte[] Read(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ContentException([$"{path} can't be read: {e.Message}"]);
        }
    }
}
