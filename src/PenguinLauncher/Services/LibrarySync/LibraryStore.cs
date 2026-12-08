using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace PenguinLauncher.Services.LibrarySync;

public sealed record StoredAccountLibrary(LibraryCredential Credential, AccountLibrarySnapshot Snapshot);
public sealed record LibraryBinding(bool Managed, string? LinkId);

public sealed class LibrarySyncException(string message) : Exception(message);

/// <summary>Atomically persists an encrypted, profile-bound credential and complete library together.</summary>
public sealed class LibraryStore(IDataProtectionProvider protection, string directory, bool writesEnabled)
{
    public LibraryStore(IDataProtectionProvider protection, string directory) : this(protection, directory, true) { }

    private readonly string root = Path.GetFullPath(directory);
    internal bool CanPersist => writesEnabled;

    private static string Key(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accountId.ToUpperInvariant())));
    }

    private IDataProtector KeyProtector(string key) => protection.CreateProtector("PenguinLauncher.LibrarySync.v1", key);
    private IDataProtector Protector(string accountId) => KeyProtector(Key(accountId));
    private string FilePath(string accountId, string? linkId = null)
    {
        if (linkId is not null && !Guid.TryParseExact(linkId, "N", out _)) throw new LibrarySyncException("The saved library generation is invalid.");
        return Path.Combine(root, Key(accountId) + (linkId is null ? "" : "." + linkId) + ".protected");
    }

    public Task<LibraryBinding> ReadBindingAsync(string accountId, CancellationToken cancellationToken = default) =>
        ReadBindingByKeyAsync(Key(accountId), cancellationToken);

    private async Task<LibraryBinding> ReadBindingByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            var ciphertext = await File.ReadAllTextAsync(Path.Combine(root, key + ".binding"), cancellationToken);
            return JsonSerializer.Deserialize<LibraryBinding>(KeyProtector(key).CreateProtector("provenance").Unprotect(ciphertext))
                ?? new LibraryBinding(true, null);
        }
        catch (FileNotFoundException) { return new(false, null); }
        catch (DirectoryNotFoundException) { return new(false, null); }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        { return new(true, null); }
    }

    public Task WriteBindingAsync(string accountId, LibraryBinding binding, CancellationToken cancellationToken = default) =>
        WriteAtomicAsync(accountId, ".binding", Protector(accountId).CreateProtector("provenance").Protect(JsonSerializer.Serialize(binding)), cancellationToken);

    /// <summary>Reconcile the durable hashed profile inventory on initial state observation, under the shared state gate.</summary>
    internal async Task<bool> RevokeAbsentProfilesAsync(IEnumerable<string> retainedAccountIds)
    {
        if (!writesEnabled) return false;
        var retained = retainedAccountIds.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> savedKeys;
        try
        {
            savedKeys = Directory.EnumerateFiles(root, "*.binding").Concat(Directory.EnumerateFiles(root, "*.protected"))
                .Select(path => Path.GetFileName(path).Split('.')[0])
                .Where(key => key.Length == 64 && key.All(Uri.IsHexDigit))
                .Select(key => key.ToUpperInvariant()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (DirectoryNotFoundException) { return false; }
        var revoked = false;
        foreach (var key in savedKeys.Where(key => !retained.Contains(key)))
        {
            var binding = await ReadBindingByKeyAsync(key);
            if (binding.Managed && binding.LinkId is null) continue;
            var ciphertext = KeyProtector(key).CreateProtector("provenance").Protect(JsonSerializer.Serialize(new LibraryBinding(true, null)));
            await WriteAtomicByKeyAsync(key, ".binding", ciphertext, CancellationToken.None);
            revoked = true;
        }
        return revoked;
    }

    public async Task SaveAsync(string accountId, LibraryCredential credential, AccountLibrarySnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (!writesEnabled) throw new LibrarySyncException("Secure library persistence is unavailable on this operating system.");
        Validate(accountId, credential, snapshot);
        var ciphertext = Protector(accountId).Protect(JsonSerializer.Serialize(new StoredAccountLibrary(credential, snapshot)));
        var path = FilePath(accountId, snapshot.LinkId);
        await WriteAtomicAsync(accountId, Path.GetFileName(path)[Key(accountId).Length..], ciphertext, cancellationToken);
    }

    private Task WriteAtomicAsync(string accountId, string extension, string ciphertext, CancellationToken cancellationToken) =>
        WriteAtomicByKeyAsync(Key(accountId), extension, ciphertext, cancellationToken);

    private async Task WriteAtomicByKeyAsync(string key, string extension, string ciphertext, CancellationToken cancellationToken)
    {
        if (!writesEnabled) throw new LibrarySyncException("Secure library persistence is unavailable on this operating system.");
        Directory.CreateDirectory(root);
        var temporary = Path.Combine(root, key + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, ciphertext, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, Path.Combine(root, key + extension), overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public async Task<StoredAccountLibrary?> ReadAsync(string accountId, CancellationToken cancellationToken = default)
    {
        try
        {
            var binding = await ReadBindingAsync(accountId, cancellationToken);
            if (binding.Managed && binding.LinkId is null) return null;
            var ciphertext = await File.ReadAllTextAsync(FilePath(accountId, binding.Managed ? binding.LinkId : null), cancellationToken);
            var result = JsonSerializer.Deserialize<StoredAccountLibrary>(Protector(accountId).Unprotect(ciphertext))
                ?? throw new LibrarySyncException("The saved library is unavailable. Unlink and authorize again.");
            Validate(accountId, result.Credential, result.Snapshot);
            return result;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is CryptographicException or JsonException or ArgumentException)
        {
            throw new LibrarySyncException("The saved library is unavailable. Unlink and authorize again.");
        }
    }

    public Task DeleteAsync(string accountId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, Key(accountId) + "*.protected")) File.Delete(file);
        }
        catch (DirectoryNotFoundException) { /* An already-unlinked account has nothing to remove. */ }
        return Task.CompletedTask;
    }

    /// <summary>Call under the coordinator and shared state gates, before staging or after publication.</summary>
    public async Task PruneAsync(string accountId)
    {
        if (!writesEnabled) return;
        try
        {
            var binding = await ReadBindingAsync(accountId);
            var keep = binding.Managed
                ? binding.LinkId is null ? null : FilePath(accountId, binding.LinkId)
                : FilePath(accountId);
            foreach (var file in Directory.EnumerateFiles(root, Key(accountId) + "*.protected"))
            {
                if (!string.Equals(file, keep, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
            }
            foreach (var file in Directory.EnumerateFiles(root, "*.tmp"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var prefix = Key(accountId) + ".";
                // Old builds used bare GUID staging names; new writes are account-scoped.
                if (Guid.TryParseExact(name, "N", out _) ||
                    name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(name[prefix.Length..], "N", out _))
                    File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LibrarySyncException)
        {
            // Housekeeping must not turn a committed publication into a failed sync.
            // Retry under the mutation lock on the next mutation instead.
        }
    }

    private static void Validate(string accountId, LibraryCredential credential, AccountLibrarySnapshot snapshot)
    {
        if (!string.Equals(accountId, snapshot.AccountId, StringComparison.OrdinalIgnoreCase) ||
            credential.Platform != snapshot.Platform ||
            !string.Equals(credential.PlatformUserId, snapshot.PlatformUserId, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(credential.AccessToken) || string.IsNullOrWhiteSpace(credential.PlatformUserId) ||
            snapshot.Games is null || snapshot.Games.Any(game => game is null ||
                string.IsNullOrWhiteSpace(game.PlatformGameId) || string.IsNullOrWhiteSpace(game.Name)) ||
            snapshot.Games.Select(game => game.PlatformGameId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != snapshot.Games.Count)
            throw new LibrarySyncException("The library does not match this profile or is incomplete.");
    }
}
