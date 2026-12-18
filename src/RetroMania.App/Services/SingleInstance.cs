using System;
using System.Threading;

namespace RetroMania.App.Services;

/// <summary>
/// Keeps Retro Mania to one copy per signed-in user. A second launch wakes the copy that is already
/// open (which brings its window to the front) and then closes.
/// </summary>
public sealed class SingleInstance : IDisposable
{
#if DEBUG
    // A development build can run beside the installed copy; it has its own library.
    private const string MutexName = @"Local\RetroMania.Dev.SingleInstance";
    private const string WakeName = @"Local\RetroMania.Dev.Wake";
#else
    private const string MutexName = @"Local\RetroMania.SingleInstance";
    private const string WakeName = @"Local\RetroMania.Wake";
#endif

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _wake;
    private readonly RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle wake)
    {
        _mutex = mutex;
        _wake = wake;
        _registration = ThreadPool.RegisterWaitForSingleObject(_wake, (_, _) => Woken?.Invoke(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Raised on a thread-pool thread when another launch asks this copy to show itself.</summary>
    public event Action? Woken;

    /// <summary>
    /// Claims the single-copy lock. Returns null when another copy already holds it, after asking that
    /// copy to come to the front.
    /// </summary>
    public static SingleInstance? Claim()
    {
        var wake = new EventWaitHandle(false, EventResetMode.AutoReset, WakeName);
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // Velopack starts the new version only after the old one exits; the short wait covers a copy that is closing anyway.
            bool acquired;
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromMilliseconds(500));
            }
            catch (AbandonedMutexException)
            {
                acquired = true; // the old copy crashed; the lock is ours now
            }
            if (!acquired)
            {
                wake.Set();
                wake.Dispose();
                mutex.Dispose();
                return null;
            }
        }
        return new SingleInstance(mutex, wake);
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _registration?.Unregister(null);
        _wake.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Released already, or owned by another thread at shutdown: Windows frees it when the process exits.
        }
        _mutex.Dispose();
    }
}
