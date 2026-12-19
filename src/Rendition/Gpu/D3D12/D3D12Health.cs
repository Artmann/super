using Silk.NET.Core.Native;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// How the Direct3D 12 device is doing: the debug layer's messages, when validation is on, and the GPU's own memory as
/// DXGI reports it, with the budget Windows gives the game.
/// </summary>
internal sealed unsafe class D3D12Health(D3D12Validation? validation, ComPtr<IDXGIAdapter3> adapter, long size) : GpuHealth, IDisposable
{
    public override int ValidationErrors => validation?.Errors ?? 0;

    /// <summary>Whether the debug layer's messages are listened to.</summary>
    public bool Validating => validation is not null;

    public override GpuMemoryBudget Memory
    {
        get
        {
            QueryVideoMemoryInfo info = default;
            if (adapter.Handle is null || adapter.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local, &info) < 0)
            {
                return default;
            }

            return new GpuMemoryBudget((long)info.CurrentUsage, (long)info.Budget, size);
        }
    }

    public void Dispose()
    {
        validation?.Dispose();
        adapter.Dispose();
    }
}
