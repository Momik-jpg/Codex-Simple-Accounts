namespace CodexAccountTray;

/// <summary>
/// Serializes every read-modify-write of stored and active Codex credentials.
/// The limit monitor, account switches and logouts share one instance through
/// <see cref="AccountStore.CredentialLock"/>, so a refreshed token can never be
/// written into a slot that was switched, removed or re-redeemed in between.
/// Never hold it while waiting on UI.
/// </summary>
public sealed class CredentialLock
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public bool IsHeld => _semaphore.CurrentCount == 0;

    public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);
        return new Releaser(_semaphore);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private SemaphoreSlim? _semaphore = semaphore;

        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
