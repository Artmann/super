using System.Reflection;
using Rendition;

namespace Super;

/// <summary>
/// Everything that changes in the running game as it is saved, for a game someone looks at in a window: swaps in saved
/// shaders between frames, and tells <see cref="ReloadStatus"/> how shaders, content and code are getting on.
/// </summary>
/// <param name="shaders">Compiles saved shaders, or null when their sources aren't watched.</param>
/// <param name="swap">Puts compiled shaders on the GPU. Throws when the running game can't take them in.</param>
internal sealed class LiveReloads(
    ReloadStatus status, ContentLive content, ShaderWatch? shaders, Action<IReadOnlySet<string>> swap, Action<string> log) : IDisposable
{
    // Compiled, but the running game couldn't take them in.
    private readonly HashSet<string> _refused = [];
    private IReadOnlyList<string> _notCompiled = [];
    private int _contentReloads = content.GoodReloads;
    private SourceWatch? _code;

    /// <summary>Starts watching what a game's window reloads. A published game has no sources, so nothing is watched.</summary>
    /// <param name="cooksContent">Whether the game's content is cooked from its sources as they are saved.</param>
    public static LiveReloads Start(GameLoop host, Renderer renderer, bool cooksContent)
    {
        var shaders = ShaderWatch.Start(ShaderWatch.DefaultFolder, renderer.Gpu.Backend, Console.WriteLine);
        var reloads = new LiveReloads(host.DrawSteps.Interface.Reloads, host.Content.Data.Live, shaders, changed => renderer.Assets.ReloadShaders(changed), Console.WriteLine);
        bool fromSource = HotReload.IsOn || cooksContent || ShaderWatch.CanWatch(ShaderWatch.DefaultFolder);
        if (fromSource && host.Script is null && Assembly.GetEntryAssembly()?.GetName().Name is { } program)
        {
            reloads.WatchCode(Path.Combine(AppContext.BaseDirectory, program + ".dll"));
        }

        HideIfAsked(host.DrawSteps.Interface.Reloads, Environment.GetEnvironmentVariable("SUPER_RELOAD_LINE"));

        return reloads;
    }

    /// <summary>
    /// Hides the line when whoever started the game asks for that, as a tool with its own log of builds may. The
    /// toggle key still shows it.
    /// </summary>
    /// <param name="status">The game's line.</param>
    /// <param name="value">The value of SUPER_RELOAD_LINE, or null when it isn't set.</param>
    internal static void HideIfAsked(ReloadStatus status, string? value)
    {
        if (value == "off")
        {
            status.Shown = false;
        }
    }

    /// <summary>How saved code gets into the game.</summary>
    /// <param name="watchIteration">The value of <see cref="RestartSeed.WatchIterationVariable"/>, or null without <c>dotnet watch</c>.</param>
    /// <param name="hotReload">Whether the runtime takes updates.</param>
    internal static CodeReloads CodeGetsIn(string? watchIteration, bool hotReload)
    {
        if (watchIteration is not null)
        {
            return CodeReloads.DotnetWatch;
        }

        return hotReload ? CodeReloads.Ide : CodeReloads.Never;
    }

    /// <summary>Whether <c>dotnet watch</c> started the game again, after an edit it couldn't apply.</summary>
    internal static bool WasRestarted(string? watchIteration) => watchIteration is not (null or "1");

    /// <summary>
    /// Swaps in the shaders that were saved and compiled since the last call, and tells the status what else changed.
    /// Call it between frames. Returns whether the picture may look different.
    /// </summary>
    public bool Poll()
    {
        bool swapped = SwapSavedShaders();
        status.ContentBroken = content.Failing;
        if (content.GoodReloads != _contentReloads)
        {
            _contentReloads = content.GoodReloads;
            status.Updated(ReloadPart.Content);
        }

        return swapped;
    }

    public void Dispose()
    {
        _code?.Dispose();
        shaders?.Dispose();
    }

    private void WatchCode(string program)
    {
        string? iteration = Environment.GetEnvironmentVariable(RestartSeed.WatchIterationVariable);
        status.Watch(CodeGetsIn(iteration, HotReload.IsOn), WasRestarted(iteration));
        _code = new SourceWatch(status.Saves, () => ProgramSources.Read(program), log);
    }

    /// <summary>
    /// A shader that needs something the running game didn't set up, such as a new texture, can fail here; the game
    /// then keeps the old one.
    /// </summary>
    private bool SwapSavedShaders()
    {
        if (shaders is null)
        {
            return false;
        }

        // Read before what changed, since a shader is handed out first and stops failing after.
        var notCompiled = shaders.Results.Failing;
        var changed = shaders.TakeChanged();
        if (changed.Count > 0)
        {
            Swap(changed);
        }

        // The status goes by the list itself, so it gets a new one only when something in it changed.
        if (changed.Count > 0 || !ReferenceEquals(notCompiled, _notCompiled))
        {
            _notCompiled = notCompiled;
            status.BrokenShaders = [.. notCompiled.Union(_refused)];
        }

        status.ShadersNeedRestart = shaders.Results.NeedsRestart;
        return changed.Count > 0;
    }

    private void Swap(IReadOnlySet<string> changed)
    {
        try
        {
            swap(changed);
            _refused.ExceptWith(changed);
            status.Updated(ReloadPart.Shaders);
        }
        catch (Exception e) when (e is not GpuLostException)
        {
            _refused.UnionWith(changed);
            log($"Could not swap in {string.Join(", ", changed.Order())}, so the game keeps the old one: {e.Message}");
        }
    }
}
