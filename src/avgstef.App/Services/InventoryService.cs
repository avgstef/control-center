using avgstef.Core.SystemInfo;

namespace avgstef.App.Services;

/// <summary>
/// Caches the hardware inventory so the slow WMI collection runs once per session (or on an explicit refresh),
/// and concurrent callers share the same collection.
/// </summary>
public sealed class InventoryService
{
    private readonly IHardwareInventoryProvider _provider;
    private readonly object _sync = new();
    private Task<HardwareInventory>? _current;

    public InventoryService(IHardwareInventoryProvider provider)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    }

    public event EventHandler<HardwareInventory>? InventoryUpdated;

    public HardwareInventory? Latest { get; private set; }

    public async Task<HardwareInventory> GetAsync(bool refresh = false)
    {
        Task<HardwareInventory> task;
        lock (_sync)
        {
            if (refresh || _current is null || _current.IsFaulted || _current.IsCanceled)
            {
                _current = _provider.CollectAsync();
            }

            task = _current;
        }

        var inventory = await task;
        if (!ReferenceEquals(Latest, inventory))
        {
            Latest = inventory;
            InventoryUpdated?.Invoke(this, inventory);
        }

        return inventory;
    }
}
