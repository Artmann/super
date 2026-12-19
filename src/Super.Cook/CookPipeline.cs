using System.Runtime.ExceptionServices;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Super.Cook;

/// <param name="Target">The platform the content is cooked for.</param>
/// <param name="CacheFolder">Where cooked results are kept between runs. Null means no cache.</param>
/// <param name="Workers">How many sources cook at once. Zero means one per processor, up to <see cref="MaxDefaultWorkers"/>.</param>
public sealed record CookOptions(string Target = "desktop", string? CacheFolder = null, int Workers = 0)
{
    /// <summary>
    /// The most sources cooked at once when <see cref="Workers"/> isn't set. Each one holds its decoded
    /// textures, which can be hundreds of megabytes for a big model, so more workers than this cost
    /// memory without saving much time.
    /// </summary>
    public const int MaxDefaultWorkers = 8;

    /// <summary>The folder in <c>SUPER_CACHE</c>, or <c>~/.super/cache</c> when that isn't set.</summary>
    public static string DefaultCacheFolder
    {
        get
        {
            string? set = Environment.GetEnvironmentVariable("SUPER_CACHE");
            return string.IsNullOrEmpty(set)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".super", "cache")
                : set;
        }
    }

    /// <summary>
    /// The most bytes the cache may hold after a cook, least recently used files deleted first, or 0 for no limit.
    /// Null means <see cref="DefaultCacheLimit"/>.
    /// </summary>
    public long? CacheLimit { get; init; }

    /// <summary>
    /// The limit in <c>SUPER_CACHE_SIZE</c>, such as <c>8GB</c> or <c>none</c>, or <see cref="CacheSize.Default"/> when that
    /// isn't set. A value that isn't a size gives the default, and <paramref name="error"/> says what's wrong with it.
    /// </summary>
    public static long DefaultCacheLimitOrError(out string? error)
    {
        error = null;
        string? set = Environment.GetEnvironmentVariable("SUPER_CACHE_SIZE");
        if (string.IsNullOrWhiteSpace(set))
        {
            return CacheSize.Default;
        }

        if (CacheSize.TryParse(set, out long bytes, out string? problem))
        {
            return bytes;
        }

        error = $"SUPER_CACHE_SIZE: {problem}";
        return CacheSize.Default;
    }

    /// <summary>The limit in <c>SUPER_CACHE_SIZE</c>, or <see cref="CacheSize.Default"/> when that isn't set or isn't a size.</summary>
    public static long DefaultCacheLimit => DefaultCacheLimitOrError(out _);

    internal int WorkerCount => Workers > 0 ? Workers : Math.Clamp(Environment.ProcessorCount, 1, MaxDefaultWorkers);
}

public sealed record CookResult(IReadOnlyList<CookProblem> Problems, int Cooked, int FromCache)
{
    public bool Succeeded => !Problems.Any(p => p.IsError);

    /// <summary>What the cookers did that isn't a mistake, in source order. Only sources cooked this time have them, never ones from the cache.</summary>
    public IReadOnlyList<CookNote> Notes { get; init; } = [];

    /// <summary>Where the time went.</summary>
    public CookReport Report { get; init; } = CookReport.Empty;
}

/// <summary>
/// Cooks every source in some roots into a store. The store only gets a new manifest when nothing went wrong.
/// Sources cook in parallel, so a cooker's <see cref="ICooker.Cook"/> may run for several sources at once.
/// Problems and names come out in source order whatever order the cooks finish in.
/// </summary>
public sealed class CookPipeline(IReadOnlyList<ICooker> cookers, CookOptions options)
{
    /// <summary>A source to cook, with everything worked out before the cooking starts.</summary>
    private sealed record Job(SourceFile File, ICooker Cooker, JsonObject Settings);

    /// <summary>What cooking one source gave: its problems and its assets, already in the store.</summary>
    private sealed class Done
    {
        public List<CookProblem> Problems { get; } = [];

        public List<CookNote> Notes { get; } = [];

        public List<(string? Part, ManifestEntry Entry)> Assets { get; } = [];

        /// <summary>The hashes of the objects its assets point to, already in the store.</summary>
        public List<string> Objects { get; } = [];

        public CookedFile? Report { get; set; }
    }

    /// <summary>Times the steps of one cook, each from the end of the one before.</summary>
    private sealed class StepTimer
    {
        private readonly long _started = Stopwatch.GetTimestamp();
        private long _step;

        public StepTimer()
        {
            _step = _started;
        }

        public List<(string, TimeSpan)> Steps { get; } = [];

        public TimeSpan Elapsed => Stopwatch.GetElapsedTime(_started);

        public void End(string name)
        {
            long now = Stopwatch.GetTimestamp();
            Steps.Add((name, Stopwatch.GetElapsedTime(_step, now)));
            _step = now;
        }
    }

    /// <exception cref="IOException">A source is open in another program, or the store couldn't be written. Nothing was committed, so trying again is safe.</exception>
    public CookResult Cook(IReadOnlyList<ISourceRoot> roots, ICookedStore store)
    {
        var steps = new StepTimer();

        // Each root is listed once for the whole cook.
        IReadOnlyList<ISourceRoot> listed = [.. roots.Select(root => root as ListedRoot ?? new ListedRoot(root))];
        steps.End("list sources");

        var problems = new List<CookProblem>();
        var jobs = PlanJobs(listed, problems);
        steps.End("read settings");

        var caches = Caches.Open(options.CacheFolder);
        int workers = Math.Max(1, Math.Min(options.WorkerCount, jobs.Count));
        var done = CookJobs(jobs, caches, new StoreWriter(store), workers);
        steps.End("cook");

        caches.Records?.Flush();
        caches.Durations?.Save(done.Select(d => d.Report!), [.. jobs.Select(job => job.File)]);
        steps.End("save cache index");

        CacheTrim? trim = null;
        if (caches.Records is { } cache)
        {
            trim = TrimCache(cache, problems);
            steps.End("trim cache");
        }

        var collected = Collected.From(jobs, done, problems);
        if (!problems.Any(problem => problem.IsError))
        {
            store.Commit(new ContentManifest(options.Target, collected.Assets, collected.Objects, ContentFormats.Current));
        }

        steps.End("write manifest");

        var report = new CookReport(steps.Elapsed, steps.Steps, [.. done.Select(d => d.Report!)], workers, false) { Trim = trim };
        return new CookResult(problems, collected.Cooked, collected.FromCache) { Report = report, Notes = collected.Notes };
    }

    /// <summary>
    /// Reads the settings of every source and picks its cooker. Adds the settings' and sources' problems, and one for
    /// each source that should cook but has no cooker.
    /// </summary>
    private List<Job> PlanJobs(IReadOnlyList<ISourceRoot> listed, List<CookProblem> problems)
    {
        // Cookers may share an id, and then a rule's settings go to each, so their lists are taken together.
        var lists = cookers.GroupBy(cooker => cooker.Id, StringComparer.Ordinal).ToDictionary(
            group => group.Key, group => (IReadOnlyList<SettingsList>)[.. group.SelectMany(cooker => cooker.SettingsLists)], StringComparer.Ordinal);
        var settings = new CookSettings(listed, lists.Keys.ToHashSet(StringComparer.Ordinal), lists);
        var (files, gatherProblems) = Sources.Gather(listed);
        problems.AddRange(settings.Problems);
        problems.AddRange(gatherProblems);

        var jobs = new List<Job>();
        foreach (var file in files)
        {
            var cooker = FindCooker(file.Name);
            if (cooker is null)
            {
                // The Cook flag doesn't depend on the cooker id, so any id will do.
                if (settings.For(file, "").Cook)
                {
                    problems.Add(new CookProblem(file.Describe(), null,
                        $"{file.Name} has no cooker. Add a rule with \"cook\": false if it isn't an asset.", true));
                }

                continue;
            }

            var (cook, values) = settings.For(file, cooker.Id);
            if (cook)
            {
                jobs.Add(new Job(file, cooker, values));
            }
        }

        return jobs;
    }

    /// <summary>The caches a cook keeps in <see cref="CookOptions.CacheFolder"/>, or none when it has no cache folder.</summary>
    private sealed record Caches(CookCache? Records, StepCache? Steps, CookDurations? Durations)
    {
        public static Caches Open(string? folder)
        {
            if (folder is null)
            {
                return new Caches(null, null, null);
            }

            // One note of what this cook uses, shared by the record and step caches, so trimming keeps all of it.
            var usage = new CacheUsage(DateTime.UtcNow);
            return new Caches(new CookCache(folder, usage), new StepCache(folder, usage), CookDurations.Load(folder));
        }
    }

    /// <summary>Cooks every job, several at once. The results are in the jobs' order.</summary>
    private Done[] CookJobs(List<Job> jobs, Caches caches, StoreWriter writer, int workers)
    {
        var done = new Done[jobs.Count];

        // The slowest start first, so the cook doesn't end with one big model cooking alone. Each worker takes the next
        // source in this order when it's free; the results still go in source order.
        int[] order = CookDurations.StartOrder([.. jobs.Select(job => (job.File, job.Cooker))], caches.Durations);
        RunInOrder(order, workers, i => done[i] = new SourceCook(jobs[i], options.Target, caches.Records, caches.Steps, writer).Run());
        return done;
    }

    /// <summary>Runs <paramref name="cook"/> for each index on up to <paramref name="workers"/> threads, starting them in the order given.</summary>
    private static void RunInOrder(int[] order, int workers, Action<int> cook)
    {
        try
        {
            Parallel.ForEach(Partitioner.Create(order, EnumerablePartitionerOptions.NoBuffering),
                new ParallelOptions { MaxDegreeOfParallelism = workers },
                cook);
        }
        catch (AggregateException aggregate) when (aggregate.InnerExceptions.Count > 0)
        {
            // Callers tell a locked file from other failures by the exception itself, as when cooking one at a time.
            ExceptionDispatchInfo.Capture(aggregate.InnerExceptions[0]).Throw();
            throw;
        }
    }

    /// <summary>Trims the cache to its limit. A bad limit or a cache that can't be trimmed is a warning, not an error.</summary>
    private CacheTrim? TrimCache(CookCache cache, List<CookProblem> problems)
    {
        string? limitError = null;
        long limit = options.CacheLimit ?? CookOptions.DefaultCacheLimitOrError(out limitError);
        if (limitError is not null)
        {
            problems.Add(new CookProblem(cache.Folder, null, $"{limitError} Using the default, {CacheSize.Format(CacheSize.Default)}.", false));
        }

        try
        {
            var trim = cache.Trim(limit);
            if (trim.Warning() is { } warning)
            {
                problems.Add(new CookProblem(cache.Folder, null, warning, false));
            }

            return trim;
        }
        catch (InvalidOperationException exception)
        {
            // The cache was pointed at a content folder. The cook still worked; its files just aren't trimmed.
            problems.Add(new CookProblem(cache.Folder, null, exception.Message, false));
            return null;
        }
    }

    /// <summary>What every source made, added in source order, ready for the manifest.</summary>
    private sealed class Collected
    {
        /// <summary>The source each name came from, so a name made twice can name both.</summary>
        private readonly Dictionary<string, SourceFile> _madeBy = new(StringComparer.Ordinal);

        public Dictionary<string, ManifestEntry> Assets { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Objects { get; } = new(StringComparer.Ordinal);

        public List<CookNote> Notes { get; } = [];

        public int Cooked { get; private set; }

        public int FromCache { get; private set; }

        public static Collected From(List<Job> jobs, Done[] done, List<CookProblem> problems)
        {
            var collected = new Collected();
            for (int i = 0; i < jobs.Count; i++)
            {
                collected.Add(jobs[i].File, done[i], problems);
            }

            return collected;
        }

        private void Add(SourceFile file, Done done, List<CookProblem> problems)
        {
            problems.AddRange(done.Problems);
            Notes.AddRange(done.Notes);
            Objects.UnionWith(done.Objects);
            foreach (var (part, entry) in done.Assets)
            {
                AddAsset(file, part is null ? file.Name : $"{file.Name}#{part}", entry, problems);
            }

            switch (done.Report!.Outcome)
            {
                case CookOutcome.Cooked:
                    Cooked++;
                    break;
                case CookOutcome.FromCache:
                    FromCache++;
                    break;
            }
        }

        private void AddAsset(SourceFile file, string name, ManifestEntry entry, List<CookProblem> problems)
        {
            if (_madeBy.TryGetValue(name, out var first))
            {
                problems.Add(new CookProblem(file.Describe(), null, first == file
                    ? $"{file.Name} makes {name} twice."
                    : $"{name} is made by both {first.Describe()} and {file.Describe()}. A name must come from one place.", true));
                return;
            }

            _madeBy[name] = file;
            Assets[name] = entry;
        }
    }

    /// <summary>Takes one source from the cache, or cooks it and puts it in the cache. Runs on a worker thread.</summary>
    private sealed class SourceCook(Job job, string target, CookCache? cache, StepCache? stepCache, StoreWriter writer)
    {
        private readonly long _started = Stopwatch.GetTimestamp();
        private readonly PhaseClock _clock = new();
        private readonly Done _done = new();

        /// <summary>Why the source wasn't taken from the cache, for the report.</summary>
        private string? _miss;

        public Done Run()
        {
            string? key = null;
            if (cache is not null && TryRestore(cache, out key))
            {
                return _done;
            }

            var output = new CookOutput();
            var input = RunCooker(output);
            AddProblems(output);
            if (output.Problems.Any(problem => problem.IsError))
            {
                return Finish(CookOutcome.Failed, _miss, 0);
            }

            string[] hashes;
            using (_clock.Start("hash output"))
            {
                hashes = [.. output.Assets.Select(asset => Convert.ToHexStringLower(SHA256.HashData(asset.Bytes)))];
            }

            // The cache first, so the store can link to the cache's copy rather than keep the bytes a second time.
            if (key is not null && input is not null)
            {
                using (_clock.Start("write cache"))
                {
                    cache!.Save(key, job.File, input.Inputs, output, hashes);
                }
            }

            long outputBytes;
            using (_clock.Start("write store"))
            {
                outputBytes = WriteStore(output, hashes);
            }

            return Finish(CookOutcome.Cooked, _miss, outputBytes);
        }

        /// <summary>
        /// Takes the source from the cache when it's there. <paramref name="key"/> is its cache key, or null when the
        /// source couldn't be hashed.
        /// </summary>
        private bool TryRestore(CookCache cache, out string? key)
        {
            key = null;
            string? sourceHash;
            using (_clock.Start("hash source"))
            {
                sourceHash = cache.SourceHash(job.File);
            }

            if (sourceHash is null)
            {
                _miss = "source couldn't be hashed";
                return false;
            }

            key = CookCache.Key(job.Cooker.Id, job.Cooker.VersionFor(job.Settings), target, job.Settings, sourceHash);
            CacheHit? hit;
            using (_clock.Start("restore from cache"))
            {
                hit = cache.TryRestore(key, job.File, writer, out _miss);
            }

            if (hit is null)
            {
                return false;
            }

            AddHit(hit);
            return true;
        }

        private void AddHit(CacheHit hit)
        {
            foreach (var (message, line) in hit.Warnings)
            {
                _done.Problems.Add(new CookProblem(job.File.Describe(), line, message, false));
            }

            long size = 0;
            foreach (var restored in hit.Outputs)
            {
                _done.Assets.Add((restored.Part, new ManifestEntry(restored.Kind, restored.Hash, restored.Size)));
                size += restored.Size;
            }

            foreach (var (hash, objectSize) in hit.Objects)
            {
                _done.Objects.Add(hash);
                size += objectSize;
            }

            Finish(CookOutcome.FromCache, null, size);
        }

        /// <summary>Reads the source and runs its cooker. Gives the cooker's input, or null when the source couldn't be read.</summary>
        private CookInput? RunCooker(CookOutput output)
        {
            CookInput? input = null;
            try
            {
                byte[] bytes;
                using (_clock.Start("read source"))
                {
                    bytes = job.File.Root.Read(job.File.Name);
                }

                input = new CookInput(job.File, bytes, job.Settings, target, stepCache);
                long cooking = Stopwatch.GetTimestamp();
                try
                {
                    job.Cooker.Cook(input, output);
                }
                finally
                {
                    AddCookerPhases(input, cooking);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException && !InUse(exception))
            {
                output.Error(exception.Message);
            }

            return input;
        }

        /// <summary>The cooker's own phases, then whatever it didn't time.</summary>
        private void AddCookerPhases(CookInput input, long cooking)
        {
            var inside = TimeSpan.Zero;
            foreach (var (phase, elapsed) in input.Clock.Phases)
            {
                _clock.Add(phase, elapsed);
                inside += elapsed;
            }

            var rest = Stopwatch.GetElapsedTime(cooking) - inside;
            if (rest > TimeSpan.Zero)
            {
                _clock.Add(input.Clock.Phases.Count == 0 ? $"{job.Cooker.Id} cooker" : $"{job.Cooker.Id} cooker, untimed", rest);
            }
        }

        private void AddProblems(CookOutput output)
        {
            foreach (var (message, line, isError) in output.Problems)
            {
                _done.Problems.Add(new CookProblem(job.File.Describe(), line, message, isError));
            }

            // Notes aren't saved with the cache entry, so a cache hit stays quiet.
            foreach (string note in output.Notes)
            {
                _done.Notes.Add(new CookNote(job.File.Describe(), note));
            }
        }

        /// <summary>Puts the assets and shared objects in the store. Gives how many bytes they hold.</summary>
        private long WriteStore(CookOutput output, string[] hashes)
        {
            long outputBytes = 0;
            for (int i = 0; i < output.Assets.Count; i++)
            {
                var (part, kind, bytes) = output.Assets[i];
                writer.Put(hashes[i], bytes, cache?.SavedObject(hashes[i]));
                _done.Assets.Add((part, new ManifestEntry(kind, hashes[i], bytes.LongLength)));
                outputBytes += bytes.LongLength;
            }

            // Shared objects, such as textures, are already hashed, and most are in the store from another source.
            foreach (var (hash, bytes) in output.Objects)
            {
                writer.Put(hash, bytes, cache?.SavedObject(hash));
                _done.Objects.Add(hash);
                outputBytes += bytes.LongLength;
            }

            return outputBytes;
        }

        private Done Finish(CookOutcome outcome, string? miss, long size)
        {
            _done.Report = new CookedFile(job.File.Name, job.Cooker.Id, outcome, Stopwatch.GetElapsedTime(_started), _clock.Phases, miss, size);
            return _done;
        }
    }

    /// <summary>
    /// Whether a file couldn't be read because another program has it open. That isn't a mistake in
    /// the source, so it isn't reported as one: the <see cref="IOException"/> leaves
    /// <see cref="Cook"/> and the caller can try again.
    /// </summary>
    /// <remarks>
    /// On Windows it's a sharing or lock violation. A manifest that can't be replaced because the game has it open comes
    /// as access denied; <see cref="FolderStore"/> turns that into a <see cref="FileInUseException"/>, which carries a
    /// sharing violation. Other systems only lock a file a .NET program opened with <see cref="FileShare.None"/>: .NET
    /// holds an flock on it then, and another .NET open fails with EWOULDBLOCK, which comes as the HResult itself. There
    /// the HResult is the system's error number, so only the whole Windows HResult counts, not its low bits.
    /// </remarks>
    internal static bool InUse(Exception exception)
    {
        const int SharingViolation = 32;
        const int LockViolation = 33;
        const int MacWouldBlock = 35;
        const int LinuxWouldBlock = 11;
        if (exception is not IOException)
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return (exception.HResult & 0xFFFF) is SharingViolation or LockViolation;
        }

        return exception.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
            || exception.HResult == (OperatingSystem.IsMacOS() ? MacWouldBlock : LinuxWouldBlock);
    }

    private ICooker? FindCooker(string name)
    {
        ICooker? best = null;
        int bestLength = 0;
        foreach (var cooker in cookers)
        {
            foreach (string extension in cooker.Extensions)
            {
                if (extension.Length > bestLength && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    best = cooker;
                    bestLength = extension.Length;
                }
            }
        }

        return best;
    }
}

/// <summary>
/// Lets several workers put objects into one store. Each object is written once, however many sources make it,
/// and two workers never touch the same object at the same time. Different objects are written at once, which
/// <see cref="ICookedStore"/> allows.
/// </summary>
internal sealed class StoreWriter(ICookedStore store)
{
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);

    /// <summary>Puts the object in the store unless it's already there.</summary>
    /// <param name="linkFrom">A file that already holds the bytes, such as the cache's copy, for the store to link to.</param>
    public void Put(string hash, byte[] bytes, string? linkFrom = null) => PutOnce(hash, () => bytes, linkFrom);

    /// <summary>
    /// Puts the object in the store unless it's already there, making its bytes only when it isn't. The store links to
    /// <paramref name="linkFrom"/> when it can, and is given the bytes when it can't.
    /// </summary>
    /// <returns>False when <paramref name="bytes"/> gave null, so nothing was put.</returns>
    public bool PutOnce(string hash, Func<byte[]?> bytes, string? linkFrom = null)
    {
        lock (_gates.GetOrAdd(hash, _ => new object()))
        {
            if (store.Has(hash))
            {
                return true;
            }

            byte[]? made = bytes();
            if (made is null)
            {
                return false;
            }

            if (linkFrom is null || !store.TryLink(hash, linkFrom))
            {
                store.Put(hash, made);
            }

            return true;
        }
    }
}
