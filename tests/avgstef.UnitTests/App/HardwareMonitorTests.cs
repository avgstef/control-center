using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.SystemInfo;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.SystemInfo;

namespace avgstef.UnitTests.App;

public class HardwareMonitorTests
{
    [Fact]
    public void Shows_inventory_rows_from_real_readings()
    {
        var harness = new ShellHarness();
        var vm = harness.CreateHardwareMonitor();

        vm.OnNavigatedTo();

        Assert.False(vm.IsLoading);
        Assert.Null(vm.ErrorMessage);
        Assert.Contains(vm.ProcessorRows, r => r.Label == "Cores / threads" && r.Value == "8 / 16");
        var gpu = Assert.Single(vm.Graphics);
        Assert.Equal("Test GPU 4090", gpu.Title);
        Assert.Contains(gpu.Rows, r => r.Value == "24.0 GB" || r.Value == "24,0 GB");
        var disk = Assert.Single(vm.Disks);
        Assert.Equal("Healthy", disk.Badge);
        Assert.Contains(disk.Rows, r => r.Value == "Solid-state (SSD)");
        Assert.Contains(vm.SystemRows, r => r.Label == "Last boot" && r.Value == "Not reported");
        Assert.StartsWith("1 module", vm.MemorySummary, StringComparison.Ordinal);
    }

    [Fact]
    public void Collection_failure_is_shown_not_hidden()
    {
        var harness = new ShellHarness();
        harness.InventoryProvider.Failure = new InvalidOperationException("WMI service is stopped");
        var vm = harness.CreateHardwareMonitor();

        vm.OnNavigatedTo();

        Assert.Contains("WMI service is stopped", vm.ErrorMessage, StringComparison.Ordinal);
        Assert.Empty(vm.Graphics);
    }

    [Fact]
    public async Task Inventory_is_collected_once_until_refreshed()
    {
        var provider = new FakeInventoryProvider();
        var service = new InventoryService(provider);

        await service.GetAsync();
        await service.GetAsync();
        Assert.Equal(1, provider.Calls);

        await service.GetAsync(refresh: true);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task Failed_collection_is_retried_on_next_request()
    {
        var provider = new FakeInventoryProvider { Failure = new InvalidOperationException("boom") };
        var service = new InventoryService(provider);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync());
        provider.Failure = null;
        await service.GetAsync();

        Assert.Equal(2, provider.Calls);
        Assert.NotNull(service.Latest);
    }

    [Theory]
    [InlineData(DiskHealth.Healthy, "Healthy")]
    [InlineData(DiskHealth.Warning, "Warning")]
    [InlineData(DiskHealth.Unhealthy, "Error")]
    [InlineData(DiskHealth.Unknown, "Info")]
    public void Disk_health_maps_to_severity(DiskHealth health, string expected)
        => Assert.Equal(expected, HardwareMonitorViewModel.DiskSeverity(health));
}

public class StorageCodeTests
{
    [Theory]
    [InlineData(3, DiskMediaType.Hdd)]
    [InlineData(4, DiskMediaType.Ssd)]
    [InlineData(0, DiskMediaType.Unknown)]
    public void Media_type(int code, DiskMediaType expected) => Assert.Equal(expected, StorageCodes.ToMediaType(code));

    [Theory]
    [InlineData(17, "NVMe")]
    [InlineData(11, "SATA")]
    [InlineData(7, "USB")]
    [InlineData(99, "Unknown")]
    public void Bus_type(int code, string expected) => Assert.Equal(expected, StorageCodes.ToBusType(code));

    [Theory]
    [InlineData(0, DiskHealth.Healthy)]
    [InlineData(2, DiskHealth.Unhealthy)]
    [InlineData(5, DiskHealth.Unknown)]
    public void Health(int code, DiskHealth expected) => Assert.Equal(expected, StorageCodes.ToHealth(code));

    [Theory]
    [InlineData("To Be Filled By O.E.M.", null)]
    [InlineData("Default string", null)]
    [InlineData("  ", null)]
    [InlineData("ASUSTeK COMPUTER INC.", "ASUSTeK COMPUTER INC.")]
    public void Firmware_placeholders_are_treated_as_not_reported(string input, string? expected)
        => Assert.Equal(expected, WindowsHardwareInventoryProvider.Meaningful(input));
}

public class LiveMonitorPauseTests
{
    [Fact]
    public void Pause_and_resume_are_safe_before_start()
    {
        var harness = new ShellHarness();
        harness.Monitor.Pause();
        harness.Monitor.Resume();
        Assert.False(harness.Monitor.IsRunning);
    }
}
