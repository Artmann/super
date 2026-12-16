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

/// <summary>xunit's own order for the test collections, with <see cref="DebugLayerCollection"/> moved to the end.</summary>
public sealed class DebugLayerLast : ITestCollectionOrderer
{
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        new DefaultTestCollectionOrderer().OrderTestCollections(testCollections)
            .OrderBy(collection => collection.DisplayName == DebugLayerCollection.Name);
}
