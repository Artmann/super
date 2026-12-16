namespace Rendition.Gpu.D3D12;

/// <summary>
/// One binding of a group as Direct3D 12 lays it out: where its views start in the group's run of buffer and image
/// views, and its samplers in the run of samplers, or -1 for none. A storage buffer or image has its views twice, read
/// and written, from <see cref="Resource"/> and from <see cref="Resource"/> plus <see cref="Count"/>, so one group fits a
/// pipeline that reads it and one that writes it; each pipeline's table points at the half its shaders use.
/// </summary>
internal readonly record struct D3D12Slot(int Binding, ResourceKind Kind, int Count, int Resource, int Sampler)
{
    public bool Stored => Kind is ResourceKind.StorageBuffer or ResourceKind.StorageImage;
}

/// <summary>
/// A group's layout: its slots by binding and how big its two runs are. One made with
/// <see cref="GpuDevice.CreateGroupLayout"/> keeps its <see cref="Entries"/>, which bind groups fill by name; one a
/// pipeline laid out from its shaders has none.
/// </summary>
internal sealed record D3D12GroupLayout(D3D12Slot[] Slots, int Resources, int Samplers, GroupEntry[]? Entries)
{
    /// <summary>
    /// The layout of <paramref name="bindings"/>, by binding number; an array without a size is left out, as it reads a
    /// run of its own (see <see cref="D3D12Heaps"/>). Acceleration structures throw, as Direct3D 12 traces no rays here.
    /// </summary>
    public static D3D12GroupLayout Of(IEnumerable<(int Binding, ResourceKind Kind, int Count)> bindings, GroupEntry[]? entries)
    {
        var slots = new List<D3D12Slot>();
        int resources = 0;
        int samplers = 0;
        foreach (var (binding, kind, count) in bindings.Where(binding => binding.Count > 0).OrderBy(binding => binding.Binding))
        {
            if (kind == ResourceKind.Structure)
            {
                throw new NotSupportedException("Direct3D 12 can't bind acceleration structures; ray tracing runs on Vulkan only.");
            }

            int resource = kind == ResourceKind.Sampler ? -1 : resources;
            int sampler = kind is ResourceKind.Sampler or ResourceKind.ImageWithSampler ? samplers : -1;
            var slot = new D3D12Slot(binding, kind, count, resource, sampler);
            resources += resource < 0 ? 0 : slot.Stored ? count * 2 : count;
            samplers += sampler < 0 ? 0 : count;
            slots.Add(slot);
        }

        return new D3D12GroupLayout([.. slots], resources, samplers, entries);
    }

    /// <summary>The slot of <paramref name="binding"/>, which the layout must have.</summary>
    public D3D12Slot SlotOf(int binding) => Slots.First(slot => slot.Binding == binding);
}

/// <summary>The group layouts pipelines share, by id.</summary>
internal sealed class D3D12GroupLayouts
{
    private readonly IdTable<D3D12GroupLayout> _layouts = new();

    public D3D12GroupLayout this[GroupLayoutId layout] => _layouts[layout.Value];

    /// <inheritdoc cref="GpuDevice.CreateGroupLayout"/>
    public GroupLayoutId Create(ReadOnlySpan<GroupEntry> entries)
    {
        var made = entries.ToArray();
        var layout = D3D12GroupLayout.Of(made.Select(entry => (entry.Binding, entry.Kind, entry.Count)), made);
        return new GroupLayoutId(_layouts.Add(layout));
    }

    /// <inheritdoc cref="GpuDevice.Destroy(GroupLayoutId)"/>
    public void Destroy(GroupLayoutId layout) => _layouts.Remove(layout.Value);
}
