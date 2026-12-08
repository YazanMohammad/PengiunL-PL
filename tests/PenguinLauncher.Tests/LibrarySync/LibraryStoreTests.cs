using Microsoft.AspNetCore.DataProtection;
using PenguinLauncher.Models;
using PenguinLauncher.Services.LibrarySync;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.LibrarySync;

public class LibraryStoreTests
{
    [Fact]
    public async Task WindowsKeyRingIsDpapiProtectedAndSurvivesProviderRecreation()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var directory = new TemporaryDirectory();
        var keys = new DirectoryInfo(Path.Combine(directory.RootPath, "keys"));
        IDataProtectionProvider Create() => DataProtectionProvider.Create(keys, builder =>
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            builder.SetApplicationName("Synthetic.LibrarySync.Test").ProtectKeysWithDpapi();
        });
        var storeRoot = Path.Combine(directory.RootPath, "accounts");
        var first = new LibraryStore(Create(), storeRoot);
        var credential = new LibraryCredential(Platform.Steam, "synthetic-user", "synthetic-private-key");
        await first.SaveAsync("alice", credential, new("alice", Platform.Steam, credential.PlatformUserId, DateTimeOffset.UtcNow, []));
        var second = new LibraryStore(Create(), storeRoot);
        Assert.Equal(credential, (await second.ReadAsync("alice"))!.Credential);
        var keyXml = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(keys.FullName, "*.xml")));
        Assert.Contains("encryptedSecret", keyXml);
        Assert.DoesNotContain("<masterKey", keyXml);
    }

    [Fact]
    public async Task UnsupportedPersistenceFailsBeforeWritingAnySecrets()
    {
        using var directory = new TemporaryDirectory();
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), directory.RootPath, writesEnabled: false);
        await Assert.ThrowsAsync<LibrarySyncException>(() => store.SaveAsync("alice", new(Platform.Steam, "synthetic-user", "synthetic-private"),
            new("alice", Platform.Steam, "synthetic-user", DateTimeOffset.UtcNow, [])));
        Assert.Empty(Directory.GetFiles(directory.RootPath));
    }

    [Fact]
    public async Task CredentialsAndAccountLibraryRoundTripWithoutPlaintextSecrets()
    {
        using var directory = new TemporaryDirectory();
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), directory.RootPath);
        var credential = new LibraryCredential(Platform.Steam, "synthetic-user", "synthetic-private-access", "synthetic-private-refresh");
        var snapshot = new AccountLibrarySnapshot("steam_test", Platform.Steam, credential.PlatformUserId,
            DateTimeOffset.UtcNow, [new LibraryEntry("100", "Synthetic game")]);

        await store.SaveAsync(snapshot.AccountId, credential, snapshot, CancellationToken.None);
        var restored = await store.ReadAsync(snapshot.AccountId, CancellationToken.None);
        Assert.NotNull(restored);

        Assert.Equal(credential, restored.Credential);
        Assert.Equal(snapshot.AccountId, restored.Snapshot.AccountId);
        var text = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(directory.RootPath)));
        Assert.DoesNotContain(credential.AccessToken, text);
        Assert.DoesNotContain(credential.RefreshToken!, text);
        Assert.DoesNotContain("Synthetic game", text);
    }
}
