using PenguinLauncher.Services.Library;

namespace PenguinLauncher.Tests.Fixtures;

public sealed class FaultingLibraryFileSystem : ILibraryFileSystem
{
    private readonly LibraryFileSystem inner = new();
    public bool FailCommit { get; set; }
    public bool FailStage { get; set; }
    public bool FailFlush { get; set; }
    public bool FailRead { get; set; }
    public bool FailCleanup { get; set; }
    public bool FailLockDispose { get; set; }
    public Action? BeforeCommit { get; set; }
    public Action? AfterCommit { get; set; }

    public Task<byte[]?> ReadAsync(string path, CancellationToken ct) =>
        FailRead ? throw new IOException("synthetic private path and token") : inner.ReadAsync(path, ct);
    public async Task<IAsyncDisposable> AcquireLockAsync(string path, TimeSpan timeout, CancellationToken ct)
    {
        var held = await inner.AcquireLockAsync(path, timeout, ct);
        return FailLockDispose ? new FaultingLease(held) : held;
    }

    private sealed class FaultingLease(IAsyncDisposable held) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await held.DisposeAsync();
            throw new IOException("synthetic private path and token");
        }
    }
    public async Task<string> WriteStagedAsync(string root, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        if (FailStage) throw new IOException("synthetic staging fault");
        var path = await inner.WriteStagedAsync(root, data, ct);
        if (FailFlush)
        {
            inner.DeleteStaged(path);
            throw new IOException("synthetic flush fault");
        }
        return path;
    }

    public async Task CommitAsync(string stagedPath, string primaryPath, string backupPath, bool primaryIsValid, CancellationToken ct)
    {
        BeforeCommit?.Invoke();
        if (FailCommit) throw new IOException("synthetic private path and token");
        await inner.CommitAsync(stagedPath, primaryPath, backupPath, primaryIsValid, ct);
        AfterCommit?.Invoke();
    }

    public void DeleteStaged(string stagedPath)
    {
        if (FailCleanup) throw new IOException("synthetic private path and token");
        inner.DeleteStaged(stagedPath);
    }
}
