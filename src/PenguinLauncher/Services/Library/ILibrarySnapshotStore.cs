using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public sealed record LibraryStoreRead(LibraryDocument Document, string? WarningCode);

public interface ILibrarySnapshotStore
{
    Task<LibraryStoreRead> ReadAsync(CancellationToken cancellationToken);
    Task<LibraryStoreRead> UpdateAsync(
        Func<LibraryDocument, CancellationToken, ValueTask<LibraryDocument>> update,
        CancellationToken cancellationToken);
}

public sealed class LibraryStoreException(string code) : Exception("Library storage operation failed.")
{
    public string Code { get; } = code;
}
