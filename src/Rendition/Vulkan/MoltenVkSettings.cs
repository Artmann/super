using Silk.NET.Core.Native;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// MoltenVK's own settings, which the instance gives it through VK_EXT_layer_settings. One is changed: queue
/// submissions are asynchronous, so MoltenVK turns a frame's commands into Metal on a thread of its own rather than on
/// the game's. That was a third of the game thread's busy time in Hamlet. A player who sets the setting's environment
/// variable keeps their own. On other systems, or where the driver doesn't list the extension, nothing is added.
/// </summary>
internal static unsafe class MoltenVkSettings
{
    private const string Extension = "VK_EXT_layer_settings";
    private const string SynchronousSubmits = "MVK_CONFIG_SYNCHRONOUS_QUEUE_SUBMITS";

    /// <summary>
    /// Adds the extension to <paramref name="extensions"/> on a Mac whose driver lists it, unless the environment
    /// already sets what it would, and returns whether it did. Then the instance is made with <see cref="CreateInstance"/>.
    /// </summary>
    public static bool AddInstanceExtension(Vk api, List<string> extensions)
    {
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable(SynchronousSubmits) is not null || !Listed(api))
        {
            return false;
        }

        extensions.Add(Extension);
        return true;
    }

    /// <summary>Makes the instance, with MoltenVK's settings in front of the chain when <paramref name="settings"/> is set.</summary>
    public static Result CreateInstance(Vk api, InstanceCreateInfo createInfo, bool settings, out Instance instance)
    {
        if (!settings)
        {
            return api.CreateInstance(&createInfo, null, out instance);
        }

        uint off = Vk.False;
        fixed (byte* layer = "MoltenVK"u8, name = "MVK_CONFIG_SYNCHRONOUS_QUEUE_SUBMITS"u8)
        {
            var setting = new LayerSettingEXT
            {
                PLayerName = layer,
                PSettingName = name,
                Type = LayerSettingTypeEXT.Bool32Ext,
                ValueCount = 1,
                PValues = &off,
            };
            var chain = new LayerSettingsCreateInfoEXT
            {
                SType = StructureType.LayerSettingsCreateInfoExt,
                PNext = createInfo.PNext,
                SettingCount = 1,
                PSettings = &setting,
            };
            createInfo.PNext = &chain;
            return api.CreateInstance(&createInfo, null, out instance);
        }
    }

    private static bool Listed(Vk api)
    {
        uint count = 0;
        api.EnumerateInstanceExtensionProperties((byte*)null, &count, null).Check();
        var properties = new ExtensionProperties[count];
        fixed (ExtensionProperties* first = properties)
        {
            api.EnumerateInstanceExtensionProperties((byte*)null, &count, first).Check();
            for (int i = 0; i < count; i++)
            {
                if (SilkMarshal.PtrToString((nint)first[i].ExtensionName) == Extension)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
