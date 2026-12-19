namespace Rendition;

/// <summary>Which GPU library the renderer draws with on the desktop. The browser always draws with WebGPU.</summary>
public enum GpuBackend
{
    /// <summary>Vulkan, with Direct3D 12 as the fallback on Windows. The default.</summary>
    Auto,

    /// <summary>Vulkan only, on every desktop.</summary>
    Vulkan,

    /// <summary>Direct3D 12 only. Windows has it and nothing else does.</summary>
    Direct3D12,

    /// <summary>
    /// The browser's WebGPU. Only <see cref="GpuInfo.Backend"/> reports it: the desktop can't be asked to draw with it.
    /// </summary>
    WebGpu,
}

/// <summary>The names <c>--gpu</c> and the graphics profile give each <see cref="GpuBackend"/>.</summary>
public static class GpuBackends
{
    /// <summary>The three names, as an error lists them.</summary>
    public const string Choices = "auto, vulkan or d3d12";

    /// <summary>The backend <paramref name="text"/> names: <c>auto</c>, <c>vulkan</c> or <c>d3d12</c>.</summary>
    /// <exception cref="ArgumentException">For any other text, with a message that lists the three.</exception>
    public static GpuBackend Parse(string text) =>
        TryParse(text, out var backend)
            ? backend
            : throw new ArgumentException($"--gpu takes {Choices}, not \"{text}\".");

    /// <summary>Reads the backend <paramref name="text"/> names, as <see cref="Parse"/> does, without throwing.</summary>
    public static bool TryParse(string? text, out GpuBackend backend)
    {
        (bool known, backend) = text switch
        {
            "auto" => (true, GpuBackend.Auto),
            "vulkan" => (true, GpuBackend.Vulkan),
            "d3d12" => (true, GpuBackend.Direct3D12),
            _ => (false, GpuBackend.Auto),
        };
        return known;
    }

    /// <summary>
    /// The backends the renderer tries on this machine, in order, when <paramref name="asked"/> is asked for. A window
    /// made before the renderer reads it to know whether GLFW needs Vulkan. Give it the same
    /// <paramref name="history"/> as <see cref="RendererOptions.History"/>, so both see the same order.
    /// </summary>
    public static IReadOnlyList<GpuBackend> Order(GpuBackend asked, BackendHistory? history = null) =>
        GpuChoice.Order(asked, OperatingSystem.IsWindows(), history?.Record, history?.Driver);

    /// <summary>The name a sentence or the stats panel gives the backend, such as <c>Direct3D 12</c>.</summary>
    public static string Title(GpuBackend backend) => backend switch
    {
        GpuBackend.Vulkan => "Vulkan",
        GpuBackend.Direct3D12 => "Direct3D 12",
        GpuBackend.WebGpu => "WebGPU",
        _ => Name(backend),
    };

    /// <summary>The name <see cref="Parse"/> reads back: <c>auto</c>, <c>vulkan</c> or <c>d3d12</c>.</summary>
    public static string Name(GpuBackend backend) => backend switch
    {
        GpuBackend.Auto => "auto",
        GpuBackend.Vulkan => "vulkan",
        GpuBackend.Direct3D12 => "d3d12",
        GpuBackend.WebGpu => "webgpu",
        _ => throw new ArgumentOutOfRangeException(nameof(backend), backend, $"A GPU backend can be {Choices}."),
    };
}
