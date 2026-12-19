using Microsoft.Extensions.Time.Testing;
using Rendition;
using Rendition.Gpu;

namespace Super.Tests;

public sealed class BackendRecordTests : IDisposable
{
    private static readonly GpuDriver Driver = new("NVIDIA GeForce RTX 4070", "32.0.15.6094");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "super-backend-record-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void A_start_mark_left_behind_sends_auto_to_direct3d12()
    {
        // The first run starts on Vulkan and then crashes, so nothing clears its mark.
        var first = GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(), backend => backend, _ => { });
        Assert.Equal(GpuBackend.Vulkan, first.Backend);

        var lines = new List<string>();
        var next = GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(), backend => backend, lines.Add);

        Assert.Equal(GpuBackend.Direct3D12, next.Backend);
        Assert.Equal(
            "Vulkan failed on this GPU last time (it stopped before it had drawn for 5 seconds), so this run draws with Direct3D 12.",
            Assert.Single(lines));
    }

    [Fact]
    public void A_newer_driver_tries_vulkan_again()
    {
        new BackendRecord(Driver.Name, "31.0.15.5000", BackendState.Failed, "its device was lost").Write(_folder);
        var history = Opened();
        var lines = new List<string>();

        var start = GpuStarter.Start(GpuBackend.Auto, isWindows: true, history, backend => backend, lines.Add);

        Assert.Equal(GpuBackend.Vulkan, start.Backend);
        Assert.Empty(lines);
        // Trying Vulkan again marks the start, in place of the old driver's record.
        Assert.Equal(new BackendRecord(Driver.Name, Driver.Version, BackendState.Starting, "it stopped before it had drawn for 5 seconds"),
            BackendRecord.Read(_folder));
    }

    [Theory]
    [InlineData(GpuBackend.Vulkan)]
    [InlineData(GpuBackend.Direct3D12)]
    public void An_explicit_backend_ignores_the_record(GpuBackend asked)
    {
        var record = new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost");
        record.Write(_folder);
        var lines = new List<string>();

        var start = GpuStarter.Start(asked, isWindows: true, Opened(), backend => backend, lines.Add);

        Assert.Equal(asked, start.Backend);
        Assert.Empty(lines);
        Assert.Equal(record, BackendRecord.Read(_folder));
    }

    [Fact]
    public void The_mark_is_cleared_after_five_seconds_of_frames()
    {
        var history = Opened();
        history.MarkStarting(GpuBackend.Vulkan);
        var time = new FakeTimeProvider();
        var watch = new BackendWatch(time, history);

        watch.Presented();
        time.Advance(TimeSpan.FromSeconds(4.9));
        watch.Presented();
        Assert.Equal(BackendState.Starting, BackendRecord.Read(_folder)?.State);

        time.Advance(TimeSpan.FromSeconds(0.1));
        watch.Presented();
        Assert.Null(BackendRecord.Read(_folder));
        Assert.False(File.Exists(Path.Combine(_folder, BackendRecord.FileName)));
    }

    [Fact]
    public void The_watch_leaves_a_failure_in_place()
    {
        var history = Opened();
        history.MarkStarting(GpuBackend.Vulkan);
        Assert.True(history.Failed(GpuLostException.Reason));
        var failed = BackendRecord.Read(_folder);
        Assert.Equal(BackendState.Failed, failed?.State);
        var time = new FakeTimeProvider();
        var watch = new BackendWatch(time, history);

        watch.Presented();
        time.Advance(TimeSpan.FromSeconds(10));
        watch.Presented();

        Assert.Equal(failed, BackendRecord.Read(_folder));
    }

    [Fact]
    public void Closing_the_game_early_clears_the_mark()
    {
        var history = Opened();
        history.MarkStarting(GpuBackend.Vulkan);
        var watch = new BackendWatch(new FakeTimeProvider(), history);

        watch.Presented();
        watch.Closed();

        Assert.Null(BackendRecord.Read(_folder));
    }

    [Fact]
    public void Direct3D12_that_draws_for_five_seconds_keeps_the_record_of_vulkan_failing()
    {
        var failed = new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost");
        failed.Write(_folder);
        var history = Opened();
        var time = new FakeTimeProvider();
        var watch = new BackendWatch(time, history);

        var start = GpuStarter.Start(GpuBackend.Auto, isWindows: true, history, backend => backend, _ => { });
        Assert.Equal(GpuBackend.Direct3D12, start.Backend);
        Assert.Equal(failed with { State = BackendState.Direct3D12Starting }, BackendRecord.Read(_folder));

        watch.Presented();
        time.Advance(TimeSpan.FromSeconds(5));
        watch.Presented();

        Assert.Equal(failed, BackendRecord.Read(_folder));
    }

    [Fact]
    public void Direct3D12_that_crashes_too_sends_the_next_start_back_to_vulkan()
    {
        var failed = new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost");
        failed.Write(_folder);
        // Direct3D 12 starts, then crashes, so nothing puts the record back.
        GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(), backend => backend, _ => { });

        AssertNextStartTriesVulkanAgain();
        Assert.Equal(new BackendRecord(Driver.Name, Driver.Version, BackendState.Starting, "it stopped before it had drawn for 5 seconds"),
            BackendRecord.Read(_folder));
    }

    [Fact]
    public void Direct3D12_put_first_that_cant_start_hands_over_to_vulkan()
    {
        var failed = new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost");
        failed.Write(_folder);
        var lines = new List<string>();

        var start = GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(),
            backend => backend == GpuBackend.Direct3D12 ? throw new GpuStartException("tonemap.frag.dxil is missing.") : backend, lines.Add);

        Assert.Equal(GpuBackend.Vulkan, start.Backend);
        Assert.Equal(
            [
                "Vulkan failed on this GPU last time (its device was lost), so this run draws with Direct3D 12.",
                "Direct3D 12 couldn't start (tonemap.frag.dxil is missing), so this run draws with Vulkan.",
            ],
            lines);
        Assert.Equal(new BackendRecord(Driver.Name, Driver.Version, BackendState.Starting, "it stopped before it had drawn for 5 seconds"),
            BackendRecord.Read(_folder));
    }

    [Fact]
    public void A_remembered_direct3d12_start_that_throws_sends_the_next_start_back_to_vulkan()
    {
        var failed = new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost");
        failed.Write(_folder);

        var error = Assert.Throws<InvalidOperationException>(() => GpuStarter.Start<GpuBackend>(GpuBackend.Auto, isWindows: true,
            Opened(), _ => throw new InvalidOperationException("The swapchain's format isn't there."), _ => { }));

        Assert.Equal("The swapchain's format isn't there.", error.Message);
        Assert.Equal(failed with { State = BackendState.Direct3D12Starting }, BackendRecord.Read(_folder));
        AssertNextStartTriesVulkanAgain();
    }

    [Fact]
    public void A_game_kept_on_vulkan_starts_on_vulkan_and_stays_there()
    {
        // Vulkan failed, so Direct3D 12 starts, draws for a while, then can't make a material graph's shader.
        new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost").Write(_folder);
        var history = Opened();
        Assert.Equal(GpuBackend.Direct3D12, GpuStarter.Start(GpuBackend.Auto, isWindows: true, history, backend => backend, _ => { }).Backend);
        history.Settled();
        history.KeepOnVulkan("Direct3D 12 can't run the surface shaders it makes while it plays");
        // The crash that follows leaves nothing to clear, and a clean close puts nothing back either.
        history.Settled();
        var kept = new BackendRecord(Driver.Name, Driver.Version, BackendState.VulkanOnly,
            "Direct3D 12 can't run the surface shaders it makes while it plays");
        Assert.Equal(kept, BackendRecord.Read(_folder));

        var lines = new List<string>();
        var next = Opened();
        var start = GpuStarter.Start(GpuBackend.Auto, isWindows: true, next, backend => backend, lines.Add);

        Assert.Equal(GpuBackend.Vulkan, start.Backend);
        Assert.Empty(lines);
        Assert.False(next.Marked);
        // Vulkan losing its device, or crashing, doesn't send it to Direct3D 12 again.
        Assert.False(next.Failed(GpuLostException.Reason));
        Assert.Equal(kept, BackendRecord.Read(_folder));
        Assert.Equal(GpuBackend.Vulkan, GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(), backend => backend, _ => { }).Backend);
    }

    [Fact]
    public void A_game_kept_on_vulkan_keeps_its_record_on_a_new_driver_where_vulkan_cant_start()
    {
        new BackendRecord(Driver.Name, "31.0.15.5000", BackendState.VulkanOnly, "it makes shaders while it plays").Write(_folder);

        var start = GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(),
            backend => backend == GpuBackend.Vulkan ? throw new GpuStartException("No Vulkan driver.") : backend, _ => { });

        // Vulkan can't start at all here, so Direct3D 12 is all there is, but the record stays for the next start.
        Assert.Equal(GpuBackend.Direct3D12, start.Backend);
        Assert.Equal(BackendState.VulkanOnly, BackendRecord.Read(_folder)?.State);
    }

    [Fact]
    public void A_vulkan_start_that_throws_takes_its_mark_away()
    {
        var error = Assert.Throws<NotSupportedException>(() => GpuStarter.Start<GpuBackend>(GpuBackend.Auto, isWindows: true, Opened(),
            _ => throw new NotSupportedException("The validation layer isn't installed."), _ => { }));

        Assert.Equal("The validation layer isn't installed.", error.Message);
        Assert.Null(BackendRecord.Read(_folder));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("""{ "GpuName": "NVIDIA GeForce RTX 4070", "DriverVersion": "32.0.15.6094", "State": "Lost", "Reason": "x" }""")]
    public void A_broken_record_file_is_ignored(string json)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, BackendRecord.FileName), json);

        Assert.Null(BackendRecord.Read(_folder));
        Assert.Equal([GpuBackend.Vulkan, GpuBackend.Direct3D12],
            GpuChoice.Order(GpuBackend.Auto, isWindows: true, BackendRecord.Read(_folder), Driver));
    }

    [Fact]
    public void A_missing_or_empty_record_file_is_no_record()
    {
        Assert.Null(BackendRecord.Read(_folder));
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, BackendRecord.FileName), "");
        Assert.Null(BackendRecord.Read(_folder));
    }

    [Fact]
    public void A_lost_device_records_the_failure()
    {
        var history = Opened();
        GpuStarter.Start(GpuBackend.Auto, isWindows: true, history, backend => backend, _ => { });

        Assert.True(history.Failed(GpuLostException.Reason));

        Assert.Equal(new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost"), BackendRecord.Read(_folder));
        var lines = new List<string>();
        GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(), backend => backend, lines.Add);
        Assert.Equal("Vulkan failed on this GPU last time (its device was lost), so this run draws with Direct3D 12.", Assert.Single(lines));
    }

    [Fact]
    public void A_run_that_wrote_no_mark_records_no_failure()
    {
        var history = Opened();

        Assert.False(history.Failed(GpuLostException.Reason));
        Assert.Null(BackendRecord.Read(_folder));
    }

    [Fact]
    public void A_vulkan_that_cant_start_takes_its_mark_away()
    {
        var start = GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(),
            backend => backend == GpuBackend.Vulkan ? throw new DllNotFoundException("vulkan-1.dll") : backend, _ => { });

        Assert.Equal(GpuBackend.Direct3D12, start.Backend);
        Assert.Null(BackendRecord.Read(_folder));
    }

    [Fact]
    public void Auto_off_windows_neither_reads_nor_marks()
    {
        var record = new BackendRecord(Driver.Name, Driver.Version, BackendState.Failed, "its device was lost");
        record.Write(_folder);
        var lines = new List<string>();

        var start = GpuStarter.Start(GpuBackend.Auto, isWindows: false, Opened(), backend => backend, lines.Add);

        Assert.Equal(GpuBackend.Vulkan, start.Backend);
        Assert.Empty(lines);
        Assert.Equal(record, BackendRecord.Read(_folder));
    }

    // The record as a new start reads it, on a machine with Driver.
    private BackendHistory Opened() => new(_folder, Driver, BackendRecord.Read(_folder));

    /// <summary>Starts again and checks the left-behind Direct3D 12 mark sends it to Vulkan, with the line saying so.</summary>
    private void AssertNextStartTriesVulkanAgain()
    {
        var lines = new List<string>();
        var next = GpuStarter.Start(GpuBackend.Auto, isWindows: true, Opened(), backend => backend, lines.Add);

        Assert.Equal(GpuBackend.Vulkan, next.Backend);
        Assert.Equal(
            "Direct3D 12 stopped before it had drawn for 5 seconds last time, after Vulkan had failed on this GPU, so this run tries Vulkan again.",
            Assert.Single(lines));
    }
}
