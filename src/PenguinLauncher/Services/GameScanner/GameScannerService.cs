using PenguinLauncher.Models;
using PenguinLauncher.Services.Library;

namespace PenguinLauncher.Services.GameScanner;

public class GameScannerService(LocalLibraryDiscovery discovery, ILibrarySnapshotStore store,
    LibraryMigration migration, LibraryProjectionService projection, IStoredAccountCatalog catalog)
{
    public async Task<List<Game>> ScanAllAsync() => [.. await discovery.RefreshAsync(CancellationToken.None)];

    public async Task<List<Game>> GetGamesAsync(bool forceRescan = false)
    {
        if (forceRescan) return await ScanAllAsync();
        await migration.EnsureAsync(CancellationToken.None);
        var document = (await store.ReadAsync(CancellationToken.None)).Document;
        return [.. projection.Project(document, await catalog.ReadAsync(CancellationToken.None))];
    }
}
