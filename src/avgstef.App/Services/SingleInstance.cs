using System.Security.AccessControl;
using System.Security.Principal;
using avgstef.App;

namespace avgstef.App.Services;

/// <summary>
/// Lets avgstef run once per user session. Starting it again brings the running window back, which matters now that
/// avgstef can stay in the notification area.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>Long enough for the old instance to close when avgstef restarts itself as administrator.</summary>
    /// <summary>This start takes the place of an avgstef that is closing right now.</summary>
    public const string TakeOverArgument = "--take-over";

    private static readonly TimeSpan HandOver = TimeSpan.FromSeconds(2.5);

    /// <summary>Putting fans, clocks and Game Boost back can take a while before the old avgstef lets go.</summary>
    private static readonly TimeSpan LongHandOver = TimeSpan.FromSeconds(30);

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
    /// <param name="takesOver">The other instance is closing, so wait for it instead of asking it to show itself.</param>
    public static SingleInstance? Claim(string name, bool takesOver = false)
    {
        Mutex? mutex = null;
        try
        {
            // An avgstef with administrator rights must still hear an ordinary second start of the same user.
            using var identity = WindowsIdentity.GetCurrent();
            var mutexAccess = new MutexSecurity();
            var openAccess = new EventWaitHandleSecurity();
            if (identity.User is { } user)
            {
                mutexAccess.AddAccessRule(new MutexAccessRule(user, MutexRights.Synchronize | MutexRights.Modify, AccessControlType.Allow));
                openAccess.AddAccessRule(new EventWaitHandleAccessRule(user, EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify, AccessControlType.Allow));
            }

            mutex = MutexAcl.Create(false, $"Local\\{name}.instance", out _, mutexAccess);
            var open = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, $"Local\\{name}.open", out _, openAccess);
            if (!Owns(mutex, TimeSpan.Zero))
            {
                var isMine = takesOver && Owns(mutex, LongHandOver);
                if (!isMine)
                {
                    open.Set();
                }

                if (!isMine && !Owns(mutex, HandOver))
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
