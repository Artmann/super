using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The debug layer's messages while validation is on: each warning, error and corruption is written to the console and
/// counted, as Vulkan's validation messages are. The layer calls back on the thread that made the mistake, as it happens.
/// </summary>
internal sealed unsafe class D3D12Validation : IDisposable
{
    private readonly ComPtr<ID3D12InfoQueue1> _queue;
    private readonly uint _cookie;
    private GCHandle _self;
    private int _errors;

    private D3D12Validation(ComPtr<ID3D12InfoQueue1> queue)
    {
        _queue = queue;
        _self = GCHandle.Alloc(this);
        var callback = new PfnMessageFunc((delegate* unmanaged[Cdecl]<MessageCategory, MessageSeverity, MessageID, byte*, void*, void>)&OnMessage);
        uint cookie = 0;
        D3D12Errors.Check(queue.RegisterMessageCallback(callback, MessageCallbackFlags.FlagNone, (void*)GCHandle.ToIntPtr(_self), &cookie),
            "listen to the debug layer");
        _cookie = cookie;
    }

    /// <summary>How many messages the debug layer has raised.</summary>
    public int Errors => _errors;

    /// <summary>
    /// Listens to <paramref name="device"/>'s debug layer, or returns null, saying so, when Windows is too old to call
    /// back: <c>ID3D12InfoQueue1</c> came with Windows 11.
    /// </summary>
    public static D3D12Validation? Listen(ComPtr<ID3D12Device> device)
    {
        if (device.QueryInterface(out ComPtr<ID3D12InfoQueue1> queue) < 0)
        {
            Console.Error.WriteLine("[d3d12] note: this Windows can't call back with the debug layer's messages, so none are counted.");
            return null;
        }

        return new D3D12Validation(queue);
    }

    public void Dispose()
    {
        _queue.UnregisterMessageCallback(_cookie);
        _queue.Dispose();
        _self.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMessage(MessageCategory category, MessageSeverity severity, MessageID id, byte* description, void* context)
    {
        // Targets are cleared to whatever colour a pass asks for, so one made with no clear value, or another, is expected.
        if (severity > MessageSeverity.Warning
            || id is MessageID.ClearrendertargetviewMismatchingclearvalue or MessageID.CleardepthstencilviewMismatchingclearvalue)
        {
            return;
        }

        var self = (D3D12Validation)GCHandle.FromIntPtr((nint)context).Target!;
        Interlocked.Increment(ref self._errors);
        Console.Error.WriteLine($"[d3d12] {severity}: {Marshal.PtrToStringUTF8((nint)description)}");
    }
}
