using System.Globalization;
using System.Text;
using Rendition;

namespace Super.Profiling;

/// <summary>
/// One measured frame, in milliseconds: its parts, the GPU time the renderer read back during it, how many times it
/// stopped until the GPU had nothing left to do, how many reflection probe captures it drew, and how long the game's
/// thread ran on the CPU, which leaves out sleeps inside the GPU driver, or null where the system can't say.
/// </summary>
internal readonly record struct ProfiledFrame(
    int Ticks, double Update, double Draw, double Render, double Waiting, long AllocatedBytes, double Gpu = 0.0, int IdleWaits = 0,
    int ReflectionCaptures = 0, double? CpuTime = null)
{
    public double Total => Update + Draw + Render;
}

/// <summary>What one model adds to a frame.</summary>
internal readonly record struct ModelCost(string Name, int Copies, long TrianglesEach)
{
    public long Triangles => Copies * TrianglesEach;
}

/// <summary>Everything a profile run measured.</summary>
internal sealed record ProfileRun(
    string Title,
    int Seed,
    long Tick,
    int Width,
    int Height,
    IReadOnlyList<ProfiledFrame> Frames,
    IReadOnlyDictionary<string, double> GpuMilliseconds,
    IReadOnlyList<string[]> Stacks,
    IReadOnlyList<ModelCost>? Models = null,
    (long Camera, long Shadows) DrawnTriangles = default,
    (int Drawn, int Kept) ShadowTiles = default,
    GpuMemoryBudget GpuMemoryBudget = default,
    RangeCounts LeftOut = default,
    int DrawCalls = 0);

/// <summary>Writes a profile as plain text, short enough to read in one go, by a person or an agent.</summary>
internal static class ProfileReport
{
    private const int FunctionsShown = 20;
    private const int StacksShown = 8;
    private const int StackDepthShown = 14;

    /// <summary>How many of the slowest frames the report lists.</summary>
    private const int SlowestShown = 5;

    public static string Write(ProfileRun run)
    {
        var text = new StringBuilder();
        WriteSummary(text, run);
        WriteSlowest(text, run.Frames);
        WriteGpu(text, run);
        WriteModels(text, run);
        WriteFunctions(text, run.Stacks);
        WriteStacks(text, run.Stacks);
        return text.ToString();
    }

    /// <summary>
    /// Every measured frame on a line of its own, comma-separated with a header, for a spreadsheet or a graph of the
    /// frame times. GPU times arrive a frame or two late, as the GPU finishes after the CPU.
    /// </summary>
    public static string WriteFrames(IReadOnlyList<ProfiledFrame> frames)
    {
        var text = new StringBuilder();
        Line(text, "frame,ticks,frame_ms,update_ms,draw_ms,render_ms,waiting_ms,gpu_ms,idle_waits,reflection_captures,allocated_bytes");
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            Formatted(text,
                $"{i},{frame.Ticks},{frame.Total:0.000},{frame.Update:0.000},{frame.Draw:0.000},{frame.Render:0.000},{frame.Waiting:0.000},{frame.Gpu:0.000},{frame.IdleWaits},{frame.ReflectionCaptures},{frame.AllocatedBytes}");
        }

        return text.ToString();
    }

    /// <summary>Counts how many samples each function was running in, and was anywhere on the stack for.</summary>
    internal static List<(string Name, int Self, int Total)> Functions(IReadOnlyList<string[]> stacks)
    {
        var self = new Dictionary<string, int>();
        var total = new Dictionary<string, int>();
        foreach (var stack in stacks)
        {
            self[stack[^1]] = self.GetValueOrDefault(stack[^1]) + 1;
            foreach (string name in stack.Distinct())
            {
                total[name] = total.GetValueOrDefault(name) + 1;
            }
        }

        return total
            .Select(pair => (pair.Key, self.GetValueOrDefault(pair.Key), pair.Value))
            .OrderByDescending(function => function.Item2)
            .ThenByDescending(function => function.Value)
            .ThenBy(function => function.Key, StringComparer.Ordinal)
            .ToList();
    }

    private static void WriteSummary(StringBuilder text, ProfileRun run)
    {
        var frames = run.Frames;
        var sorted = frames.Select(frame => frame.Total).Order().ToArray();
        double total = sorted.Average();
        double waiting = frames.Average(frame => frame.Waiting);
        Formatted(text, $"{run.Title}: seed {run.Seed}, from tick {run.Tick:N0}, {run.Width}x{run.Height}, {frames.Count} frames");
        Line(text);
        Formatted(text, $"Frame: {total:0.0} ms on average ({1000.0 / total:0} fps), fastest {sorted[0]:0.0}, slowest {sorted[^1]:0.0}");
        Formatted(text, $"  CPU busy    {total - waiting,7:0.00} ms");
        Formatted(text, $"    Update    {frames.Average(frame => frame.Update),7:0.00} ms  ({frames.Sum(frame => frame.Ticks)} ticks in all)");
        Formatted(text, $"    Draw      {frames.Average(frame => frame.Draw),7:0.00} ms  (the game's Draw, and the interface)");
        Formatted(text, $"    Render    {frames.Average(frame => frame.Render) - waiting,7:0.00} ms  (recording and sending the frame to the GPU)");
        Formatted(text, $"  Waiting     {waiting,7:0.00} ms  (for the GPU and the display)");
        double busy = total - waiting;
        if (frames.All(frame => frame.CpuTime is not null))
        {
            // A driver can sleep inside a call that counts as busy, such as MoltenVK waiting for the display while it
            // submits, so the thread's own CPU time is the truer measure of the work.
            busy = Math.Min(busy, frames.Average(frame => frame.CpuTime!.Value));
            Formatted(text, $"  CPU time    {busy,7:0.00} ms  (the game's thread on the CPU, without sleeps inside the GPU driver)");
        }

        Formatted(text, $"  Allocated   {frames.Average(frame => frame.AllocatedBytes),7:N0} bytes per frame");
        Formatted(text, $"  Model draws {run.DrawCalls,7:N0} calls in the last frame (all views)");
        Line(text);
        WriteLimit(text, busy, run.GpuMilliseconds.Values.Sum());
        Line(text);
    }

    /// <summary>
    /// The slowest frames, with what each did that a smooth frame doesn't: stop until the GPU was idle, or capture a
    /// reflection probe. A frame that stopped for the GPU is a hitch the player feels.
    /// </summary>
    private static void WriteSlowest(StringBuilder text, IReadOnlyList<ProfiledFrame> frames)
    {
        int waits = frames.Sum(frame => frame.IdleWaits);
        int captures = frames.Sum(frame => frame.ReflectionCaptures);
        Formatted(text, $"Stopped until the GPU was idle {waits} times in {frames.Count} frames. Reflection probe captures: {captures}.");
        Line(text, "Slowest frames:");
        var slowest = Enumerable.Range(0, frames.Count)
            .OrderByDescending(i => frames[i].Total)
            .ThenBy(i => i)
            .Take(SlowestShown);
        foreach (int i in slowest)
        {
            var frame = frames[i];
            Formatted(text,
                $"  frame {i,4}  {frame.Total,7:0.0} ms  GPU {frame.Gpu,6:0.0} ms  {frame.IdleWaits} idle waits  {frame.ReflectionCaptures} reflection captures");
        }

        Line(text);
    }

    /// <summary>
    /// Compares time spent working. Waiting says little, because a frame also waits for the
    /// display, even with nothing left to do.
    /// </summary>
    private static void WriteLimit(StringBuilder text, double cpu, double gpu)
    {
        if (gpu == 0.0)
        {
            Formatted(text, $"CPU busy {cpu:0.0} ms per frame. Without GPU times, there's no telling which side is the limit.");
            return;
        }

        string limit = gpu > cpu ? "GPU" : "CPU";
        Formatted(text, $"Limited by the {limit}: CPU busy {cpu:0.0} ms, GPU busy {gpu:0.0} ms per frame, enough for about {1000.0 / Math.Max(cpu, gpu):0} fps.");
    }

    private static void WriteGpu(StringBuilder text, ProfileRun run)
    {
        if (run.GpuMilliseconds.Count == 0)
        {
            Line(text, "GPU: this GPU can't time its passes.");
            Line(text);
            return;
        }

        double total = run.GpuMilliseconds.Values.Sum();
        Formatted(text, $"GPU: {total:0.00} ms per frame");
        foreach (var (name, milliseconds) in run.GpuMilliseconds.OrderByDescending(pass => pass.Value))
        {
            Formatted(text, $"  {name,-18} {milliseconds,7:0.00} ms  {milliseconds / total,4:0%}");
        }

        Line(text);
        WriteBudget(text, run.GpuMemoryBudget);
    }

    /// <summary>The GPU's memory and the game's budget of it, which, when crowded, makes every pass's time suspect.</summary>
    private static void WriteBudget(StringBuilder text, GpuMemoryBudget memory)
    {
        if (memory.Budget <= 0)
        {
            return;
        }

        const long megabyte = 1024 * 1024;
        Formatted(text,
            $"GPU memory: the game uses {memory.Used / megabyte:N0} MB, of the {memory.Budget / megabyte:N0} MB the system lets it use. The GPU has {memory.Size / megabyte:N0} MB.");
        if (memory.Crowded)
        {
            Line(text, "Other programs hold much of the GPU's memory, so some of the game's may be in system memory, where passes that read it are slow.");
            Line(text, "Close them before comparing times.");
        }

        Line(text);
    }

    private static void WriteModels(StringBuilder text, ProfileRun run)
    {
        var (models, drawn, tiles, left) = (run.Models ?? [], run.DrawnTriangles, run.ShadowTiles, run.LeftOut);
        if (models.Count == 0)
        {
            return;
        }

        long total = models.Sum(model => model.Triangles);
        Formatted(text, $"Scene: {models.Sum(model => model.Copies):N0} models, {total:N0} triangles at full detail");
        Formatted(text, $"Drawn after culling and detail: {drawn.Camera:N0} triangles for the camera, {drawn.Shadows:N0} for shadows");
        if (tiles.Drawn + tiles.Kept > 0)
        {
            Formatted(text, $"Light shadow tiles: {tiles.Drawn:N0} drawn, {tiles.Kept:N0} kept from earlier frames");
        }

        if (left != default)
        {
            Formatted(text, $"Left out: {left.TooFar:N0} too far away, {left.TooSmall:N0} too small, {left.Hidden:N0} hidden behind other things, and {left.NoShadow:N0} more cast no shadow");
        }

        foreach (var model in models.OrderByDescending(model => model.Triangles))
        {
            double share = (double)model.Triangles / total;
            Formatted(text, $"  {share,4:0%}  {model.Copies,6:N0} x {model.TrianglesEach,10:N0}  {model.Name}");
        }

        Line(text);
    }

    private static void WriteFunctions(StringBuilder text, IReadOnlyList<string[]> stacks)
    {
        if (stacks.Count == 0)
        {
            Line(text, "CPU: no samples were collected.");
            return;
        }

        Formatted(text, $"CPU: {stacks.Count:N0} samples of the game's thread. Waiting counts as time, so waits for the GPU and the display show up, mostly as Renderer.Render.");
        Line(text, "Self is time in the function itself, and total includes what it calls.");
        Line(text);
        Line(text, "   Self   Total  Function");
        foreach (var (name, self, total) in Functions(stacks).Take(FunctionsShown))
        {
            Formatted(text, $"{Share(self, stacks.Count)}  {Share(total, stacks.Count)}  {name}");
        }

        Line(text);
    }

    private static void WriteStacks(StringBuilder text, IReadOnlyList<string[]> stacks)
    {
        var groups = stacks
            .GroupBy(stack => string.Join('\n', stack))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Take(StacksShown);
        foreach (var group in groups)
        {
            Formatted(text, $"{Share(group.Count(), stacks.Count).Trim()} of samples:");
            string[] stack = group.First();
            foreach (string name in stack.TakeLast(StackDepthShown))
            {
                Formatted(text, $"  {name}");
            }

            Line(text);
        }
    }

    private static string Share(int part, int whole) =>
        ((double)part / whole).ToString("0.0%", CultureInfo.InvariantCulture).PadLeft(6);

    // Not an overload of Line: a $"" string would pick the string one and use the machine's culture.
    private static void Formatted(StringBuilder text, FormattableString line) =>
        text.Append(line.ToString(CultureInfo.InvariantCulture)).Append('\n');

    private static void Line(StringBuilder text, string line = "") => text.Append(line).Append('\n');
}
