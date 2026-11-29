namespace LaunchDeck.Core.System;

/// <summary>
/// Enforces a single LaunchDeck dashboard instance via a named Win32 mutex.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    public const string DefaultMutexName = @"Local\launchdeck-dashboard";

    private readonly Mutex _mutex;
    private bool _disposed;

    public bool IsPrimaryInstance { get; }

    public SingleInstanceGuard(string mutexName = DefaultMutexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        _mutex = new Mutex(initiallyOwned: false, name: mutexName, out bool createdNew);
        IsPrimaryInstance = createdNew;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _mutex.Dispose();
    }
}
