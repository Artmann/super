using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestCollectionOrderer("Rendition.Gpu.Tests." + nameof(Rendition.Gpu.Tests.DebugLayerLast), "Rendition.Gpu.Tests")]

namespace Rendition.Gpu.Tests;

/// <summary>
/// Tests that turn Direct3D 12's debug layer on. Windows can't turn it off again for the process, and once it's on, a
/// Vulkan swapchain made later can lose its device on present, so these run after every other GPU test. Their Vulkan
/// renderer is made before any of them runs, when there is one, so their Direct3D 12 cases also run on a machine with no
/// Vulkan GPU, such as a CI runner, on WARP.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DebugLayerCollection : ICollectionFixture<VulkanIfAny>
{
    public const string Name = "GPU, Direct3D 12 debug layer";
}

/// <summary>
/// The shared Vulkan renderer, made at once so it comes before Direct3D 12's debug layer, or why it couldn't be made,
/// which a test that asks for it then fails with. A test of Direct3D 12 alone never asks.
/// </summary>
public sealed class VulkanIfAny : IDisposable
{
    private readonly GpuFixture? _fixture;
    private readonly Exception? _error;

    public VulkanIfAny()
    {
        try
        {
            _fixture = new GpuFixture();
        }
        catch (Exception e)
        {
            _error = e;
        }
    }

    /// <summary>The Vulkan renderer, or throws saying why there is none.</summary>
    public GpuFixture Fixture => _fixture ?? throw new InvalidOperationException($"There's no Vulkan renderer: {_error!.Message}", _error);

    public void Dispose() => _fixture?.Dispose();
}

/// <summary>
/// Tests of Direct3D 12 alone that turn its debug layer on. They make no Vulkan renderer, so they run on a machine with
/// no Vulkan GPU, such as a CI runner, on WARP. They run last of all, after <see cref="DebugLayerCollection"/> has made its
/// Vulkan renderer.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Direct3D12DebugLayerCollection
{
    public const string Name = "Direct3D 12 debug layer, no Vulkan";
}

/// <summary>
/// Tests of Direct3D 12 alone, without its debug layer. They make no Vulkan renderer, so they run on a machine with no
/// Vulkan GPU, such as a CI runner, on WARP. A window is the process's, so they run one at a time, as the GPU tests do.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Direct3D12Collection
{
    public const string Name = "Direct3D 12, no Vulkan";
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
