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
    /// <summary>This start takes the place of an avgstef that is closing right now.</summary>
    public const string TakeOverArgument = "--take-over";

    private const MutexRights MutexUse = MutexRights.Synchronize | MutexRights.Modify;
    private const EventWaitHandleRights OpenUse = EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify;

    /// <summary>Long enough for the old instance to close when avgstef restarts itself as administrator.</summary>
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
    /// <param name="notAllowed">Called when the running instance belongs to somebody else and may not be asked anything.</param>
    public static SingleInstance? Claim(string name, bool takesOver = false, Action? notAllowed = null)
    {
        Mutex? mutex = null;
        try
        {
            mutex = OpenMutex($"Local\\{name}.instance");
            var open = OpenEvent($"Local\\{name}.open");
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
            // The running instance was started by another user, so this one may not signal it.
            mutex?.Dispose();
            notAllowed?.Invoke();
            return null;
        }
    }

    /// <summary>
    /// An avgstef with administrator rights must still hear an ordinary second start of the same user, so the user gets the
    /// rights to use both objects and no more. "Create" asks for every right, also when the object is already there, and
    /// Windows refuses that. A second start therefore opens what is there with exactly the rights it has.
    /// </summary>
    private static Mutex OpenMutex(string name)
    {
        if (MutexAcl.TryOpenExisting(name, MutexUse, out var existing))
        {
            return existing;
        }

        var access = new MutexSecurity();
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is { } user)
        {
            access.AddAccessRule(new MutexAccessRule(user, MutexUse, AccessControlType.Allow));
        }

        try
        {
            return MutexAcl.Create(false, name, out _, access);
        }
        catch (UnauthorizedAccessException) when (MutexAcl.TryOpenExisting(name, MutexUse, out existing))
        {
            // Another start was faster by a moment.
            return existing!;
        }
    }

    private static EventWaitHandle OpenEvent(string name)
    {
        if (EventWaitHandleAcl.TryOpenExisting(name, OpenUse, out var existing))
        {
            return existing;
        }

        var access = new EventWaitHandleSecurity();
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is { } user)
        {
            access.AddAccessRule(new EventWaitHandleAccessRule(user, OpenUse, AccessControlType.Allow));
        }

        try
        {
            return EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out _, access);
        }
        catch (UnauthorizedAccessException) when (EventWaitHandleAcl.TryOpenExisting(name, OpenUse, out existing))
        {
            return existing!;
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
