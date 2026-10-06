using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public sealed class LibrarySyncLifecycleTests
{
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task StatusReadCrossingSuccessfulCompletionUsesCommittedHealth()
    {
        await using var f = await SyncFixture.Create();
        var entered = Signal(); var providerRelease = Signal();
        var readCaptured = Signal(); var readRelease = Signal();
        f.Provider.Steps.Enqueue(async (_, _, ct) => { entered.SetResult(); await providerRelease.Task.WaitAsync(ct); return SyncFixture.Page([SyncFixture.Game("Y")]); });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await entered.Task;
        f.GatedStore.AfterNextRead = async () => { readCaptured.SetResult(); await readRelease.Task; };
        var pendingStatus = f.Coordinator.GetStatusAsync(default);
        await readCaptured.Task;
        try
        {
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            providerRelease.SetResult();
            Assert.Equal("succeeded", (await f.Finished(op.Id)).State);
            readRelease.SetResult();
            var status = Assert.Single((await pendingStatus).Accounts);
            Assert.Equal("cached", status.Source);
            Assert.Null(status.FailureCode);
            Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.Zero), status.LastSuccessAt);
        }
        finally { providerRelease.TrySetResult(); readRelease.TrySetResult(); }
    }

    [Fact]
    public async Task MixedCaseProfileBindingAndMembershipSyncAndStatusAgree()
    {
        await using var f = await SyncFixture.Create();
        await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Bindings = [d.Bindings[0] with { AppAccountId = "A" }],
            Memberships = [d.Memberships[0] with { AppAccountId = "A" }]
        }), default);
        var status = Assert.Single((await f.Coordinator.GetStatusAsync(default)).Accounts);
        Assert.Equal("cached", status.Source);
        Assert.True(status.CanSync);
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Y")]));
        var op = await f.Coordinator.StartSyncAsync("A", default);
        Assert.Equal("a", op.AccountId);
        Assert.Equal("succeeded", (await f.Finished(op.Id)).State);
        Assert.Equal("a", new LibraryProjectionService().Project((await f.Store.ReadAsync(default)).Document, f.Catalog.Accounts).Single(g => g.Id == "public-Y").AssociatedAccountIds.Single());
    }

    [Fact]
    public async Task MixedCaseDisconnectDurablyInvalidatesAndCancelsButRetainsDisplay()
    {
        await using var f = await SyncFixture.Create();
        var entered = Signal(); var release = Signal();
        CancellationToken providerToken = default;
        f.Provider.Steps.Enqueue(async (_, _, ct) => { providerToken = ct; entered.SetResult(); await release.Task; return SyncFixture.Page([]); });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await entered.Task;
        try
        {
            await f.Coordinator.DisconnectAsync("A", default);
            Assert.True(providerToken.IsCancellationRequested);
            await using var fresh = new LibrarySnapshotStore(f.Directory.RootPath, new LibraryFileSystem(), f.Clock);
            var d = (await fresh.ReadAsync(default)).Document;
            Assert.Equal(1, Assert.Single(d.Bindings).Generation);
            Assert.Equal(BindingState.Disconnected, Assert.Single(d.Bindings).State);
            var game = Assert.Single(new LibraryProjectionService().Project(d, f.Catalog.Accounts));
            Assert.Equal("a", Assert.Single(game.Memberships).AccountId);
            Assert.False(Assert.Single(game.Memberships).CanAutoSelect);
            Assert.Equal("disconnected", Assert.Single((await f.Coordinator.GetStatusAsync(default)).Accounts).Source);
        }
        finally { release.TrySetResult(); }
        Assert.Equal("cancelled", (await f.Finished(op.Id)).State);
    }

    [Theory]
    [InlineData("casing", "succeeded")]
    [InlineData("delete", "cancelled")]
    [InlineData("platform", "cancelled")]
    public async Task CommitTreatsProfileCasingAsSameIdentityButRejectsDeletionOrPlatformChange(string change, string expected)
    {
        await using var f = await SyncFixture.Create();
        var atCommit = Signal(); var release = Signal();
        f.Provider.Steps.Enqueue((_, _, _) =>
        {
            f.GatedStore.BeforeNextUpdate = async () => { atCommit.SetResult(); await release.Task; };
            return Task.FromResult(SyncFixture.Page([SyncFixture.Game("Y")]));
        });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await atCommit.Task;
        f.Catalog.Accounts = change == "delete" ? [] : [f.Catalog.Accounts[0] with
        {
            Id = "A", Platform = change == "platform" ? PenguinLauncher.Models.Platform.Steam : PenguinLauncher.Models.Platform.Epic
        }];
        release.SetResult();
        Assert.Equal(expected, (await f.Finished(op.Id)).State);
        if (change != "casing") await f.AssertLastGood();
    }

    [Fact]
    public async Task ProviderDeadlineIsTerminalBeforeBlockedHealthCleanup()
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b"); await f.AddAccount("c");
        var releaseA = Signal(); var releaseB = Signal(); var lateFault = Signal();
        var atCleanup = Signal(); var releaseCleanup = Signal();
        f.Provider.Steps.Enqueue(async (_, _, _) =>
        {
            await releaseA.Task;
            lateFault.SetResult();
            throw new InvalidOperationException("private late provider fault");
        });
        f.Provider.Steps.Enqueue(async (_, _, _) => { await releaseB.Task; return SyncFixture.Page([]); });
        var a = await f.Coordinator.StartSyncAsync("a", default);
        await SyncFixture.Until(() => f.Provider.Calls.Count == 1);
        f.Clock.Advance(TimeSpan.FromSeconds(1));
        await f.Coordinator.StartSyncAsync("b", default);
        await SyncFixture.Until(() => f.Provider.Calls.Count == 2);
        var c = await f.Coordinator.StartSyncAsync("c", default);
        f.GatedStore.BeforeNextUpdate = async () => { atCleanup.SetResult(); await releaseCleanup.Task; };
        try
        {
            f.Clock.Advance(TimeSpan.FromSeconds(29));
            await atCleanup.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var terminal = f.Coordinator.GetOperation(a.Id)!;
            Assert.Equal("failed", terminal.State);
            Assert.Equal("provider_timeout", terminal.FailureCode);
            Assert.Equal(a.StartedAt.AddSeconds(30), terminal.FinishedAt);
            releaseA.SetResult();
            await lateFault.Task;
            Assert.Equal("sync_draining", (await Assert.ThrowsAsync<LibraryOperationException>(() => f.Coordinator.StartSyncAsync("a", default))).Code);
            Assert.Equal("pending", f.Coordinator.GetOperation(c.Id)!.State);
            Assert.Equal(2, f.Provider.Calls.Count);
            Assert.Equal("X", Assert.Single((await f.Store.ReadAsync(default)).Document.Memberships).Key.ProductId);
            var shutdown = f.Coordinator.StopAsync(default);
            Assert.False(shutdown.IsCompleted);
            releaseB.SetResult();
            releaseCleanup.SetResult();
            await shutdown.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("provider_timeout", f.Coordinator.GetOperation(a.Id)!.FailureCode);
            Assert.Equal("cancelled", f.Coordinator.GetOperation(c.Id)!.State);
            Assert.Equal(2, f.Provider.Calls.Count);
            Assert.Equal("X", Assert.Single((await f.Store.ReadAsync(default)).Document.Memberships).Key.ProductId);
        }
        finally { releaseA.TrySetResult(); releaseB.TrySetResult(); releaseCleanup.TrySetResult(); }
    }

    [Fact]
    public async Task QueuedOverallDeadlineIsTerminalBeforeBlockedHealthCleanup()
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b"); await f.AddAccount("c");
        var releaseProviders = Signal(); var atCleanup = Signal(); var releaseCleanup = Signal();
        for (var i = 0; i < 2; i++) f.Provider.Steps.Enqueue(async (_, _, _) => { await releaseProviders.Task; throw new InvalidOperationException("private late fault"); });
        var a = await f.Coordinator.StartSyncAsync("a", default);
        var b = await f.Coordinator.StartSyncAsync("b", default);
        await SyncFixture.Until(() => f.Provider.Calls.Count == 2);
        var c = await f.Coordinator.StartSyncAsync("c", default);
        try
        {
            f.Clock.Advance(TimeSpan.FromSeconds(30));
            await f.Finished(a.Id); await f.Finished(b.Id);
            using var cleanupDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while ((await f.Store.ReadAsync(cleanupDeadline.Token)).Document.Health.Any(h => h.BindingId != "binding-c" && h.ActiveOperationId is not null))
                await Task.Yield();
            f.GatedStore.BeforeNextUpdate = async () => { atCleanup.SetResult(); await releaseCleanup.Task; };
            f.Clock.Advance(TimeSpan.FromSeconds(90));
            await atCleanup.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var terminal = f.Coordinator.GetOperation(c.Id)!;
            Assert.Equal("failed", terminal.State);
            Assert.Equal("sync_timeout", terminal.FailureCode);
            Assert.Equal(c.StartedAt.AddMinutes(2), terminal.FinishedAt);
            Assert.Equal("sync_draining", (await Assert.ThrowsAsync<LibraryOperationException>(() => f.Coordinator.StartSyncAsync("c", default))).Code);
            Assert.Equal(2, f.Provider.Calls.Count);
            Assert.Equal("X", Assert.Single((await f.Store.ReadAsync(default)).Document.Memberships).Key.ProductId);
            var shutdown = f.Coordinator.StopAsync(default);
            Assert.False(shutdown.IsCompleted);
            releaseProviders.SetResult();
            releaseCleanup.SetResult();
            await shutdown.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("sync_timeout", f.Coordinator.GetOperation(c.Id)!.FailureCode);
            Assert.Equal(2, f.Provider.Calls.Count);
            Assert.Equal("X", Assert.Single((await f.Store.ReadAsync(default)).Document.Memberships).Key.ProductId);
        }
        finally { releaseProviders.TrySetResult(); releaseCleanup.TrySetResult(); }
    }

    [Fact]
    public async Task DisconnectCancelsOnlyAfterGenerationIsDurable()
    {
        await using var f = await SyncFixture.Create();
        var entered = Signal(); var release = Signal();
        var durableInvalidation = false;
        var cancellationSawInvalidation = false;
        f.Provider.Steps.Enqueue(async (_, _, ct) =>
        {
            using var registration = ct.Register(() => cancellationSawInvalidation = durableInvalidation);
            entered.SetResult(); await release.Task;
            return SyncFixture.Page([]);
        });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await entered.Task;
        f.Files.AfterCommit = () => durableInvalidation = true;
        try
        {
            await f.Coordinator.DisconnectAsync("a", default);
            Assert.True(cancellationSawInvalidation);
            Assert.Equal(1, Assert.Single((await f.Store.ReadAsync(default)).Document.Bindings).Generation);
        }
        finally { release.SetResult(); }
        Assert.Equal("cancelled", (await f.Finished(op.Id)).State);
    }

    [Fact]
    public async Task CommitWinningBeforeDisconnectRetainsNewCache()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Y")]));
        var op = await f.Coordinator.StartSyncAsync("a", default);
        Assert.Equal("succeeded", (await f.Finished(op.Id)).State);
        await f.Coordinator.DisconnectAsync("a", default);
        var d = (await f.Store.ReadAsync(default)).Document;
        Assert.Equal("Y", Assert.Single(d.Memberships).Key.ProductId);
        Assert.Equal(BindingState.Disconnected, Assert.Single(d.Bindings).State);
    }

    [Fact]
    public async Task IgnoringProviderRetainsSlotsAndBindingUntilLateFaultObserved()
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b"); await f.AddAccount("c");
        var release = Signal();
        for (var i = 0; i < 2; i++) f.Provider.Steps.Enqueue(async (_, _, _) => { await release.Task; throw new InvalidOperationException("private late fault"); });
        f.Provider.Page(SyncFixture.Page([]));
        var a = await f.Coordinator.StartSyncAsync("a", default);
        var b = await f.Coordinator.StartSyncAsync("b", default);
        await SyncFixture.Until(() => f.Provider.Calls.Count == 2);
        f.Clock.Advance(TimeSpan.FromSeconds(30));
        try
        {
            Assert.Equal("provider_timeout", (await f.Finished(a.Id)).FailureCode);
            Assert.Equal("provider_timeout", (await f.Finished(b.Id)).FailureCode);
            Assert.Equal("sync_draining", (await Assert.ThrowsAsync<LibraryOperationException>(() => f.Coordinator.StartSyncAsync("a", default))).Code);
            var c = await f.Coordinator.StartSyncAsync("c", default);
            Assert.Equal("pending", f.Coordinator.GetOperation(c.Id)!.State);
            Assert.Equal(2, f.Provider.Calls.Count);
            var shutdown = f.Coordinator.StopAsync(default);
            Assert.False(shutdown.IsCompleted);
            release.SetResult();
            await shutdown.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("cancelled", (await f.Finished(c.Id)).State);
            Assert.Equal(2, f.Provider.Calls.Count);
        }
        finally { release.TrySetResult(); }
        Assert.Equal("X", Assert.Single((await f.Store.ReadAsync(default)).Document.Memberships).Key.ProductId);
    }

    [Fact]
    public async Task QueuedOperationHasTwoMinuteBudgetIncludingWait()
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b"); await f.AddAccount("c");
        var release = Signal();
        for (var i = 0; i < 2; i++) f.Provider.Steps.Enqueue(async (_, _, _) => { await release.Task; return SyncFixture.Page([]); });
        await f.Coordinator.StartSyncAsync("a", default);
        await f.Coordinator.StartSyncAsync("b", default);
        await SyncFixture.Until(() => f.Provider.Calls.Count == 2);
        var c = await f.Coordinator.StartSyncAsync("c", default);
        try
        {
            f.Clock.Advance(TimeSpan.FromMinutes(2));
            Assert.Equal("sync_timeout", (await f.Finished(c.Id)).FailureCode);
            Assert.Equal(2, f.Provider.Calls.Count);
        }
        finally { release.SetResult(); }
    }

    [Fact]
    public async Task FailedDisconnectReplacementDoesNotCancelOrInvalidate()
    {
        await using var f = await SyncFixture.Create();
        var entered = Signal(); var release = Signal();
        CancellationToken providerToken = default;
        f.Provider.Steps.Enqueue(async (_, _, ct) => { providerToken = ct; entered.SetResult(); await release.Task.WaitAsync(ct); return SyncFixture.Page([SyncFixture.Game("Y")]); });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await entered.Task;
        try
        {
            f.Files.FailCommit = true;
            Assert.Equal("storage_write_failed", (await Assert.ThrowsAsync<LibraryStoreException>(() => f.Coordinator.DisconnectAsync("a", default))).Code);
            Assert.False(providerToken.IsCancellationRequested);
            Assert.Equal(0, Assert.Single((await f.Store.ReadAsync(default)).Document.Bindings).Generation);
        }
        finally { f.Files.FailCommit = false; release.SetResult(); }
        Assert.Equal("succeeded", (await f.Finished(op.Id)).State);
    }

    [Fact]
    public async Task SameBindingReturnsSameOperationId()
    {
        await using var f = await SyncFixture.Create();
        var release = Signal();
        for (var i = 0; i < 8; i++) f.Provider.Steps.Enqueue(async (_, _, _) => { await release.Task; return SyncFixture.Page([]); });
        try
        {
            var operations = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => f.Coordinator.StartSyncAsync("a", default)));
            Assert.Single(operations.Select(o => o.Id).Distinct());
            await SyncFixture.Until(() => !f.Provider.Calls.IsEmpty);
            Assert.Single(f.Provider.Calls);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task OnlyTwoProvidersRunConcurrently()
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b"); await f.AddAccount("c");
        var release = Signal();
        for (var i = 0; i < 3; i++) f.Provider.Steps.Enqueue(async (_, _, ct) => { await release.Task.WaitAsync(ct); return SyncFixture.Page([]); });
        try
        {
            var a = await f.Coordinator.StartSyncAsync("a", default);
            var b = await f.Coordinator.StartSyncAsync("b", default);
            await SyncFixture.Until(() => f.Provider.Calls.Count >= 2);
            var c = await f.Coordinator.StartSyncAsync("c", default);
            Assert.Equal("running", f.Coordinator.GetOperation(a.Id)!.State);
            Assert.Equal("running", f.Coordinator.GetOperation(b.Id)!.State);
            Assert.Equal("pending", f.Coordinator.GetOperation(c.Id)!.State);
            Assert.Equal(2, f.Provider.Calls.Count);
            release.SetResult();
            Assert.Equal("succeeded", (await f.Finished(c.Id)).State);
            Assert.Equal("succeeded", (await f.Finished(a.Id)).State);
            Assert.Equal("succeeded", (await f.Finished(b.Id)).State);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task DifferentAccountCommitsDoNotClobber()
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b");
        var release = Signal();
        for (var i = 0; i < 2; i++) f.Provider.Steps.Enqueue(async (binding, _, _) => { await release.Task; return SyncFixture.Page([SyncFixture.Game(binding.AppAccountId)]); });
        var a = await f.Coordinator.StartSyncAsync("a", default);
        var b = await f.Coordinator.StartSyncAsync("b", default);
        await SyncFixture.Until(() => f.Provider.Calls.Count == 2);
        release.SetResult();
        Assert.Equal("succeeded", (await f.Finished(a.Id)).State);
        Assert.Equal("succeeded", (await f.Finished(b.Id)).State);
        Assert.Equal(new[] { "a", "b" }, (await f.Store.ReadAsync(default)).Document.Memberships.Select(m => m.Key.ProductId).Order());
    }

    [Theory]
    [InlineData("disconnect")]
    [InlineData("reconnect")]
    [InlineData("delete")]
    public async Task InvalidationAfterLastPageBeforeCommitWins(string change)
    {
        await using var f = await SyncFixture.Create();
        var atCommit = Signal(); var release = Signal();
        f.Provider.Steps.Enqueue((_, _, _) =>
        {
            f.GatedStore.BeforeNextUpdate = async () => { atCommit.SetResult(); await release.Task; };
            return Task.FromResult(SyncFixture.Page([SyncFixture.Game("Y")]));
        });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await atCommit.Task;
        try
        {
            if (change == "disconnect") await f.Coordinator.DisconnectAsync("a", default);
            if (change == "reconnect") await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with { Bindings = [SyncFixture.Binding() with { Generation = 1 }] }), default);
            if (change == "delete") f.Catalog.Accounts = [];
        }
        finally { release.SetResult(); }
        var final = await f.Finished(op.Id);
        Assert.NotEqual("succeeded", final.State);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task DisconnectKeepsCachedGamesAndIsIdempotent()
    {
        await using var f = await SyncFixture.Create();
        await f.Coordinator.DisconnectAsync("a", default);
        var first = (await f.Store.ReadAsync(default)).Document;
        await f.Coordinator.DisconnectAsync("a", default);
        var second = (await f.Store.ReadAsync(default)).Document;
        Assert.Equal(first.Revision, second.Revision);
        Assert.Equal(1, Assert.Single(second.Bindings).Generation);
        Assert.Equal(BindingState.Disconnected, Assert.Single(second.Bindings).State);
        Assert.Equal("disconnected", Assert.Single((await f.Coordinator.GetStatusAsync(default)).Accounts).Source);
        Assert.False(Assert.Single((await f.Coordinator.GetStatusAsync(default)).Accounts).CanSync);
        var projection = new LibraryProjectionService().Project(second, f.Catalog.Accounts);
        Assert.False(Assert.Single(Assert.Single(projection).Memberships).CanAutoSelect);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task RestartMarksInterruptedWithoutProviderCalls()
    {
        await using var f = await SyncFixture.Create();
        await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with { Health = [d.Health[0] with { ActiveOperationId = "old", LastAttemptAt = f.Clock.GetUtcNow() }] }), default);
        await using var restarted = new LibrarySyncCoordinator(f.Store, f.Catalog, [f.Provider], f.Clock);
        await restarted.StartAsync(default);
        var health = Assert.Single((await f.Store.ReadAsync(default)).Document.Health);
        Assert.Null(health.ActiveOperationId);
        Assert.Equal("sync_interrupted", health.LastFailureCode);
        Assert.Null(restarted.GetOperation("old"));
        Assert.Empty(f.Provider.Calls);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task Finished101EvictsOldest()
    {
        await using var f = await SyncFixture.Create();
        string? first = null;
        for (var i = 0; i < 101; i++)
        {
            f.Provider.Page(SyncFixture.Page([]));
            var op = await f.Coordinator.StartSyncAsync("a", default);
            first ??= op.Id;
            Assert.Equal("succeeded", (await f.Finished(op.Id)).State);
        }
        Assert.Null(f.Coordinator.GetOperation(first!));
        Assert.NotNull(Assert.Single((await f.Store.ReadAsync(default)).Document.Health).LastSuccessAt);
    }

    [Fact]
    public async Task ShutdownCancelsAndObservesAllWork()
    {
        await using var f = await SyncFixture.Create();
        var entered = Signal(); var release = Signal();
        var cancelled = false;
        f.Provider.Steps.Enqueue(async (_, _, ct) =>
        {
            using var registration = ct.Register(() => cancelled = true);
            entered.SetResult(); await release.Task;
            throw new InvalidOperationException("private vendor response");
        });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await entered.Task;
        var stop = f.Coordinator.StopAsync(default);
        try
        {
            await SyncFixture.Until(() => cancelled || stop.IsCompleted);
            Assert.True(cancelled);
            Assert.False(stop.IsCompleted);
        }
        finally { release.SetResult(); await stop; }
        Assert.Equal("cancelled", (await f.Finished(op.Id)).State);
        Assert.Equal("coordinator_stopped", (await Assert.ThrowsAsync<LibraryOperationException>(() => f.Coordinator.StartSyncAsync("a", default))).Code);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task RequestCancellationDoesNotCancelSharedWork()
    {
        await using var f = await SyncFixture.Create();
        var release = Signal();
        f.Provider.Steps.Enqueue(async (_, _, ct) => { await release.Task.WaitAsync(ct); return SyncFixture.Page([]); });
        using var request = new CancellationTokenSource();
        var op = await f.Coordinator.StartSyncAsync("a", request.Token);
        request.Cancel();
        var same = await f.Coordinator.StartSyncAsync("a", default);
        release.SetResult();
        Assert.Equal(op.Id, same.Id);
        Assert.Equal("succeeded", (await f.Finished(op.Id)).State);
    }
}
