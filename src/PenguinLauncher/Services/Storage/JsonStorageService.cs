using System.Text.Json;
using PenguinLauncher.Models;
using PenguinLauncher.Services.LibrarySync;

namespace PenguinLauncher.Services.Storage;

/// <summary>
/// Simple JSON file-based persistence for application state.
/// </summary>
public class JsonStorageService
{
    private readonly string _appDataDir;
    private readonly string _stateFilePath;

    public JsonStorageService() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PenguinLauncher"))
    {
    }

    public JsonStorageService(LibraryStore libraries) : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PenguinLauncher"), libraries)
    {
    }

    public JsonStorageService(string appDataDirectory) : this(appDataDirectory, null)
    {
    }

    public JsonStorageService(string appDataDirectory, LibraryStore? libraries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);
        _appDataDir = Path.GetFullPath(appDataDirectory);
        _stateFilePath = Path.Combine(_appDataDir, "state.json");
        _libraries = libraries;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private AppState _state = new();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private LibraryStore? _libraries;
    private Dictionary<string, Account>? _identities;
    private readonly Dictionary<string, long> _identityVersions = new(StringComparer.OrdinalIgnoreCase);
    private long _identityRevision;

    internal JsonStorageService BindLibraryStore(LibraryStore libraries)
    {
        if (_libraries is not null && !ReferenceEquals(_libraries, libraries))
            throw new InvalidOperationException("Storage cannot use different protected library stores.");
        if (_libraries is null) _identities = null;
        _libraries = libraries;
        return this;
    }

    public long IdentityRevision => Interlocked.Read(ref _identityRevision);
    internal long AccountIdentityVersion(string accountId) => _identityVersions.GetValueOrDefault(accountId);

    private static bool SameIdentity(Account left, Account right) => left.Platform == right.Platform &&
        string.Equals(left.PlatformUserId, right.PlatformUserId, StringComparison.OrdinalIgnoreCase);

    private async Task ObserveIdentitiesAsync(AppState state)
    {
        var next = state.Accounts.GroupBy(account => account.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group =>
        {
            var canonical = group.First();
            if (group.Any(account => !SameIdentity(canonical, account)))
                throw new LibrarySyncException("Conflicting profile identities cannot be saved.");
            return canonical;
        }, StringComparer.OrdinalIgnoreCase);
        if (_identities is null && _libraries?.CanPersist == true && await _libraries.RevokeAbsentProfilesAsync(next.Keys))
            Interlocked.Increment(ref _identityRevision);
        var ids = next.Keys.Union(_identities?.Keys ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            next.TryGetValue(id, out var current);
            var previous = _identities?.GetValueOrDefault(id);
            if (previous is not null && current is not null && SameIdentity(previous, current)) continue;
            if (_libraries?.CanPersist == true)
            {
                // A known transition revokes even if its old generation is missing or unreadable.
                var revoke = previous is not null;
                if (!revoke)
                {
                    StoredAccountLibrary? saved;
                    try { saved = await _libraries.ReadAsync(id); }
                    catch (LibrarySyncException) { saved = null; revoke = true; }
                    revoke |= saved is not null && (current is null || current.Platform != saved.Snapshot.Platform ||
                        !string.Equals(current.PlatformUserId, saved.Snapshot.PlatformUserId, StringComparison.OrdinalIgnoreCase));
                }
                if (revoke) await _libraries.WriteBindingAsync(id, new(true, null));
            }
            _identityVersions[id] = _identityVersions.GetValueOrDefault(id) + 1;
            Interlocked.Increment(ref _identityRevision);
        }
        _identities = next;
    }

    public async Task<AppState> LoadAsync()
    {
        await _lock.WaitAsync();
        try
        {
            return await ReadUnderLockAsync();
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<AppState> ReadUnderLockAsync()
    {
        if (File.Exists(_stateFilePath))
        {
            var json = await File.ReadAllTextAsync(_stateFilePath);
            _state = JsonSerializer.Deserialize<AppState>(json, JsonOptions) ?? new AppState();
        }
        await ObserveIdentitiesAsync(_state);
        return _state;
    }

    /// <summary>Serializes identity validation/publication with all state saves. The callback must not reenter storage or perform network operations.</summary>
    internal Task<T> WithStateAsync<T>(Func<AppState, Task<T>> operation, CancellationToken cancellationToken = default) =>
        WithStateLockAsync(async () => await operation(await ReadUnderLockAsync()), cancellationToken);

    /// <summary>Uses the same exclusion boundary without rereading ordinary state for post-commit housekeeping.</summary>
    internal async Task<T> WithStateLockAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try { return await operation(); }
        finally { _lock.Release(); }
    }

    public async Task SaveAsync(AppState? state = null)
    {
        await _lock.WaitAsync();
        try
        {
            if (state != null) _state = state;
            await ObserveIdentitiesAsync(_state);
            Directory.CreateDirectory(_appDataDir);
            var json = JsonSerializer.Serialize(_state, JsonOptions);
            await File.WriteAllTextAsync(_stateFilePath, json);
        }
        finally
        {
            _lock.Release();
        }
    }

    public AppState State => _state;
}
