namespace Super;

/// <summary>
/// Adds a bundle of cooked content to a game's own while it runs. The bundle's manifest arrives first and is checked;
/// then its data and sounds, which a browser has to hold before anything reads them; and then, on the game's thread,
/// its names join the game's and every catalog is read again, so the bundle's records are in them.
/// </summary>
internal static class ContentMounting
{
    /// <summary>
    /// The source for an address: a server for an <c>http</c> or <c>https</c> address, or any address in a browser,
    /// and a folder otherwise, which is beside the program when it's relative. An address may name the
    /// <c>content.manifest</c> itself, or the folder it's in.
    /// </summary>
    public static IContentSource SourceAt(string address)
    {
        string folder = address.EndsWith(ContentManifest.FileName, StringComparison.Ordinal)
            ? address[..^ContentManifest.FileName.Length]
            : address;
        bool web = OperatingSystem.IsBrowser()
            || folder.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || folder.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (web)
        {
            return new HttpSource(folder);
        }

        // A relative folder is beside the program, as a relative address in a browser is beside the page.
        return new FolderSource(Path.Combine(AppContext.BaseDirectory, folder));
    }

    /// <summary>Mounts what <paramref name="source"/> holds, as <c>content.Mount(...)</c> says.</summary>
    public static Task Mount(Content content, IContentSource source, CancellationToken cancellation)
    {
        if (content.Store.Files is not CookedFolder folder)
        {
            throw new InvalidOperationException(
                $"Only content read from a cooked folder can mount more, and this game's comes from {content.Store.Files.GetType().Name}.");
        }

        var arriving = Arrive(folder, source, cancellation);
        return content.Store.Waits.Add(
            () => arriving.IsCompletedSuccessfully,
            () => arriving.IsCompleted && !arriving.IsCompletedSuccessfully ? Reason(arriving) : null,
            cancellation,
            () => Land(content, folder, arriving.Result));
    }

    /// <summary>
    /// Throws a <see cref="ContentException"/> naming every name the mounted manifest shares with the content but for
    /// another object or kind. The same name for the same object, such as a shared texture both were cooked with, is fine.
    /// </summary>
    public static void RequireNoClashes(ContentManifest content, ContentManifest mounted)
    {
        var clashes = mounted.Assets
            .Where(pair => content.Assets.TryGetValue(pair.Key, out var held) && held != pair.Value)
            .Select(pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (clashes.Count > 0)
        {
            throw new ContentException([
                $"The content can't be mounted, as these names already hold something else: {string.Join(", ", clashes)}. " +
                "Give the bundle's content a folder of its own, such as the bundle's name."]);
        }
    }

    /// <summary>Reads and checks the manifest, then brings the data and sounds a browser has to hold before they're read.</summary>
    private static async Task<ContentManifest> Arrive(CookedFolder folder, IContentSource source, CancellationToken cancellation)
    {
        string where = Describe(source);
        byte[] bytes = await source.Manifest(cancellation).ConfigureAwait(false)
            ?? throw new ContentException([$"{where} has no {ContentManifest.FileName}, so there's nothing to mount."]);
        var manifest = ContentManifest.Parse(bytes, where);
        RequireReadable(folder, manifest, where);

        // Added before the bundle lands, to fetch its objects. If it then can't land, the source stays, which is
        // harmless: every object is checked against its hash, and nothing names the bundle's objects.
        folder.Objects.Mount(source, manifest.AllObjects);
        var needed = manifest.Assets.Values
            .Where(entry => entry.Kind is ContentKind.Data or ContentKind.Sound)
            .Select(entry => entry.Hash);
        await folder.Objects.Fetch(needed).WaitAsync(cancellation).ConfigureAwait(false);
        return manifest;
    }

    /// <summary>Throws a <see cref="ContentException"/> unless the game can read what the manifest names.</summary>
    private static void RequireReadable(CookedFolder folder, ContentManifest manifest, string where)
    {
        string target = folder.Manifests.Target.Length > 0 ? folder.Manifests.Target : OperatingSystem.IsBrowser() ? "web" : "desktop";
        if (manifest.Target != target)
        {
            throw new ContentException([
                $"{where} was cooked for {manifest.Target}, but this game reads content cooked for {target}. Cook the bundle with --target {target}."]);
        }

        if (manifest.Formats != ContentFormats.Current)
        {
            string cooked = manifest.Formats.Length == 0 ? "doesn't say which formats it was cooked in" : $"was cooked in the formats {manifest.Formats}";
            throw new ContentException([
                $"{where} {cooked}, but this game reads {ContentFormats.Current}. Cook the bundle with the version of Super the game uses."]);
        }
    }

    /// <summary>On the game's thread: adds the names and reads the catalogs again, all or nothing.</summary>
    private static void Land(Content content, CookedFolder folder, ContentManifest manifest)
    {
        folder.Manifests.Mount(manifest);
        try
        {
            content.Data.ReadMounted();
        }
        catch
        {
            folder.Manifests.Unmount(manifest);
            throw;
        }
    }

    private static Exception Reason(Task arriving) =>
        arriving.IsCanceled ? new OperationCanceledException() : arriving.Exception!.InnerException!;

    private static string Describe(IContentSource source) => source switch
    {
        HttpSource http => http.Address + ContentManifest.FileName,
        FolderSource folder => Path.Combine(folder.Folder, ContentManifest.FileName),
        _ => $"The {source.GetType().Name}",
    };
}
