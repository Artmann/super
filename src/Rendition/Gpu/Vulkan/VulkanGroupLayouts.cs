using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// A set layout made with <see cref="GpuDevice.CreateGroupLayout"/>, with the entries bind groups fill by name, or one
/// adopted from outside the layer, which has no entries and stays its maker's to destroy. One that samples many images
/// can be updated after binding, and its bind groups come from pools that allow that.
/// </summary>
internal sealed record VulkanGroupLayout(DescriptorSetLayout Layout, GroupEntry[]? Entries, bool UpdateAfterBind);

/// <summary>The group layouts pipelines share, by id, and the check that a shader finds what it needs in one.</summary>
internal sealed unsafe class VulkanGroupLayouts(VulkanContext context) : IDisposable
{
    // With the frame set's five, the lighting pass samples 24 textures, more than MoltenVK allows in ordinary sets,
    // so a layout of more than this many sampled images is made to be updated after binding, which lifts the limit;
    // see Descriptors.CreateSetLayout.
    private const int ManyImages = 16;

    private readonly IdTable<VulkanGroupLayout> _layouts = new();
    private readonly Dictionary<ulong, GroupLayoutId> _byHandle = [];

    public VulkanGroupLayout this[GroupLayoutId layout] => _layouts[layout.Value];

    /// <inheritdoc cref="GpuDevice.CreateGroupLayout"/>
    public GroupLayoutId Create(ReadOnlySpan<GroupEntry> entries)
    {
        var bindings = new DescriptorSetLayoutBinding[entries.Length];
        int images = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            bindings[i] = new DescriptorSetLayoutBinding((uint)entry.Binding, VulkanBindGroups.TypeOf(entry.Kind), (uint)entry.Count, StagesOf(entry.Visibility));
            if (entry.Kind is ResourceKind.SampledImage or ResourceKind.ImageWithSampler)
            {
                images += entry.Count;
            }
        }

        // Only image bindings may be updated after binding.
        bool afterBind = images > ManyImages && images == bindings.Sum(binding => (int)binding.DescriptorCount);
        var layout = new VulkanGroupLayout(context.CreateSetLayout(bindings, afterBind), entries.ToArray(), afterBind);
        var id = new GroupLayoutId(_layouts.Add(layout));
        _byHandle[layout.Layout.Handle] = id;
        return id;
    }

    /// <summary>
    /// A set layout made outside the layer, for pipelines that bind a set made outside it too. Adopting the same one again
    /// gives the same id, and adopting one the layer made gives its own id, which stays checked. Nothing checks that the
    /// shaders find what they need in one made outside.
    /// </summary>
    public GroupLayoutId Adopt(DescriptorSetLayout layout)
    {
        if (!_byHandle.TryGetValue(layout.Handle, out var id))
        {
            id = new GroupLayoutId(_layouts.Add(new VulkanGroupLayout(layout, null, false)));
            _byHandle[layout.Handle] = id;
        }

        return id;
    }

    /// <summary>
    /// <paramref name="layout"/>'s set layout, for group <paramref name="group"/> of a pipeline running
    /// <paramref name="shaders"/>, once every binding they declare in that group is in it, of the same kind and at least
    /// as many. Otherwise it throws, naming the shader, the binding and the group. Which stages see an entry isn't
    /// checked: a shader declares every binding its includes do, used or not, and Vulkan's validation already reports
    /// one it uses from a stage that can't see it.
    /// </summary>
    public DescriptorSetLayout Lend(GroupLayoutId layout, VulkanShader[] shaders, int group)
    {
        var made = this[layout];
        foreach (var shader in made.Entries is null ? [] : shaders)
        {
            foreach (var (name, binding) in shader.Layout.Bindings.Where(named => named.Binding.Group == group))
            {
                var entry = made.Entries!.FirstOrDefault(entry => entry.Binding == binding.Binding);
                string? lack = Lack(entry, binding);
                if (lack is not null)
                {
                    throw new ArgumentException(
                        $"Shader '{shader.Name}' needs '{name}' at binding {binding.Binding} of group {group}, which the group layout {lack}.");
                }
            }
        }

        return made.Layout;
    }

    // What the entry lacks for the binding, or null when it has all of it. A missing entry has no name.
    private static string? Lack(GroupEntry entry, ShaderBinding binding)
    {
        if (entry.Name is null)
        {
            return "lacks";
        }

        if (entry.Kind != binding.Kind)
        {
            return $"holds as {entry.Kind}, not {binding.Kind}";
        }

        return entry.Count < binding.Count ? $"holds {entry.Count} of, not {binding.Count}" : null;
    }

    public static ShaderStageFlags StagesOf(ShaderStages stages)
    {
        var flags = ShaderStageFlags.None;
        flags |= stages.HasFlag(ShaderStages.Vertex) ? ShaderStageFlags.VertexBit : ShaderStageFlags.None;
        flags |= stages.HasFlag(ShaderStages.Fragment) ? ShaderStageFlags.FragmentBit : ShaderStageFlags.None;
        flags |= stages.HasFlag(ShaderStages.Compute) ? ShaderStageFlags.ComputeBit : ShaderStageFlags.None;
        return flags;
    }

    /// <inheritdoc cref="GpuDevice.Destroy(GroupLayoutId)"/>
    public void Destroy(GroupLayoutId layout)
    {
        var made = this[layout];
        _layouts.Remove(layout.Value);
        _byHandle.Remove(made.Layout.Handle);
        if (made.Entries is null)
        {
            return;
        }

        context.Api.DestroyDescriptorSetLayout(context.Device, made.Layout, null);
    }

    public void Dispose()
    {
        foreach (var made in _layouts.Items.Where(made => made.Entries is not null))
        {
            context.Api.DestroyDescriptorSetLayout(context.Device, made.Layout, null);
        }
    }
}
