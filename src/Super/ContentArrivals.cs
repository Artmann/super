namespace Super;

/// <summary>
/// Waiting for content, mounting more, and what happens when it can't arrive: <c>content.Ready()</c>, <c>content.Fetch(...)</c>, <c>content.Mount(...)</c>,
/// <c>content.Failed</c> and <c>content.Retry()</c>. A tick finishes the tasks at its start, on the game's thread,
/// so the code after an <c>await</c> runs there, between ticks, as the game's own code does.
/// </summary>
public static class ContentArrivals
{
    extension(Content content)
    {
        /// <summary>
        /// What failed to load, one line per item, such as a model a browser couldn't fetch. A failed item isn't drawn,
        /// and <see cref="Content.IsLoaded"/> stays false, until a retry loads it or the game unloads it.
        /// </summary>
        public IReadOnlyList<string> Failed => content.Store.Loading.Problems;

        /// <summary>
        /// Done once everything named so far is ready to draw, as <see cref="Content.IsLoaded"/> says. It fails with a
        /// <see cref="ContentException"/> listing what failed, when something did.
        /// </summary>
        public Task Ready(CancellationToken cancellation = default) => WhenLoaded(content.Store, cancellation);

        /// <summary>
        /// Brings the content of these names from the game's sources ahead of time, so it can be read at once when it's
        /// named, such as a model whose rig a game reads as it loads. A browser can't wait while it reads, so content
        /// read the moment it's named, rather than loaded over the next frames, must be fetched first or be part of the
        /// page. Content already beside the game is done at once. It fails with a <see cref="ContentException"/> when an
        /// object can't arrive. A model's shared textures and geometry come when the model loads, not here.
        /// </summary>
        public Task Fetch(params string[] names) => WhenFetched(content.Store, names);

        /// <summary>Tries everything that failed again, fetching what didn't arrive from the game's sources.</summary>
        public void Retry()
        {
            (content.Store.Files as CookedFolder)?.Objects.Arrivals?.Retry();
            content.Store.Loading.Retry();
        }
    }

    extension(Content content)
    {
        /// <summary>
        /// Adds a bundle of cooked content to the game's, from a folder or a server address that holds a
        /// <c>content.manifest</c> and its objects, such as <c>https://cdn.example.com/winter/</c>. In a browser an
        /// address may be relative to the page. Once the task is done the bundle's names can be named and its data
        /// records are in every catalog. It fails with a <see cref="ContentException"/> when the bundle was cooked for
        /// another target or by another version of Super, when one of its names already holds something else, or when
        /// its data can't arrive or be read; then nothing of it is added. A manifest's hashes only check that objects
        /// are what the manifest names, not that the manifest is from someone the game trusts, so mount only content
        /// from a source you would ship the game from.
        /// </summary>
        public Task Mount(string address, CancellationToken cancellation = default) =>
            ContentMounting.Mount(content, ContentMounting.SourceAt(address), cancellation);

        /// <summary>Adds the bundle of cooked content a source holds, as <see cref="Mount(Content, string, CancellationToken)"/> does.</summary>
        public Task Mount(IContentSource source, CancellationToken cancellation = default) =>
            ContentMounting.Mount(content, source, cancellation);
    }

    private static Task WhenLoaded(ContentItems store, CancellationToken cancellation)
    {
        if (Problem(store) is { } problem)
        {
            return Task.FromException(problem);
        }

        return store.Loading.IsLoaded ? Task.CompletedTask : store.Waits.Add(() => store.Loading.IsLoaded, () => Problem(store), cancellation);
    }

    private static Task WhenFetched(ContentItems store, string[] names)
    {
        foreach (string name in names)
        {
            if (store.Files.KindOf(name) is null)
            {
                throw new ContentException([ContentNames.Missing(store.Files, name)]);
            }
        }

        // The fetches themselves are polled, not a task joining them, which ends a moment after the last of them.
        var fetches = store.Files is CookedFolder folder ? folder.Objects.Fetches(names.Select(folder.HashOf)) : [];
        if (fetches.All(fetch => fetch.IsCompleted))
        {
            return Task.WhenAll(fetches);
        }

        return store.Waits.Add(() => fetches.All(fetch => fetch.IsCompletedSuccessfully), () => Failure(fetches), CancellationToken.None);
    }

    /// <summary>Why the fetches failed, once all have ended and one failed, as a task joining them would say.</summary>
    private static Exception? Failure(List<Task<byte[]>> fetches) =>
        fetches.All(fetch => fetch.IsCompleted) ? fetches.FirstOrDefault(fetch => fetch.IsFaulted)?.Exception?.InnerException : null;

    private static ContentException? Problem(ContentItems store) =>
        store.Loading.Problems is { Count: > 0 } problems ? new ContentException(problems) : null;
}
