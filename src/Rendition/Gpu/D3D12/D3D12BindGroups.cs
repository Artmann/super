using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// A bind group: its runs in the two heaps shaders see, which a draw sets as tables, the buffers it holds by binding,
/// which a draw moves to be read, or written when the pipeline's shaders write them, and the views it holds as storage
/// images by binding, which move to be written from where their textures rest.
/// </summary>
internal sealed record D3D12BindGroup(
    (int Start, int Count) Resources, (int Start, int Count, string Key) Samplers, (int Binding, int Buffer)[] Buffers,
    (GpuDescriptorHandle Resources, GpuDescriptorHandle Samplers) Tables)
{
    public (int Binding, int View)[] Images { get; init; } = [];
}

/// <summary>
/// Fills bind groups by binding name. Every slot of a group's run starts as a view of nothing, so one a group leaves
/// out reads zeros; a name the pipeline's shaders don't declare is left out, as the web backend leaves it, since the
/// renderer binds one set of names to shaders that each read some of them.
/// </summary>
internal sealed unsafe class D3D12BindGroups(D3D12Heaps heaps, D3D12Resources resources, D3D12GroupLayouts layouts)
{
    private readonly IdTable<D3D12BindGroup> _groups = new();

    public D3D12BindGroup this[BindGroupId group] => _groups[group.Value];

    /// <inheritdoc cref="GpuDevice.CreateBindGroup(PipelineId, int, ReadOnlySpan{Bind})"/>
    public BindGroupId Create(D3D12Pipeline pipeline, int group, ReadOnlySpan<Bind> binds)
    {
        if (group < 0 || group >= pipeline.Groups.Length || !pipeline.Owned[group])
        {
            throw new ArgumentOutOfRangeException(nameof(group), $"Group {group} of '{pipeline.Name}' is not one the GPU layer laid out.");
        }

        var layout = pipeline.Groups[group];
        var found = new List<(Bind Bind, D3D12Slot Slot)>();
        foreach (var bind in binds)
        {
            if (GroupRules.TryFind(pipeline.Name, pipeline.Shaders.Select(shader => shader.Layout), bind.Name, group, out var binding)
                && binding.Count > 0)
            {
                found.Add((bind, layout.SlotOf(binding.Binding)));
            }
        }

        return Fill(layout, found, pipeline.Name, (binding => pipeline.ReadsArray(group, binding), binding => pipeline.Writes(group, binding)));
    }

    /// <inheritdoc cref="GpuDevice.CreateBindGroup(GroupLayoutId, ReadOnlySpan{Bind})"/>
    public BindGroupId Create(GroupLayoutId id, ReadOnlySpan<Bind> binds)
    {
        var layout = layouts[id];
        var found = new List<(Bind Bind, D3D12Slot Slot)>();
        foreach (var bind in binds)
        {
            var entry = GroupRules.EntryNamed(layout.Entries!, bind.Name);
            if (entry.Count > 0)
            {
                found.Add((bind, layout.SlotOf(entry.Binding)));
            }
        }

        return Fill(layout, found, "the group layout", (_ => false, _ => false));
    }

    /// <inheritdoc cref="GpuDevice.Destroy(BindGroupId)"/>
    public void Destroy(BindGroupId id)
    {
        var group = _groups[id.Value];
        _groups.Remove(id.Value);
        heaps.FreeResources(group.Resources.Start, group.Resources.Count);
        heaps.Samplers.Free(group.Samplers.Key, group.Samplers.Count);
    }

    // A run of the layout's views, each a view of nothing until a bind fills it, and its samplers' shared run. Errors name
    // maker. A binding readsArray picks out gets a plain 2D view's array descriptor, which its shader's declaration matches.
    // A group made from a shared layout has no pipeline to say which bindings are written, so it passes none and its
    // buffers are not checked for being bound both ways: a draw that then writes one binding and reads the other still can.
    private BindGroupId Fill(D3D12GroupLayout layout, List<(Bind Bind, D3D12Slot Slot)> found, string maker,
        (Func<int, bool> ReadsArray, Func<int, bool> Writes) pipeline)
    {
        // Checked before anything is taken, so a bad bind leaves nothing behind.
        foreach (var (bind, slot) in found)
        {
            _ = Buffered(slot.Kind) ? GroupRules.BufferOf(bind, maker).Value : slot.Kind == ResourceKind.Sampler ? 0 : GroupRules.ViewOf(bind, maker).Value;
        }

        RefuseAliases(found, pipeline.Writes);

        int start = heaps.TakeResources(layout.Resources);
        WriteNulls(layout, start);
        var samplers = new SamplerDesc?[layout.Samplers];
        var ids = new int[layout.Samplers];
        var buffers = new List<(int, int)>();
        var images = new List<(int, int)>();
        foreach (var (bind, slot) in found)
        {
            if (slot.Sampler >= 0 && bind.Sampler.Value != 0)
            {
                samplers[slot.Sampler] = resources.Samplers[bind.Sampler];
                ids[slot.Sampler] = bind.Sampler.Value;
            }

            if (slot.Resource >= 0)
            {
                Write(start, bind, slot, (buffers, images), pipeline.ReadsArray(slot.Binding));
            }
        }

        string key = string.Join(',', ids);
        int sampled = heaps.Samplers.Take(samplers, key);
        var tables = (start < 0 ? default : heaps.GpuResourceAt(start), sampled < 0 ? default : heaps.Samplers.GpuAt(sampled));
        var group = new D3D12BindGroup((start, layout.Resources), (sampled, layout.Samplers, key), [.. buffers], tables) { Images = [.. images] };
        return new BindGroupId(_groups.Add(group));
    }

    // Direct3D 12 holds a buffer in one state at a time, so a group that binds one to read and to write is refused here, once,
    // and not found as a draw moves its buffers. A buffer the CPU writes never changes state, so it is left out.
    private void RefuseAliases(List<(Bind Bind, D3D12Slot Slot)> found, Func<int, bool> writes)
    {
        for (int i = 0; i < found.Count; i++)
        {
            var (first, firstSlot) = found[i];
            if (!Buffered(firstSlot.Kind) || resources.Buffers.Table[first.BufferId.Value].Fixed)
            {
                continue;
            }

            for (int j = i + 1; j < found.Count; j++)
            {
                var (second, secondSlot) = found[j];
                if (Buffered(secondSlot.Kind))
                {
                    D3D12BufferAliases.Check(
                        (first.Name, first.BufferId.Value, firstSlot.Stored && writes(firstSlot.Binding)),
                        (second.Name, second.BufferId.Value, secondSlot.Stored && writes(secondSlot.Binding)));
                }
            }
        }
    }

    // Every view of the layout's run as a view of nothing, read and, for storage, written, until a bind fills it.
    private void WriteNulls(D3D12GroupLayout layout, int start)
    {
        foreach (var slot in layout.Slots.Where(slot => slot.Resource >= 0))
        {
            for (int i = 0; i < slot.Count; i++)
            {
                heaps.Slots.WriteNull(start + slot.Resource + i, slot.Kind, written: false);
                if (slot.Stored)
                {
                    heaps.Slots.WriteNull(start + slot.Resource + slot.Count + i, slot.Kind, written: true);
                }
            }
        }
    }

    // The bound buffer's or view's views into slot's place in the run, noting a buffer in buffers by its binding, and in
    // images a view a draw moves: a storage image, or a sampled view of a texture that rests to be written.
    private void Write(int start, Bind bind, D3D12Slot slot, (List<(int, int)> Buffers, List<(int, int)> Images) held, bool array)
    {
        if (Buffered(slot.Kind))
        {
            int buffer = bind.BufferId.Value;
            WriteBuffer(start, slot, resources.Buffers.Table[buffer]);
            held.Buffers.Add((slot.Binding, buffer));
            return;
        }

        WriteImage(start, slot, resources.ViewTable[bind.View.Value], array);
        if (slot.Kind == ResourceKind.StorageImage || Sampled(slot.Kind) && RestsWritable(bind.View))
        {
            held.Images.Add((slot.Binding, bind.View.Value));
        }
    }

    private void WriteBuffer(int start, D3D12Slot slot, D3D12Buffer buffer)
    {
        long size = buffer.Description.Size;
        if (slot.Kind == ResourceKind.UniformBuffer)
        {
            heaps.Slots.WriteConstants(start + slot.Resource, buffer.Resource, size);
            return;
        }

        heaps.Slots.WriteRaw(start + slot.Resource, buffer.Resource, size, written: false);
        if (buffer.Description.Usage.HasFlag(BufferUsage.Storage) && !buffer.Fixed)
        {
            heaps.Slots.WriteRaw(start + slot.Resource + slot.Count, buffer.Resource, size, written: true);
        }
    }

    private void WriteImage(int start, D3D12Slot slot, D3D12View view, bool array)
    {
        var shader = array && view.ArrayShader.Ptr != 0 ? view.ArrayShader : view.Shader;
        if (shader.Ptr != 0)
        {
            heaps.Slots.Copy(start + slot.Resource, shader);
        }

        if (slot.Stored && view.Storage.Ptr != 0)
        {
            heaps.Slots.Copy(start + slot.Resource + slot.Count, view.Storage);
        }
    }

    private static bool Buffered(ResourceKind kind) => kind is ResourceKind.UniformBuffer or ResourceKind.StorageBuffer;

    private static bool Sampled(ResourceKind kind) => kind is ResourceKind.SampledImage or ResourceKind.ImageWithSampler;

    // Whether the view's texture rests where compute writes it, which shaders can't sample it from, as Vulkan's General
    // layout lets them; a draw or dispatch that samples it moves it to be read and back.
    private bool RestsWritable(ViewId view)
    {
        int texture = resources.ViewTable[view.Value].Texture;
        return texture != 0 && resources.Textures.Table[texture].Rest == ResourceStates.UnorderedAccess;
    }
}

/// <summary>The rule for one buffer bound at two bindings of a group, apart from the GPU so it needs none to be tested.</summary>
internal static class D3D12BufferAliases
{
    /// <summary>
    /// Throws <see cref="ArgumentException"/> when both bindings hold one buffer and exactly one is written. A buffer is
    /// read through a shader resource view, which isn't valid in the state it is written in, and it can't be in both.
    /// </summary>
    public static void Check((string Name, int Buffer, bool Written) first, (string Name, int Buffer, bool Written) second)
    {
        if (first.Buffer != second.Buffer || first.Written == second.Written)
        {
            return;
        }

        var (read, write) = first.Written ? (second, first) : (first, second);
        throw new ArgumentException(
            $"Direct3D 12 can't bind one buffer to read as '{read.Name}' and to write as '{write.Name}'; declare both without readonly, or use two buffers.");
    }
}
