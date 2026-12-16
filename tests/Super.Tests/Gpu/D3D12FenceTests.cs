namespace Super.Tests.GpuLayer;

/// <summary>
/// Keeps Direct3D inside its backend, so the rest of the renderer speaks the GPU layer as it does for Vulkan and the web.
/// </summary>
public class D3D12FenceTests
{
    private static readonly string[] DirectNames = ["Silk.NET.Direct3D12", "Silk.NET.DXGI"];

    // The backend's folder, and the starter, which hands it the window it draws into.
    private static readonly string[] DirectOnly = ["Gpu/D3D12/", "GpuStarter.cs"];

    [Fact]
    public void Only_the_backend_and_the_starter_name_Direct3D()
    {
        var unlisted = RenditionSources.Files()
            .Where(file => !RenditionSources.IsListed(DirectOnly, file))
            .Where(file => DirectNames.Any(name => RenditionSources.Text(file).Contains(name, StringComparison.Ordinal)))
            .ToList();

        Assert.True(unlisted.Count == 0,
            $"These files name Silk.NET.Direct3D12 or Silk.NET.DXGI outside Gpu/D3D12: {string.Join(", ", unlisted)}. " +
            "Use the GPU layer instead.");
    }
}
