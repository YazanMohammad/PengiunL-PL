using System.Collections.Concurrent;

namespace PenguinLauncher.Services.Library;

public interface ILibraryFileSystem
{
    Task<byte[]?> ReadAsync(string path, CancellationToken ct);
    Task<IAsyncDisposable> AcquireLockAsync(string path, TimeSpan timeout, CancellationToken ct);
    Task<string> WriteStagedAsync(string root, ReadOnlyMemory<byte> data, CancellationToken ct);
    Task CommitAsync(string stagedPath, string primaryPath, string backupPath,
        bool primaryIsValid, CancellationToken ct);
    void DeleteStaged(string stagedPath);
}

public sealed class LibraryFileSystem(TimeProvider? timeProvider = null) : ILibraryFileSystem
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, byte> ownedStaging = new(StringComparer.Ordinal);
    public async Task<byte[]?> ReadAsync(string path, CancellationToken ct)
    {
        try { return await File.ReadAllBytesAsync(path, ct); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public async Task<IAsyncDisposable> AcquireLockAsync(string path, TimeSpan timeout, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested();
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(25), clock, linked.Token);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LibraryStoreException("storage_busy");
        }
    }

    public async Task<string> WriteStagedAsync(string root, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, $"library-v1.{Guid.NewGuid():N}.staging");
        try
        {
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough);
            ownedStaging.TryAdd(path, 0);
            await stream.WriteAsync(data, ct);
            await stream.FlushAsync(ct);
            stream.Flush(flushToDisk: true);
            return path;
        }
        catch
        {
            try { DeleteStaged(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    public Task CommitAsync(string stagedPath, string primaryPath, string backupPath, bool primaryIsValid, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!ownedStaging.ContainsKey(stagedPath)) throw new IOException("Staging file is not owned.");
        if (File.Exists(primaryPath))
            File.Replace(stagedPath, primaryPath, primaryIsValid ? backupPath : null);
        else
            File.Move(stagedPath, primaryPath);
        ownedStaging.TryRemove(stagedPath, out _);
        return Task.CompletedTask;
    }

    public void DeleteStaged(string stagedPath)
    {
        if (ownedStaging.TryRemove(stagedPath, out _)) File.Delete(stagedPath);
    }
}
