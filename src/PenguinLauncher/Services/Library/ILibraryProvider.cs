using System.Collections.Immutable;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public interface ILibraryProvider
{
    LibraryProviderCapabilities Capabilities { get; }
    // Providers must measure parsed bytes and promptly honor cancellation. A
    // cancellation-ignoring provider retains its slot and can delay disposal.
    Task<LibraryPage> ReadPageAsync(LibraryBinding binding, string? cursor, CancellationToken cancellationToken);
}

// Every page identifies the authenticated subject and one stable snapshot
// revision. Only an explicitly complete terminal page authorizes replacement.
// ParsedBytes is the provider's measured parsed-data size, not a product count.
public record LibraryPage(string AuthenticatedSubject, ImmutableArray<LibraryGame> Products,
    string? NextCursor, bool IsComplete, string SourceRevision, long ParsedBytes);

public sealed class LibraryProviderException(string code, bool isTransient, TimeSpan? retryAfter = null)
    : Exception("Library provider operation failed.")
{
    // Only these public failure categories cross the persistence/API boundary.
    public string Code { get; } = code is "authentication_required" or "rate_limited" or "provider_unavailable" or "network_error"
        ? code : "provider_failed";
    public bool IsTransient { get; } = isTransient;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed class LibraryOperationException(string code) : Exception("Library operation rejected.")
{
    public string Code { get; } = code;
}
