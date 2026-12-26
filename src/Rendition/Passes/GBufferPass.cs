using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>Writes surface properties for every visible pixel. No lighting happens here.</summary>
internal sealed class GBufferPass : IDisposable
{
    private readonly ResourceTable _resources;
    private readonly SceneList _list;
    private readonly GpuDevice _gpu;
    internal static readonly GpuFormat[] ColorFormats =
    [
        GBuffer.BaseColorFormat, GBuffer.NormalFormat, GBuffer.EmissiveFormat, GBuffer.MotionFormat,
        GBuffer.BakedFormat, GBuffer.MaskFormat, GBuffer.ReflectionSourceFormat,
    ];

    // gbuffer.frag, the standard surface shader.
    private readonly ShaderId _standard;
    private readonly (ShaderId Plain, ShaderId Channels) _vertex;

    // The pipelines that fill their triangles, and the ones that draw only their edges, for the wireframe debug view,
    // which are made the first time a frame asks for them. Only the camera's own G-buffer is ever drawn with those:
    // _camera is whichever it uses this frame, and everything else that draws through this pass stays filled.
    private readonly SurfacePipelines _filled;
    private SurfacePipelines? _lines;
    private SurfacePipelines _camera;

    // The lightmap pages, at group 2 where there is no bindless table: there the pages are layers of two arrays, not
    // slots of the table, which the loaded bake shows through ResourceTable.Baked. Made again when that changes. Unmade on
    // Vulkan, whose pipelines have no group 2.
    private (BindGroupId Group, int Version) _lightmapPages;

    public GBufferPass(GpuDevice device, GroupLayoutId frame, ResourceTable resources)
    {
        _resources = resources;
        _gpu = device;
        _list = new SceneList(device, frame, resources);
        _standard = _gpu.CreateShader("gbuffer.frag");
        _vertex = (_gpu.CreateShader("gbuffer.vert"), _gpu.CreateShader("gbuffer_channels.vert"));
        _camera = _filled = new SurfacePipelines(_list, _vertex);

        // The first entry is the standard shader, which materials use by default.
        AddShader(null);
    }

    public int ShaderCount => _filled.Count;

    /// <summary>
    /// Draws from here on with the surface shaders built with <paramref name="kept"/> of their parts. With
    /// <paramref name="lines"/>, <see cref="Record"/> draws the edges of the triangles, on a device that can
    /// (<see cref="GpuInfo.NoWireframeReason"/>), while <see cref="RecordBegun"/> still fills them, so the overhead
    /// capture a game's compute reads is the same whatever the camera shows. Call once a frame, before anything is
    /// recorded, with <see cref="SurfaceCuts.Kept"/>.
    /// </summary>
    public void Use(SurfaceParts kept, bool lines = false)
    {
        _filled.Use(kept);
        _camera = _filled;
        if (lines)
        {
            _camera = _lines ??= MakeLines();
            _camera.Use(kept);
        }
    }

    // Every surface shader so far, again, as lines.
    private SurfacePipelines MakeLines()
    {
        var made = new SurfacePipelines(_list, _vertex, lines: true);
        foreach (var shader in _filled.Shaders)
        {
            made.Add(shader);
        }

        return made;
    }

    /// <summary>The frame's grass, whose blades are drawn after the solid things and before the decals, or none.</summary>
    public GrassStage? Grass { get; set; }

    /// <summary>
    /// Adds a surface shader. No code means the standard one. The name is the compiled file the code came from, such
    /// as <c>terrain.frag</c>, for live shader reload to read again. <paramref name="vertex"/> moves the vertices.
    /// </summary>
    public SurfaceShaderHandle AddShader(byte[]? code, string? name = null, SurfaceVertexCode? vertex = null)
    {
        var fragment = code is null ? _standard : _gpu.CreateShader(code, ShaderStages.Fragment, name);
        bool channels = code is not null && SceneDraws.ReadsChannels(ShaderLayout.FromSpirv(code).HighestInput);
        var moving = default(ShaderId);
        if (vertex is not null)
        {
            moving = _gpu.CreateShader(channels ? vertex.Channels : vertex.Plain, ShaderStages.Vertex,
                SurfaceVertexNames.For(name, channels ? SurfaceVertexNames.Channels : SurfaceVertexNames.Plain));
        }

        var shader = new SurfaceShader(fragment, channels, moving);
        _filled.Add(shader);
        _lines?.Add(shader);
        return new SurfaceShaderHandle(_filled.Count - 1) { ReadsChannels = channels, MovesVertices = vertex is not null };
    }

    /// <summary>
    /// Draws the solid things into <paramref name="targets"/>. Given the camera as <paramref name="depthFirst"/>,
    /// draws whose triangles are large in its view have their depth drawn first; see <see cref="DepthFirst"/>.
    /// <paramref name="pass"/> is <see cref="ScenePass.Opaque"/> for all of them, <see cref="ScenePass.OpaqueTakingDecals"/>
    /// for those the decals then lay on, or <see cref="ScenePass.OpaqueAfterDecals"/> for the rest, drawn over what the
    /// first round and the decals left in the targets, so where they stand in front of a decal they cover it.
    /// </summary>
    public void Record(
        CommandList list, GBuffer targets, BindGroupId frameSet, in SceneGeometry scene, ScenePass pass = ScenePass.Opaque,
        DetailView? depthFirst = null)
    {
        var drawnFirst = _camera.Current.DepthFirst;
        if (depthFirst is { } view)
        {
            drawnFirst.Aim(view, (float)targets.Extent.Width * targets.Extent.Height);
        }

        GBufferTargets.Begin(list, targets, clear: pass != ScenePass.OpaqueAfterDecals);
        RecordWith(_camera.Current, list, frameSet, scene, new SceneDrawOptions(pass) { DepthFirst = depthFirst is null ? null : drawnFirst });
        if (pass != ScenePass.OpaqueAfterDecals)
        {
            Grass?.RecordBlades(list, frameSet, targets);
        }
    }

    /// <summary>
    /// Draws the solid things into the pass the caller has begun over targets in the G-buffer's formats, with the frame
    /// group and the baked pages, and ends it. <paramref name="frameSet"/> is a frame group whose uniforms hold that
    /// pass's camera. The triangles are filled, even while the camera's are drawn as lines.
    /// </summary>
    public void RecordBegun(CommandList list, BindGroupId frameSet, in SceneGeometry scene, in SceneDrawOptions options) =>
        RecordWith(_filled.Current, list, frameSet, scene, options);

    private void RecordWith(SurfaceSet set, CommandList list, BindGroupId frameSet, in SceneGeometry scene, in SceneDrawOptions options)
    {
        var into = _list.Begin(list);
        into.Commands.SetBindGroup(0, frameSet);
        if (_resources.Baked is { } baked)
        {
            if (baked.Outdated(ref _lightmapPages))
            {
                _lightmapPages.Group = _gpu.CreateBindGroup(default(GroupLayoutId), baked.Pages());
            }

            into.Commands.SetBindGroup(2, _lightmapPages.Group);
        }

        SceneDraws.Record(into, new ScenePipelines(set.Shaded, _resources) { Solids = set.Solids }, scene, options);
        into.Commands.EndPass();
    }

    public void Dispose()
    {
        if (_lightmapPages.Group.Value != 0)
        {
            _gpu.Destroy(_lightmapPages.Group);
        }

        _list.Dispose();
    }
}
