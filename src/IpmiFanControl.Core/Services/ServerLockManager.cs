namespace IpmiFanControl.Core.Services;

public sealed class ServerLockManager
{
    private readonly Dictionary<Guid, SemaphoreSlim> _locks = new();
    private readonly object _gate = new();

    public async Task<IDisposable> AcquireAsync(Guid serverId, CancellationToken ct = default)
    {
        SemaphoreSlim sem;
        lock (_gate)
        {
            if (!_locks.TryGetValue(serverId, out sem!))
            {
                sem = new SemaphoreSlim(1, 1);
                _locks[serverId] = sem;
            }
        }

        await sem.WaitAsync(ct);
        return new Releaser(sem);
    }

    private sealed class Releaser(SemaphoreSlim sem) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                sem.Release();
            }
        }
    }
}
