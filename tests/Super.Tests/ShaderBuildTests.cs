namespace Super.Tests;

// What the shader build leaves in the output: on Windows, every desktop shader also comes as DXIL for Direct3D 12.
public sealed class ShaderBuildTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "shaders");

    [Fact]
    public void Every_desktop_shader_has_dxil_except_the_vulkan_only_ones()
    {
        // Direct3D 12 shaders are built on Windows only, where the Vulkan SDK has dxc.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string[] shaders = Directory.GetFiles(Folder, "*.spv")
            .Select(Path.GetFileName)
            .Where(file => !file!.EndsWith(".layout.spv", StringComparison.Ordinal))
            .Select(file => file![..^".spv".Length])
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Contains("tonemap.frag", shaders);
        Assert.Contains("bake_trace.comp", shaders);

        var missing = new List<string>();
        var unsigned = new List<string>();
        var unexpected = new List<string>();
        foreach (string shader in shaders)
        {
            string dxil = Path.Combine(Folder, shader + ".dxil");
            if (IsVulkanOnly(shader))
            {
                if (File.Exists(dxil))
                {
                    unexpected.Add(shader);
                }
            }
            else if (!File.Exists(dxil))
            {
                missing.Add(shader);
            }
            else if (!IsSigned(File.ReadAllBytes(dxil)))
            {
                unsigned.Add(shader);
            }
        }

        Assert.Empty(missing);
        Assert.Empty(unsigned);
        Assert.Empty(unexpected);
    }

    // The ray tracing and baking shaders, which need Vulkan's ray queries, and the probe capture vertex shader, which
    // needs multiview. Rendition.csproj lists them as VulkanOnlyShader.
    private static bool IsVulkanOnly(string shader) =>
        shader.StartsWith("bake_", StringComparison.Ordinal)
        || shader is "probe_trace.comp" or "trace_debug.comp" or "probe_capture.vert";

    // A DXIL container starts with "DXBC" and then a 16-byte digest, which the validator writes when it signs the
    // shader. An unsigned one has zeros there, and Direct3D 12 refuses it outside developer mode.
    private static bool IsSigned(byte[] code) =>
        code.Length >= 20
        && code.AsSpan(0, 4).SequenceEqual("DXBC"u8)
        && code.AsSpan(4, 16).ContainsAnyExcept((byte)0);
}
