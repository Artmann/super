using Rendition;

namespace Super.Tests;

public class GraphicsProfileBackendTests
{
    [Fact]
    public void A_saved_backend_is_written_by_its_flag_name_and_read_back()
    {
        string folder = Directory.CreateTempSubdirectory("super-backend-").FullName;
        try
        {
            string path = Path.Combine(folder, "graphics.json");
            new Graphics { Screen = { Backend = GpuBackend.Direct3D12 } }.Save(path);

            Assert.Contains("\"Backend\": \"d3d12\"", File.ReadAllText(path));
            Assert.Equal(GpuBackend.Direct3D12, Graphics.Load(path).Screen.Backend);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_profile_without_a_backend_leaves_it_to_auto()
    {
        var read = Graphics.FromJson("""{ "Screen": { "Vsync": true } }""");

        Assert.Equal(GpuBackend.Auto, read.Screen.Backend);
    }

    [Fact]
    public void A_graphics_preset_keeps_the_games_backend()
    {
        var graphics = new Graphics { Screen = { Backend = GpuBackend.Vulkan } };

        Game.ApplyGraphicsArguments(graphics, GameArguments.Parse(["--graphics", "low"]), gpu: null);

        Assert.Equal(GpuBackend.Vulkan, graphics.Screen.Backend);
    }

    [Fact]
    public void Applying_a_preset_from_code_keeps_the_players_backend()
    {
        var graphics = new Graphics { Screen = { Backend = GpuBackend.Direct3D12 } };

        graphics.Apply(Graphics.For(GraphicsQuality.Low));

        Assert.Equal(GpuBackend.Direct3D12, graphics.Screen.Backend);
    }

    [Fact]
    public void A_graphics_profile_file_that_names_a_backend_picks_it()
    {
        string folder = Directory.CreateTempSubdirectory("super-backend-").FullName;
        try
        {
            string path = Path.Combine(folder, "mine.json");
            File.WriteAllText(path, """{ "Extends": "Low", "Screen": { "Backend": "d3d12" } }""");
            var graphics = new Graphics { Screen = { Backend = GpuBackend.Vulkan } };

            Game.ApplyGraphicsArguments(graphics, GameArguments.Parse(["--graphics", path]), gpu: null);

            Assert.Equal(GpuBackend.Direct3D12, graphics.Screen.Backend);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void An_unknown_backend_names_the_file_and_the_three_choices()
    {
        var error = Assert.Throws<InvalidDataException>(() => Graphics.FromJson("""{ "Screen": { "Backend": "metal" } }""", "graphics.json"));

        Assert.StartsWith("graphics.json isn't a graphics profile: Backend can be auto, vulkan or d3d12, not \"metal\".", error.Message);
    }
}
