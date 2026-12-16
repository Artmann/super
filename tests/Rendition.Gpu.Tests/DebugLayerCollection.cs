using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestCollectionOrderer("Rendition.Gpu.Tests." + nameof(Rendition.Gpu.Tests.DebugLayerLast), "Rendition.Gpu.Tests")]

namespace Rendition.Gpu.Tests;

/// <summary>
/// Tests that turn Direct3D 12's debug layer on. Windows can't turn it off again for the process, and once it's on, a
/// Vulkan swapchain made later can lose its device on present, so these run after every other GPU test.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DebugLayerCollection : ICollectionFixture<GpuFixture>
{
    public const string Name = "GPU, Direct3D 12 debug layer";
}

/// <summary>
/// Tests of Direct3D 12 alone that turn its debug layer on. They make no Vulkan renderer, so they run on a machine with
/// no Vulkan GPU, such as a CI runner, on WARP. They run last of all, after <see cref="DebugLayerCollection"/> has made its
/// Vulkan renderer.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Direct3D12DebugLayerCollection : ICollectionFixture<GlfwKept>
{
    public const string Name = "Direct3D 12 debug layer, no Vulkan";
}

/// <summary>
/// Tests of Direct3D 12 alone, without its debug layer. They make no Vulkan renderer, so they run on a machine with no
/// Vulkan GPU, such as a CI runner, on WARP. A window is the process's, so they run one at a time, as the GPU tests do.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Direct3D12Collection : ICollectionFixture<GlfwKept>
{
    public const string Name = "Direct3D 12, no Vulkan";
}

/// <summary>
/// A hidden window kept open for a whole collection, as <see cref="GpuFixture"/>'s is, so GLFW stays up between tests.
/// Each test's own window would otherwise end GLFW with it, and starting it again for the next test crashed the process.
/// </summary>
public sealed class GlfwKept : IDisposable
{
    private readonly GlfwSurface _window = new(1);

    public void Dispose()
    {
        _window.Dispose();
    }
}

/// <summary>
/// xunit's own order for the test collections, with <see cref="DebugLayerCollection"/> moved to the end, and
/// <see cref="Direct3D12DebugLayerCollection"/> after it.
/// </summary>
public sealed class DebugLayerLast : ITestCollectionOrderer
{
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        new DefaultTestCollectionOrderer().OrderTestCollections(testCollections)
            .OrderBy(collection => collection.DisplayName switch
            {
                DebugLayerCollection.Name => 1,
                Direct3D12DebugLayerCollection.Name => 2,
                _ => 0,
            });
}
