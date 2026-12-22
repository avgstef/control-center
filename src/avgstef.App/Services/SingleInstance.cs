using avgstef.App;

namespace avgstef.App.Services;

/// <summary>
/// Lets avgstef run once per user session. Starting it again brings the running window back, which matters now that
/// avgstef can stay in the notification area.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>Long enough for the old instance to close when avgstef restarts itself as administrator.</summary>
    private static readonly TimeSpan HandOver = TimeSpan.FromSeconds(2.5);

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _open;
    private readonly RegisteredWaitHandle _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle open)
    {
        _mutex = mutex;
        _open = open;
        _wait = ThreadPool.RegisterWaitForSingleObject(open, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty), null, Timeout.Infinite, false);
    }

    /// <summary>Raised on a background thread when avgstef was started a second time.</summary>
    public event EventHandler? OpenRequested;

    /// <summary>Returns null when another instance runs and was asked to show itself.</summary>
    public static SingleInstance? Claim(string name)
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(false, $"Local\\{name}.instance");
            var open = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\{name}.open");
            if (!Owns(mutex, TimeSpan.Zero))
            {
                open.Set();
                if (!Owns(mutex, HandOver))
                {
                    open.Dispose();
                    mutex.Dispose();
                    return null;
                }

                open.Reset();
            }

            return new SingleInstance(mutex, open);
        }
        catch (UnauthorizedAccessException)
        {
            // The running instance has administrator rights, so this one may not signal it.
            mutex?.Dispose();
            System.Windows.MessageBox.Show("avgstef is already running as administrator. Look for its icon in the notification area.", AppInfo.ProductName);
            return null;
        }
    }

    public void Dispose()
    {
        _wait.Unregister(null);
        _open.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Released from another thread; closing the handle frees it as well.
        }

        _mutex.Dispose();
    }

    private static bool Owns(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }
}
