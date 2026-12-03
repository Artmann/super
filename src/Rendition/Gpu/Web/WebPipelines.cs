using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace Rendition.Gpu.Web;

/// <summary>A web shader: its name, the bindings its split SPIR-V declares and the stage it runs in.</summary>
internal sealed record WebShader(string Name, ShaderLayout Layout, ShaderStages Stage);

/// <summary>
/// A web pipeline: the shaders it runs, the groups they read, one bit a group, and whether they read constants from
/// <see cref="ShaderLayout.WebConstantsGroup"/>, which the page fills itself and so isn't among the groups.
/// </summary>
internal sealed record WebPipeline(string Name, ShaderLayout[] Stages, int Groups, bool Constants);

/// <summary>
/// The shaders, pipelines and bind groups of the browser's GPU layer. A bind group is kept as the binds it was made
/// with, and becomes a WebGPU group for a pipeline the first time it is set for one, as <see cref="WebWords"/> asks.
/// See "Bind groups on the web" in docs/design/gpu-layer.md.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class WebPipelines(Func<int> nextId, WebBindings bindings)
{
    private readonly Dictionary<int, WebShader> _shaders = [];
    private readonly Dictionary<int, WebPipeline> _pipelines = [];
    private readonly Dictionary<int, Bind[]> _bindGroups = [];
    // Keyed by MadeKey, one long rather than a tuple: an AOT build looks a tuple key up through slow shared generic code.
    private readonly Dictionary<long, int> _made = [];

    public ShaderId CreateShader(string name)
    {
        var stage = Path.GetExtension(name) switch
        {
            ".vert" => ShaderStages.Vertex,
            ".frag" => ShaderStages.Fragment,
            ".comp" => ShaderStages.Compute,
            _ => throw new ArgumentException($"'{name}' is not a .vert, .frag or .comp shader.", nameof(name)),
        };
        string folder = Path.Combine(AppContext.BaseDirectory, "shaders", "web");
        var layout = ShaderLayout.FromSpirv(File.ReadAllBytes(Path.Combine(folder, name + ".layout.spv")));
        string code = File.ReadAllText(Path.Combine(folder, name + ".wgsl"));
        int id = nextId();
        WebCalls.CreateShader(id, name, code);
        _shaders[id] = new WebShader(name, layout, stage);
        return new ShaderId(id);
    }

    /// <summary>A fragment shader from code, which on the web is the web shader compiled from the same file, found by its name.</summary>
    public ShaderId CreateShader(ShaderStages stage, string? name)
    {
        if (stage != ShaderStages.Fragment)
        {
            throw new ArgumentException($"'{name ?? "Shader code"}' is a {stage} shader, and only fragment shaders can be made from code.", nameof(stage));
        }

        return name is not null
            ? CreateShader(name)
            : throw new ArgumentException("On the web a shader made from code needs the name of its compiled file, to find its WGSL.", nameof(name));
    }

    public PipelineId CreateRender(in RenderPipelineDescription description)
    {
        if (description.Views > 1)
        {
            throw new NotSupportedException("WebGPU has no multiview, so a pipeline draws one layer at a time.");
        }

        var vertex = Shader(description.VertexShader);
        WebShader[] stages = description.FragmentShader.Value == 0 ? [vertex] : [vertex, Shader(description.FragmentShader)];
        int id = nextId();
        WebCalls.CreateRenderPipeline(id, RenderJson(description));
        _pipelines[id] = Pipeline(stages);
        return new PipelineId(id);
    }

    public PipelineId CreateCompute(in ComputePipelineDescription description)
    {
        var shader = Shader(description.Shader);
        int id = nextId();
        WebCalls.CreateComputePipeline(id, description.Shader.Value);
        _pipelines[id] = Pipeline([shader]);
        return new PipelineId(id);
    }

    /// <summary>Keeps the binds of a bind group, for the pipelines it is set for to turn into their own groups.</summary>
    public BindGroupId Keep(ReadOnlySpan<Bind> binds)
    {
        int id = nextId();
        _bindGroups[id] = binds.ToArray();
        return new BindGroupId(id);
    }

    /// <summary>The groups <paramref name="pipeline"/> reads, one bit a group.</summary>
    public int GroupsOf(int pipeline) => Find(_pipelines, pipeline, "pipeline").Groups;

    /// <summary>The WebGPU group bind group <paramref name="bindGroup"/> is at <paramref name="group"/> of <paramref name="pipeline"/>, made the first time it is asked for.</summary>
    public int Resolve(int pipeline, int group, int bindGroup)
    {
        long key = MadeKey(pipeline, group, bindGroup);
        if (_made.TryGetValue(key, out int made))
        {
            return made;
        }

        var shaders = Find(_pipelines, pipeline, "pipeline");
        var entries = bindings.Resolve(shaders.Name, shaders.Stages, group, Find(_bindGroups, bindGroup, "bind group"));
        var words = new int[entries.Length * 3];
        for (int i = 0; i < entries.Length; i++)
        {
            (words[i * 3], words[i * 3 + 1], words[i * 3 + 2]) = (entries[i].Binding, (int)entries[i].Kind, entries[i].Id);
        }

        int id = nextId();
        WebCalls.CreateBindGroup(id, pipeline, group, words);
        _made[key] = id;
        return id;
    }

    public void Destroy(PipelineId pipeline)
    {
        Forget(key => (int)(key >> 32) == pipeline.Value);
        _pipelines.Remove(pipeline.Value);
        WebCalls.DestroyPipeline(pipeline.Value);
    }

    public void Destroy(BindGroupId bindGroup)
    {
        Forget(key => (int)(key >> 3 & BindGroupMask) == bindGroup.Value);
        _bindGroups.Remove(bindGroup.Value);
    }

    private const int Groups = 8;
    private const long BindGroupMask = (1L << 29) - 1;

    // The pipeline in the top 32 bits, then the bind group in 29 and the group in 3. Ids count up from 1, so a bind group
    // id wouldn't reach 2^29 until half a billion things had been made.
    private static long MadeKey(int pipeline, int group, int bindGroup)
    {
        if ((uint)group >= Groups || bindGroup > BindGroupMask)
        {
            throw new ArgumentOutOfRangeException(nameof(bindGroup), $"Group {group} of bind group {bindGroup} doesn't fit a key.");
        }

        return (long)pipeline << 32 | (long)bindGroup << 3 | (long)group;
    }

    private void Forget(Func<long, bool> which)
    {
        foreach (var key in _made.Keys.Where(which).ToList())
        {
            WebCalls.DestroyBindGroup(_made[key]);
            _made.Remove(key);
        }
    }

    private WebShader Shader(ShaderId shader) => Find(_shaders, shader.Value, "shader");

    private static T Find<T>(Dictionary<int, T> table, int id, string what) =>
        table.TryGetValue(id, out var found) ? found : throw new ArgumentException($"There is no {what} {id}.");

    // The groups the stages read, leaving out the constants' group when that is what it holds.
    private static WebPipeline Pipeline(WebShader[] stages)
    {
        int groups = 0;
        bool constants = false;
        foreach (var stage in stages)
        {
            foreach (var (_, binding) in stage.Layout.Bindings)
            {
                bool isConstants = binding is { Group: ShaderLayout.WebConstantsGroup, Binding: 0, Kind: ResourceKind.UniformBuffer };
                constants |= isConstants;
                groups |= isConstants ? 0 : 1 << binding.Group;
            }
        }

        if (constants)
        {
            groups &= ~(1 << ShaderLayout.WebConstantsGroup);
        }

        return new WebPipeline(stages[^1].Name, [.. stages.Select(stage => stage.Layout)], groups, constants);
    }

    // The render pipeline as the page's createRenderPipeline reads it.
    private static string RenderJson(in RenderPipelineDescription description)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteNumber("vertex", description.VertexShader.Value);
            json.WriteNumber("fragment", description.FragmentShader.Value);
            WriteTargets(json, description.Targets);
            WriteBuffers(json, description.Vertices);
            if (description.Depth is { } depth)
            {
                json.WriteStartObject("depth");
                json.WriteString("format", WebFormats.Name(depth.Format));
                json.WriteString("compare", WebFormats.Name(depth.Compare));
                json.WriteBoolean("write", depth.Write);
                json.WriteEndObject();
            }

            json.WriteString("cull", WebFormats.Name(description.Cull));
            json.WriteStartArray("overrides");
            foreach (uint value in description.Overrides)
            {
                json.WriteNumberValue(value);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteTargets(Utf8JsonWriter json, ReadOnlySpan<ColorTargetState> targets)
    {
        json.WriteStartArray("targets");
        foreach (var target in targets)
        {
            json.WriteStartObject();
            json.WriteString("format", WebFormats.Name(target.Format));
            json.WriteNumber("writeMask", (int)target.Writes);
            if (target.Blend is { } blend)
            {
                json.WriteStartArray("blend");
                json.WriteStringValue(WebFormats.Name(blend.SourceColor));
                json.WriteStringValue(WebFormats.Name(blend.TargetColor));
                json.WriteStringValue(WebFormats.Name(blend.SourceAlpha));
                json.WriteStringValue(WebFormats.Name(blend.TargetAlpha));
                json.WriteEndArray();
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void WriteBuffers(Utf8JsonWriter json, ReadOnlySpan<VertexLayout> layouts)
    {
        json.WriteStartArray("buffers");
        foreach (var layout in layouts)
        {
            json.WriteStartObject();
            json.WriteNumber("stride", layout.Stride);
            json.WriteBoolean("instance", layout.PerInstance);
            json.WriteStartArray("attributes");
            foreach (var attribute in layout.Attributes)
            {
                json.WriteStartObject();
                json.WriteNumber("location", attribute.Location);
                json.WriteString("format", WebFormats.Name(attribute.Format));
                json.WriteNumber("offset", attribute.Offset);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }
}
