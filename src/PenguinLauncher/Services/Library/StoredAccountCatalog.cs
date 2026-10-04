using System.Collections.Immutable;
using PenguinLauncher.Models;

namespace PenguinLauncher.Services.Library;

public interface IStoredAccountCatalog
{
    Task<ImmutableArray<Account>> ReadAsync(CancellationToken cancellationToken);
}

public sealed class StoredAccountCatalog(ILegacyStateReader reader) : IStoredAccountCatalog
{
    public async Task<ImmutableArray<Account>> ReadAsync(CancellationToken cancellationToken)
    {
        var state = await reader.ReadAsync(cancellationToken);
        return state.Accounts.Select(account => account with { }).ToImmutableArray();
    }
}
