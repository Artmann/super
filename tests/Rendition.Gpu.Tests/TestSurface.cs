using System.Collections.Concurrent;
using Silk.NET.GLFW;

namespace Rendition.Gpu.Tests;

/// <summary>
/// What the GPU tests' renderer draws to. A hidden GLFW window, made the way the game's window is, or on a Mac a
/// surface with no window at all: macOS only lets the main thread make windows, and xunit makes fixtures on a pool
/// thread, where GLFW would wait forever.
/// </summary>
internal interface ITestSurface : IDisposable
{
    int Width { get; }
    int Height { get; }
    RendererSurface Surface { get; }

    static ITestSurface Create(int size) => OperatingSystem.IsMacOS() ? new HeadlessSurface(size) : new GlfwSurface(size);
}

/// <summary>A hidden GLFW window.</summary>
internal sealed unsafe class GlfwSurface : ITestSurface
{
    private readonly WindowHandle* _window;

    public GlfwSurface(int size)
    {
        nint window = 0;
        int width = 0;
        int height = 0;
        GlfwThread.Run(glfw =>
        {
            glfw.WindowHint(WindowHintClientApi.ClientApi, ClientApi.NoApi);
            glfw.WindowHint(WindowHintBool.Visible, false);
            var made = glfw.CreateWindow(size, size, "Rendition GPU tests", null, null);
            if (made is null)
            {
                throw new InvalidOperationException("Could not create a window.");
            }

            glfw.GetFramebufferSize(made, out width, out height);
            window = (nint)made;
        });
        _window = (WindowHandle*)window;
        Width = width;
        Height = height;
        Surface = RendererSurface.Window(window);
    }

    public int Width { get; }
    public int Height { get; }
    public RendererSurface Surface { get; }

    public void Dispose() => GlfwThread.Run(glfw => glfw.DestroyWindow(_window));
}

/// <summary>
/// The thread that makes and destroys every test window, for as long as the process runs. Windows destroys a window
/// when the thread that made it ends, and xunit makes fixtures on a pool thread, which .NET ends once it has had
/// nothing to do for a while, such as during a long test that waits for another program.
/// </summary>
internal static class GlfwThread
{
    // GLFW is process-wide and starts once, with the first window, and stays up until the process ends. Ending it with
    // a collection's last window and starting it again for the next collection failed, or crashed the test process.
    private static readonly Lazy<Glfw> Started = new(Start);
    private static readonly BlockingCollection<Action> Work = StartThread();

    /// <summary>Runs something on the thread and waits for it. What it throws is thrown here.</summary>
    public static void Run(Action<Glfw> action)
    {
        var done = new TaskCompletionSource();
        Work.Add(() =>
        {
            try
            {
                action(Started.Value);
                done.SetResult();
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        done.Task.GetAwaiter().GetResult();
    }

    private static BlockingCollection<Action> StartThread()
    {
        var work = new BlockingCollection<Action>();
        var thread = new Thread(() =>
        {
            while (true)
            {
                // Windows sends a window messages through the thread that made it, and whoever sends one can wait for
                // the answer, so they are answered while there is nothing else to do.
                if (work.TryTake(out var next, millisecondsTimeout: 10))
                {
                    next();
                }
                else if (Started.IsValueCreated)
                {
                    Started.Value.PollEvents();
                }
            }
        })
        {
            IsBackground = true,
            Name = "GLFW test windows",
        };
        thread.Start();
        return work;
    }

    private static Glfw Start()
    {
        var glfw = Glfw.GetApi();
        glfw.Context.TryGetProcAddress("glfwInitVulkanLoader", out nint initVulkanLoader);
        VulkanLibrary.ShareWithGlfw(initVulkanLoader);
        if (!glfw.Init())
        {
            throw new InvalidOperationException("Could not initialize GLFW.");
        }

        return glfw;
    }
}

/// <summary>
/// A surface no window shows, from VK_EXT_headless_surface. Its swapchain takes the size the renderer asks for, and
/// presenting shows nothing, which suits tests that read their frames back.
/// </summary>
internal sealed class HeadlessSurface(int size) : ITestSurface
{
    public int Width => size;
    public int Height => size;
    public RendererSurface Surface => RendererSurface.Headless;

    public void Dispose()
    {
    }
}
