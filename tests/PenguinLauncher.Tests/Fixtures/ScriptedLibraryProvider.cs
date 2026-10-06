using System.Collections.Concurrent;
using System.Collections.Immutable;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;

namespace PenguinLauncher.Tests.Fixtures;

public sealed class ScriptedLibraryProvider : ILibraryProvider
{
    public LibraryProviderCapabilities Capabilities { get; } = new("synthetic", Platform.Epic, true);
    public ConcurrentQueue<Func<LibraryBinding, string?, CancellationToken, Task<LibraryPage>>> Steps { get; } = new();
    public ConcurrentQueue<(string Account, string? Cursor)> Calls { get; } = new();
    public Task<LibraryPage> ReadPageAsync(LibraryBinding binding, string? cursor, CancellationToken cancellationToken)
    {
        Calls.Enqueue((binding.AppAccountId, cursor));
        return Steps.TryDequeue(out var step) ? step(binding, cursor, cancellationToken)
            : throw new InvalidOperationException("Unexpected synthetic call.");
    }
    public void Page(LibraryPage page) => Steps.Enqueue((_, _, _) => Task.FromResult(page));
    public void Fail(string code, bool transient = false, TimeSpan? retryAfter = null) =>
        Steps.Enqueue((_, _, _) => Task.FromException<LibraryPage>(new LibraryProviderException(code, transient, retryAfter)));
}

public sealed class SyntheticAccountCatalog : IStoredAccountCatalog
{
    public ImmutableArray<Account> Accounts { get; set; } = [new("a", "Synthetic", Platform.Epic, "subject", false)];
    public bool FailRead { get; set; }
    public Task<ImmutableArray<Account>> ReadAsync(CancellationToken cancellationToken) => FailRead
        ? throw new LegacyStateReadException("legacy_state_corrupt") : Task.FromResult(Accounts);
}

public sealed class GatedLibraryStore(ILibrarySnapshotStore inner) : ILibrarySnapshotStore
{
    public Func<Task>? BeforeNextUpdate;
    public Func<Task>? AfterNextRead;
    public async Task<LibraryStoreRead> ReadAsync(CancellationToken cancellationToken)
    {
        var read = await inner.ReadAsync(cancellationToken);
        var after = Interlocked.Exchange(ref AfterNextRead, null);
        if (after is not null) await after();
        return read;
    }
    public async Task<LibraryStoreRead> UpdateAsync(Func<LibraryDocument, CancellationToken, ValueTask<LibraryDocument>> update, CancellationToken cancellationToken)
    {
        var before = Interlocked.Exchange(ref BeforeNextUpdate, null);
        if (before is not null) await before();
        return await inner.UpdateAsync(update, cancellationToken);
    }
}
