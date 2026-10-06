using System.Text.Json;
using System.Text.Json.Nodes;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public sealed class LibrarySnapshotStoreTests
{
    private static readonly DateTimeOffset Observed = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly GameKey Key = new(Platform.Epic, "Product-A");
    private static readonly LibraryGame Game = new(Key, "public-a", "Synthetic", null, null, null, false);
    private static readonly LibraryBinding Binding = new("binding-a", "account-a", Platform.Epic, "synthetic", "subject-a", 0, BindingState.Connected);
    private static readonly LibraryMembership Membership = new(Key, "account-a", "binding-a", "subject-a", MembershipEvidence.AuthenticatedLibrary, Observed, "page-1");
    private static LibrarySnapshotStore Create(TemporaryDirectory directory, ILibraryFileSystem? files = null, TimeProvider? clock = null) =>
        new(directory.RootPath, files ?? new LibraryFileSystem(), clock ?? TimeProvider.System);
    private static Task Seed(TemporaryDirectory directory, string filename, LibraryDocument document) =>
        File.WriteAllBytesAsync(Path.Combine(directory.RootPath, filename), JsonSerializer.SerializeToUtf8Bytes(document));
    private static Task<LibraryStoreRead> Change(LibrarySnapshotStore store) => store.UpdateAsync(
        (document, _) => ValueTask.FromResult(document with { LegacyMigrationComplete = true }), default);

    [Fact]
    public async Task FailedReplacePreservesCommittedSnapshot()
    {
        using var directory = new TemporaryDirectory();
        var primary = Path.Combine(directory.RootPath, "library-v1.json");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(LibraryDocument.Empty with { Revision = 1 });
        await File.WriteAllBytesAsync(primary, bytes);
        var files = new FaultingLibraryFileSystem { FailCommit = true };
        var store = new LibrarySnapshotStore(directory.RootPath, files, TimeProvider.System);

        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => store.UpdateAsync(
            (document, _) => ValueTask.FromResult(document with { LegacyMigrationComplete = true }), default));

        Assert.Equal("storage_write_failed", error.Code);
        Assert.DoesNotContain("synthetic", error.ToString());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(primary));
        Assert.Equal(1, (await store.ReadAsync(default)).Document.Revision);
        Assert.Empty(Directory.GetFiles(directory.RootPath, "*.staging"));
    }

    [Fact]
    public async Task TwoStoreInstancesKeepBothAccountUpdates()
    {
        using var directory = new TemporaryDirectory();
        var first = Create(directory);
        var second = Create(directory);
        async ValueTask<LibraryDocument> Add(LibraryDocument document, CancellationToken ct, LibraryBinding binding)
        {
            await Task.Delay(30, ct);
            return document with { Bindings = document.Bindings.Add(binding) };
        }
        await Task.WhenAll(first.UpdateAsync((d, ct) => Add(d, ct, Binding), default),
            second.UpdateAsync((d, ct) => Add(d, ct, Binding with { Id = "binding-b", AppAccountId = "account-b" }), default));
        var result = (await Create(directory).ReadAsync(default)).Document;
        Assert.Equal(2, result.Revision);
        Assert.Equal(new[] { "account-a", "account-b" }, result.Bindings.Select(b => b.AppAccountId).Order());
    }

    [Fact]
    public async Task CorruptPrimaryRecoversLastValidBackup()
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.backup.json", LibraryDocument.Empty with { Revision = 7 });
        await File.WriteAllTextAsync(Path.Combine(directory.RootPath, "library-v1.json"), "{truncated");
        var result = await Create(directory).ReadAsync(default);
        Assert.Equal(7, result.Document.Revision);
        Assert.Equal("recovered_backup", result.WarningCode);
        Assert.Equal("{truncated", await File.ReadAllTextAsync(Path.Combine(directory.RootPath, "library-v1.json")));
    }

    [Fact]
    public async Task RepairPreservesLastValidBackup()
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.backup.json", LibraryDocument.Empty with { Revision = 7 });
        var backup = await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.backup.json"));
        await File.WriteAllTextAsync(Path.Combine(directory.RootPath, "library-v1.json"), "broken");
        var result = await Change(Create(directory));
        Assert.Equal(8, result.Document.Revision);
        Assert.Null(result.WarningCode);
        Assert.Equal(backup, await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.backup.json")));
        Assert.Equal(8, (await Create(directory).ReadAsync(default)).Document.Revision);
    }

    [Fact]
    public async Task BothFilesCorruptAreUntouched()
    {
        using var directory = new TemporaryDirectory();
        var primary = Path.Combine(directory.RootPath, "library-v1.json");
        var backup = Path.Combine(directory.RootPath, "library-v1.backup.json");
        await File.WriteAllTextAsync(primary, "broken primary");
        await File.WriteAllTextAsync(backup, "broken backup");
        var store = Create(directory);
        Assert.Equal("storage_corrupt", (await Assert.ThrowsAsync<LibraryStoreException>(() => store.ReadAsync(default))).Code);
        Assert.Equal("storage_corrupt", (await Assert.ThrowsAsync<LibraryStoreException>(() => Change(store))).Code);
        Assert.Equal("broken primary", await File.ReadAllTextAsync(primary));
        Assert.Equal("broken backup", await File.ReadAllTextAsync(backup));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task NewerSchemaCannotBeOverwritten(int backupSchema)
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.json", LibraryDocument.Empty with { SchemaVersion = 2 });
        if (backupSchema != 0) await Seed(directory, "library-v1.backup.json", LibraryDocument.Empty);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.json"));
        var store = Create(directory);
        Assert.Equal("schema_unsupported", (await Assert.ThrowsAsync<LibraryStoreException>(() => store.ReadAsync(default))).Code);
        Assert.Equal("schema_unsupported", (await Assert.ThrowsAsync<LibraryStoreException>(() => Change(store))).Code);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FlushFailureNeverCommits(bool stagingFailure)
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.json", LibraryDocument.Empty with { Revision = 1 });
        var files = new FaultingLibraryFileSystem { FailStage = stagingFailure, FailFlush = !stagingFailure };
        var store = Create(directory, files);
        Assert.Equal("storage_write_failed", (await Assert.ThrowsAsync<LibraryStoreException>(() => Change(store))).Code);
        Assert.Equal(1, (await store.ReadAsync(default)).Document.Revision);
        Assert.Empty(Directory.GetFiles(directory.RootPath, "*.staging"));
    }

    [Fact]
    public async Task LockDeadlineIsBounded()
    {
        using var directory = new TemporaryDirectory();
        var clock = new ManualLibraryTimeProvider();
        await using var heldLock = new FileStream(Path.Combine(directory.RootPath, "library-v1.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var read = Create(directory, clock: clock).ReadAsync(default);
        clock.Advance(TimeSpan.FromMilliseconds(4999));
        Assert.False(read.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => read.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal("storage_busy", error.Code);
    }

    [Fact]
    public async Task AbandonedStagingIsNotImported()
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.abandoned.staging", LibraryDocument.Empty with { Revision = 999 });
        var result = await Create(directory).ReadAsync(default);
        Assert.Equal(0, result.Document.Revision);
        Assert.Null(result.WarningCode);
        Assert.True(File.Exists(Path.Combine(directory.RootPath, "library-v1.abandoned.staging")));
    }

    public static IEnumerable<object[]> InvalidDocuments()
    {
        var valid = LibraryDocument.Empty with { Games = [Game], Bindings = [Binding], Memberships = [Membership] };
        yield return [valid with { Games = [Game, Game] }];
        yield return [valid with { Games = [Game with { PublicId = "" }] }];
        yield return [valid with { Games = [Game with { Name = null! }] }];
        yield return [valid with { Games = [Game with { PlatformGameId = null! }] }];
        yield return [valid with { Games = [Game with { Key = new(Platform.Epic, "") }] }];
        yield return [valid with { Games = [Game, Game with { Key = new(Platform.Epic, "Other") }] }];
        yield return [valid with { Games = [Game with { Key = new((Platform)99, "A") }] }];
        yield return [valid with { Bindings = [Binding, Binding] }];
        yield return [valid with { Bindings = [Binding with { ProviderId = "" }] }];
        yield return [valid with { Bindings = [Binding with { Subject = "" }] }];
        yield return [valid with { Bindings = [Binding with { Generation = -1 }] }];
        yield return [valid with { Bindings = [Binding with { State = (BindingState)99 }] }];
        yield return [valid with { Memberships = [Membership, Membership] }];
        yield return [valid with { Memberships = [Membership with { Subject = "wrong" }] }];
        yield return [valid with { Memberships = [Membership with { BindingId = "missing" }] }];
        yield return [valid with { Memberships = [Membership with { AppAccountId = "wrong" }] }];
        yield return [valid with { Bindings = [Binding with { Platform = Platform.Steam }] }];
        yield return [valid with { Memberships = [Membership with { Evidence = MembershipEvidence.Inferred }] }];
        yield return [valid with { Memberships = [Membership with { ObservedAt = Observed.ToOffset(TimeSpan.FromHours(1)) }] }];
        yield return [valid with { Memberships = [Membership with { Evidence = (MembershipEvidence)99 }] }];
        yield return [valid with { Revision = -1 }];
        yield return [valid with { Games = default }];
        yield return [valid with { Games = [null!] }];
        yield return [valid with { Installations = [new(Key, "path", InstallationStatus.Installed, Observed, false), new(Key, "other", InstallationStatus.Installed, Observed, false)] }];
        yield return [valid with { Installations = [new(new(Platform.Epic, "missing"), "path", InstallationStatus.Installed, Observed, false)] }];
        yield return [valid with { Health = [new("missing", null, null, null, null)] }];
        yield return [valid with { Health = [new(Binding.Id, null, null, null, null), new(Binding.Id, null, null, null, null)] }];
    }

    [Theory]
    [MemberData(nameof(InvalidDocuments))]
    public async Task InvalidBindingsAreRejected(LibraryDocument invalid)
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.json", LibraryDocument.Empty);
        var primary = await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.json"));
        var store = Create(directory);
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => store.UpdateAsync((_, _) => ValueTask.FromResult(invalid), default));
        Assert.Equal("storage_corrupt", error.Code);
        Assert.Equal(primary, await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.json")));
    }

    [Fact]
    public async Task UnchangedInputSkipsRevisionAndWrite()
    {
        using var directory = new TemporaryDirectory();
        var result = await Create(directory, new FaultingLibraryFileSystem { FailStage = true }).UpdateAsync((d, _) => ValueTask.FromResult(d), default);
        Assert.Equal(0, result.Document.Revision);
        Assert.False(File.Exists(Path.Combine(directory.RootPath, "library-v1.json")));
    }

    [Theory]
    [InlineData(0, 999)]
    [InlineData(1, 999)]
    [InlineData(2, 0)]
    public async Task CallerCannotAssignRevisionOrSchema(int schema, long revision)
    {
        using var directory = new TemporaryDirectory();
        var store = Create(directory);
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => store.UpdateAsync((d, _) => ValueTask.FromResult(d with { SchemaVersion = schema, Revision = revision }), default));
        Assert.Equal("storage_corrupt", error.Code);
        Assert.False(File.Exists(Path.Combine(directory.RootPath, "library-v1.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationBeforeReplacementLeavesOldSnapshot(bool atCommit)
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.json", LibraryDocument.Empty with { Revision = 1 });
        using var cancellation = new CancellationTokenSource();
        var files = new FaultingLibraryFileSystem { BeforeCommit = atCommit ? cancellation.Cancel : null };
        var store = Create(directory, files);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.UpdateAsync((d, _) =>
        {
            if (!atCommit) cancellation.Cancel();
            return ValueTask.FromResult(d with { LegacyMigrationComplete = true });
        }, cancellation.Token));
        Assert.Equal(1, (await store.ReadAsync(default)).Document.Revision);
        Assert.Empty(Directory.GetFiles(directory.RootPath, "*.staging"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommittedResultSurvivesLateCancellationOrCleanupFailure(bool cleanupFailure)
    {
        using var directory = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var files = new FaultingLibraryFileSystem { AfterCommit = cancellation.Cancel, FailCleanup = cleanupFailure };
        var result = await Create(directory, files).UpdateAsync((d, _) => ValueTask.FromResult(d with { LegacyMigrationComplete = true }), cancellation.Token);
        Assert.Equal(1, result.Document.Revision);
        Assert.Equal(1, (await Create(directory).ReadAsync(default)).Document.Revision);
    }

    [Fact]
    public async Task ReadFailureHasSafeCode()
    {
        using var directory = new TemporaryDirectory();
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => Create(directory, new FaultingLibraryFileSystem { FailRead = true }).ReadAsync(default));
        Assert.Equal("storage_read_failed", error.Code);
        Assert.DoesNotContain("synthetic", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task CaseSensitiveProductIdsAndMultipleOwnersRoundTrip()
    {
        using var directory = new TemporaryDirectory();
        var result = await Create(directory).UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Games = [Game, Game with { Key = new(Platform.Epic, "product-a"), PublicId = "public-b" }],
            Bindings = [Binding, Binding with { Id = "binding-b", AppAccountId = "account-b" }],
            Memberships = [Membership, Membership with { BindingId = "binding-b", AppAccountId = "account-b" }]
        }), default);
        var read = await Create(directory).ReadAsync(default);
        Assert.Equal(2, read.Document.Games.Length);
        Assert.Equal(2, read.Document.Memberships.Length);
        Assert.NotSame(result.Document, read.Document);
        var json = await File.ReadAllTextAsync(Path.Combine(directory.RootPath, "library-v1.json"));
        Assert.Contains("\"schemaVersion\":1", json);
        Assert.Contains("AuthenticatedLibrary", json);
        Assert.DoesNotContain("token", json);
    }

    [Fact]
    public void RelativeRootIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new LibrarySnapshotStore("relative-library", new LibraryFileSystem(), TimeProvider.System));
    }

    [Fact]
    public async Task InProcessLockUsesSameDeadline()
    {
        using var directory = new TemporaryDirectory();
        var clock = new ManualLibraryTimeProvider();
        var store = Create(directory, clock: clock);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = store.UpdateAsync(async (d, _) => { entered.SetResult(); await release.Task; return d; }, default);
        await entered.Task;
        var read = store.ReadAsync(default);
        clock.Advance(TimeSpan.FromSeconds(5));
        try
        {
            Assert.Equal("storage_busy", (await Assert.ThrowsAsync<LibraryStoreException>(() => read.WaitAsync(TimeSpan.FromSeconds(1)))).Code);
        }
        finally { release.SetResult(); await update; }
    }

    [Fact]
    public async Task DisposalDrainsCurrentTransactionAndRejectsNewCalls()
    {
        using var directory = new TemporaryDirectory();
        var store = Create(directory);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = store.UpdateAsync(async (d, _) => { entered.SetResult(); await release.Task; return d with { LegacyMigrationComplete = true }; }, default);
        await entered.Task;
        Task? disposal = null;
        try
        {
            disposal = store.DisposeAsync().AsTask();
            Assert.False(disposal.IsCompleted);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => store.ReadAsync(default));
        }
        finally { release.SetResult(); await update; if (disposal is not null) await disposal; }
        Assert.Equal(1, (await Create(directory).ReadAsync(default)).Document.Revision);
        await store.DisposeAsync();
    }

    [Theory]
    [MemberData(nameof(InvalidDocuments))]
    public async Task InvalidPersistedRecordsFailClosed(LibraryDocument invalid)
    {
        using var directory = new TemporaryDirectory();
        if (invalid.Games.IsDefault)
            await File.WriteAllTextAsync(Path.Combine(directory.RootPath, "library-v1.json"), "{\"schemaVersion\":1,\"revision\":0}");
        else
            await Seed(directory, "library-v1.json", invalid);
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => Create(directory).ReadAsync(default));
        Assert.Equal("storage_corrupt", error.Code);
    }

    [Fact]
    public async Task MissingPrimaryRecoversBackup()
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.backup.json", LibraryDocument.Empty with { Revision = 7 });
        var result = await Create(directory).ReadAsync(default);
        Assert.Equal(7, result.Document.Revision);
        Assert.Equal("recovered_backup", result.WarningCode);
    }

    [Fact]
    public async Task PreviousValidPrimaryBecomesBackup()
    {
        using var directory = new TemporaryDirectory();
        var store = Create(directory);
        await Change(store);
        await store.UpdateAsync((d, _) => ValueTask.FromResult(d with { Bindings = [Binding] }), default);
        var backup = JsonSerializer.Deserialize<LibraryDocument>(await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.backup.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(1, backup!.Revision);
        Assert.Empty(backup.Bindings);
    }

    [Fact]
    public async Task FileSystemDeletesOnlyItsOwnedStagingFile()
    {
        using var directory = new TemporaryDirectory();
        var primary = Path.Combine(directory.RootPath, "library-v1.json");
        await File.WriteAllTextAsync(primary, "keep committed snapshot");
        var files = new LibraryFileSystem();
        var staging = await files.WriteStagedAsync(directory.RootPath, new byte[] { 1, 2 }, default);
        files.DeleteStaged(primary);
        Assert.Equal("keep committed snapshot", await File.ReadAllTextAsync(primary));
        files.DeleteStaged(staging);
        Assert.False(File.Exists(staging));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"schemaVersion\":\"private\"}")]
    [InlineData("{\"schemaVersion\":null}")]
    [InlineData("{\"schemaVersion\":1,\"legacyMigrationComplete\":false,\"games\":[],\"installations\":[],\"memberships\":[],\"bindings\":[],\"health\":[]}")]
    public async Task MalformedJsonFailsWithSafeCode(string json)
    {
        using var directory = new TemporaryDirectory();
        var primary = Path.Combine(directory.RootPath, "library-v1.json");
        await File.WriteAllTextAsync(primary, json);
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => Create(directory).ReadAsync(default));
        Assert.Equal("storage_corrupt", error.Code);
        Assert.DoesNotContain("private", error.ToString());
        Assert.Equal(json, await File.ReadAllTextAsync(primary));
    }

    [Fact]
    public async Task NewerSchemaIsDetectedBeforeIncompatibleFields()
    {
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(directory.RootPath, "library-v1.json"), "{\"schemaVersion\":2,\"games\":\"changed format\"}");
        await Seed(directory, "library-v1.backup.json", LibraryDocument.Empty);
        Assert.Equal("schema_unsupported", (await Assert.ThrowsAsync<LibraryStoreException>(() => Change(Create(directory)))).Code);
    }

    [Fact]
    public async Task LockReleaseFailureCannotHideDurableCommit()
    {
        using var directory = new TemporaryDirectory();
        var result = await Change(Create(directory, new FaultingLibraryFileSystem { FailLockDispose = true }));
        Assert.Equal(1, result.Document.Revision);
        Assert.Equal(1, (await Create(directory).ReadAsync(default)).Document.Revision);
    }

    [Fact]
    public async Task CallerCancellationDuringLockWaitIsNotReportedAsBusy()
    {
        using var directory = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        await using var held = new FileStream(Path.Combine(directory.RootPath, "library-v1.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var store = Create(directory);
        var read = store.ReadAsync(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.False(File.Exists(Path.Combine(directory.RootPath, "library-v1.json")));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t\r\n ")]
    public async Task NonNullBlankGameTitlesCommitAndRoundTripVerbatim(string title)
    {
        using var directory = new TemporaryDirectory();
        await using var store = Create(directory);
        var result = await store.UpdateAsync((d, _) => ValueTask.FromResult(d with { Games = [Game with { Name = title }] }), default);
        Assert.Equal(title, Assert.Single(result.Document.Games).Name);
        await using var freshStore = Create(directory);
        var read = (await freshStore.ReadAsync(default)).Document;
        Assert.Equal(1, read.Revision);
        var fact = Assert.Single(read.Games);
        Assert.Equal(title, fact.Name);
        Assert.Equal("public-a", fact.PublicId);
        Assert.Equal("Product-A", fact.Key.ProductId);
    }

    [Fact]
    public async Task NullPlatformMetadataInPrimaryRecoversValidBackupWithoutChangingFiles()
    {
        using var directory = new TemporaryDirectory();
        await Seed(directory, "library-v1.json", LibraryDocument.Empty with { Revision = 9, Games = [Game with { PlatformGameId = null! }] });
        await Seed(directory, "library-v1.backup.json", LibraryDocument.Empty with { Revision = 7, Games = [Game with { PlatformGameId = "valid-platform" }] });
        var primary = await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.json"));
        var backup = await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.backup.json"));
        await using var store = Create(directory);
        var read = await store.ReadAsync(default);
        Assert.Equal("recovered_backup", read.WarningCode);
        Assert.Equal(7, read.Document.Revision);
        Assert.Equal("valid-platform", Assert.Single(read.Document.Games).PlatformGameId);
        Assert.Equal(primary, await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.json")));
        Assert.Equal(backup, await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "library-v1.backup.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbsentOrEmptyPlatformMetadataRemainsCompatibleThroughUpdate(bool absent)
    {
        using var directory = new TemporaryDirectory();
        var json = JsonNode.Parse(JsonSerializer.Serialize(LibraryDocument.Empty with { Games = [Game] }))!;
        if (absent) json["Games"]![0]!.AsObject().Remove("PlatformGameId");
        await File.WriteAllTextAsync(Path.Combine(directory.RootPath, "library-v1.json"), json.ToJsonString());
        await using var store = Create(directory);
        Assert.Equal("", Assert.Single((await store.ReadAsync(default)).Document.Games).PlatformGameId);
        await Change(store);
        await using var fresh = Create(directory);
        Assert.Equal("", Assert.Single((await fresh.ReadAsync(default)).Document.Games).PlatformGameId);
    }
}
