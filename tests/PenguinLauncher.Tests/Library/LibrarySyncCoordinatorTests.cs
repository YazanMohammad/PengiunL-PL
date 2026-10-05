using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public sealed class LibrarySyncCoordinatorTests
{
    [Fact]
    public async Task Exactly100000ProductsAreCommittedWithoutTruncation()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Page(SyncFixture.Page(System.Collections.Immutable.ImmutableArray.CreateRange(Enumerable.Range(0, 100000).Select(i => SyncFixture.Game(i.ToString())))));
        Assert.Equal("succeeded", (await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id)).State);
        Assert.Equal(100000, (await f.Store.ReadAsync(default)).Document.Memberships.Length);
    }

    [Theory]
    [InlineData("unknown", "account_not_found")]
    [InlineData("unsupported", "provider_unavailable")]
    [InlineData("disconnected", "connection_required")]
    [InlineData("wrong_provider", "provider_unavailable")]
    public async Task ExpectedAdmissionRejectionsAreTypedAndDoNotFetch(string kind, string code)
    {
        await using var f = await SyncFixture.Create();
        if (kind == "unsupported") f.Catalog.Accounts = [f.Catalog.Accounts[0] with { Platform = Platform.Steam }];
        if (kind == "disconnected") await f.Coordinator.DisconnectAsync("a", default);
        if (kind == "wrong_provider") await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with { Bindings = [SyncFixture.Binding() with { ProviderId = "absent" }] }), default);
        Assert.Equal(code, (await Assert.ThrowsAsync<LibraryOperationException>(() => f.Coordinator.StartSyncAsync(kind == "unknown" ? "missing" : "a", default))).Code);
        Assert.Empty(f.Provider.Calls);
    }

    [Fact]
    public async Task CompleteEmptyLibraryRemovesOnlyItsOwner()
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b");
        await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Memberships = d.Memberships.Add(d.Memberships[0] with { AppAccountId = "b", BindingId = "binding-b" }),
            Installations = [new(SyncFixture.Game("X").Key, "synthetic-path", InstallationStatus.Installed, f.Clock.GetUtcNow(), false)]
        }), default);
        f.Provider.Page(SyncFixture.Page([]));
        Assert.Equal("succeeded", (await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id)).State);
        var d = (await f.Store.ReadAsync(default)).Document;
        Assert.Equal("b", Assert.Single(d.Memberships).AppAccountId);
        Assert.Single(d.Installations);
        Assert.Single(d.Games);
    }

    [Fact]
    public async Task FailedReplacementCannotReportSuccessOrLoseLastGood()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Steps.Enqueue((_, _, _) => { f.Files.FailCommit = true; return Task.FromResult(SyncFixture.Page([SyncFixture.Game("Y")])); });
        var final = await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id);
        Assert.Equal("failed", final.State);
        Assert.Equal("storage_write_failed", final.FailureCode);
        await f.AssertLastGood();
        var status = Assert.Single((await f.Coordinator.GetStatusAsync(default)).Accounts);
        Assert.Equal("refresh_failed", status.Source);
        Assert.Equal("storage_write_failed", status.FailureCode);
    }

    [Fact]
    public async Task RetryBudgetIsSharedAcrossPages()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Fail("rate_limited", true, TimeSpan.Zero);
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Y")], "next", false));
        f.Provider.Fail("rate_limited", true, TimeSpan.Zero);
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Z")], "third", false));
        f.Provider.Fail("rate_limited", true, TimeSpan.Zero);
        f.Provider.Page(SyncFixture.Page([]));
        var final = await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id);
        Assert.Equal("failed", final.State);
        Assert.Equal(5, f.Provider.Calls.Count);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task RetryAfterBeyondBudgetStopsAtTwoMinutes()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Fail("rate_limited", true, TimeSpan.FromMinutes(5));
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await SyncFixture.Until(() => !f.Provider.Calls.IsEmpty);
        await SyncFixture.Until(() => f.Clock.HasTimerDueAt(op.StartedAt.AddMinutes(2)));
        f.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("sync_timeout", (await f.Finished(op.Id)).FailureCode);
        Assert.Single(f.Provider.Calls);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task ProviderExceptionCannotPublishRawResponseAsCode()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Fail("Bearer private vendor response");
        var final = await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id);
        Assert.Equal("provider_failed", final.FailureCode);
        Assert.DoesNotContain("private", await File.ReadAllTextAsync(Path.Combine(f.Directory.RootPath, "library-v1.json")));
        await f.AssertLastGood();
    }

    [Fact]
    public async Task CompleteTwoPagesCommitBothGames()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Y")], "next", false));
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Z") with { Name = " " }]));
        var final = await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id);
        Assert.Equal("succeeded", final.State);
        var d = (await f.Store.ReadAsync(default)).Document;
        Assert.Equal(new[] { "Y", "Z" }, d.Memberships.Select(m => m.Key.ProductId).Order());
        Assert.Equal("platform-Y", d.Games.Single(g => g.Key.ProductId == "Y").PlatformGameId);
    }

    [Theory]
    [InlineData("subject", "subject_mismatch")]
    [InlineData("cursor", "pagination_invalid")]
    [InlineData("duplicate", "product_conflict")]
    [InlineData("null_title", "page_invalid")]
    [InlineData("partial", "incomplete_snapshot")]
    [InlineData("complete_cursor", "pagination_invalid")]
    [InlineData("revision", "revision_changed")]
    [InlineData("default_products", "page_invalid")]
    [InlineData("negative_bytes", "page_invalid")]
    [InlineData("oversize", "page_too_large")]
    [InlineData("products", "product_limit")]
    public async Task InvalidPagesKeepPriorMembership(string kind, string code)
    {
        await using var f = await SyncFixture.Create();
        var page = SyncFixture.Page([SyncFixture.Game("Y")]);
        switch (kind)
        {
            case "subject": page = page with { AuthenticatedSubject = "other" }; break;
            case "cursor": f.Provider.Page(page with { NextCursor = "again", IsComplete = false }); page = page with { NextCursor = "again", IsComplete = false }; break;
            case "duplicate": f.Provider.Page(page with { NextCursor = "next", IsComplete = false }); page = page with { Products = [SyncFixture.Game("Y") with { Name = "Conflict" }] }; break;
            case "null_title": page = page with { Products = [SyncFixture.Game("Y") with { Name = null! }] }; break;
            case "partial": page = page with { IsComplete = false }; break;
            case "complete_cursor": page = page with { NextCursor = "next" }; break;
            case "revision": f.Provider.Page(page with { NextCursor = "next", IsComplete = false }); page = page with { SourceRevision = "changed" }; break;
            case "default_products": page = page with { Products = default }; break;
            case "negative_bytes": page = page with { ParsedBytes = -1 }; break;
            case "oversize": page = page with { ParsedBytes = 10485761 }; break;
            case "products": page = page with { Products = System.Collections.Immutable.ImmutableArray.CreateRange(Enumerable.Range(0, 100001).Select(i => SyncFixture.Game(i.ToString()))) }; break;
        }
        f.Provider.Page(page);
        var final = await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id);
        Assert.Equal("failed", final.State);
        Assert.Equal(code, final.FailureCode);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task ExactPageByteBoundaryAllowed()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Y")]) with { ParsedBytes = 10485760 });
        Assert.Equal("succeeded", (await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id)).State);
    }

    [Fact]
    public async Task AccountReadFailureDoesNotCommitOrDelete()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Steps.Enqueue((_, _, _) => { f.Catalog.FailRead = true; return Task.FromResult(SyncFixture.Page([SyncFixture.Game("Y")])); });
        var final = await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id);
        Assert.Equal("failed", final.State);
        Assert.Equal("legacy_state_corrupt", final.FailureCode);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task RetryAfterHonoredWithinTwoMinuteBudget()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Fail("rate_limited", true, TimeSpan.FromSeconds(90));
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("Y")]));
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await SyncFixture.Until(() => f.Clock.HasTimerDueAt(op.StartedAt.AddSeconds(90)) || f.Coordinator.GetOperation(op.Id)!.FinishedAt != null);
        f.Clock.Advance(TimeSpan.FromSeconds(89));
        Assert.Single(f.Provider.Calls);
        f.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("succeeded", (await f.Finished(op.Id)).State);
        Assert.Equal(2, f.Provider.Calls.Count);
    }

    [Fact]
    public async Task ThirdTransientFailureStops()
    {
        await using var f = await SyncFixture.Create();
        for (var i = 0; i < 3; i++) f.Provider.Fail("rate_limited", true);
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await SyncFixture.Until(() => f.Clock.HasTimerDueAt(op.StartedAt.AddMilliseconds(250)) || f.Coordinator.GetOperation(op.Id)!.FinishedAt != null);
        f.Clock.Advance(TimeSpan.FromMilliseconds(250));
        await SyncFixture.Until(() => f.Clock.HasTimerDueAt(op.StartedAt.AddMilliseconds(750)) || f.Coordinator.GetOperation(op.Id)!.FinishedAt != null);
        f.Clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal("rate_limited", (await f.Finished(op.Id)).FailureCode);
        Assert.Equal(3, f.Provider.Calls.Count);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task ThirtySecondCallDeadlineCancels()
    {
        await using var f = await SyncFixture.Create();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cleanup = new CancellationTokenSource();
        var cancelled = false;
        f.Provider.Steps.Enqueue(async (_, _, ct) =>
        {
            entered.SetResult();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, cleanup.Token);
            try { await Task.Delay(Timeout.Infinite, linked.Token); }
            catch (OperationCanceledException) { cancelled = ct.IsCancellationRequested; throw; }
            return SyncFixture.Page([]);
        });
        var op = await f.Coordinator.StartSyncAsync("a", default);
        await entered.Task;
        f.Clock.Advance(TimeSpan.FromSeconds(30));
        try
        {
            var final = await f.Finished(op.Id);
            Assert.Equal("provider_timeout", final.FailureCode);
            await SyncFixture.Until(() => cancelled);
            await f.AssertLastGood();
        }
        finally { cleanup.Cancel(); }
    }

    [Fact]
    public async Task AuthenticationFailureDoesNotRetry()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Fail("authentication_required", true);
        var final = await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id);
        Assert.Equal("authentication_required", final.FailureCode);
        Assert.Single(f.Provider.Calls);
        await f.AssertLastGood();
    }

    [Fact]
    public async Task PartialSecondPageCannotReplaceLastGoodSnapshot()
    {
        await using var fixture = await SyncFixture.Create();
        fixture.Provider.Page(SyncFixture.Page([SyncFixture.Game("Y")], "next", false));
        fixture.Provider.Fail("provider_unavailable");
        var operation = await fixture.Coordinator.StartSyncAsync("a", default);
        var final = await fixture.Finished(operation.Id);
        Assert.Equal("failed", final.State);
        Assert.Equal("provider_unavailable", final.FailureCode);
        await fixture.AssertLastGood();
        Assert.Equal(new string?[] { null, "next" }, fixture.Provider.Calls.Select(c => c.Cursor));
    }
}

internal sealed class SyncFixture : IAsyncDisposable
{
    public TemporaryDirectory Directory { get; } = new();
    public ManualLibraryTimeProvider Clock { get; } = new();
    public FaultingLibraryFileSystem Files { get; } = new();
    public SyntheticAccountCatalog Catalog { get; } = new();
    public ScriptedLibraryProvider Provider { get; } = new();
    public LibrarySnapshotStore Store { get; }
    public GatedLibraryStore GatedStore { get; }
    public LibrarySyncCoordinator Coordinator { get; private set; } = null!;
    public static LibraryBinding Binding(string id = "a") => new("binding-" + id, id, Platform.Epic, "synthetic", "subject", 0, BindingState.Connected);
    public static LibraryGame Game(string id) => new(new(Platform.Epic, id), "public-" + id, "Synthetic", null, null, null, false) { PlatformGameId = "platform-" + id };
    public static LibraryPage Page(System.Collections.Immutable.ImmutableArray<LibraryGame> games, string? cursor = null, bool complete = true) => new("subject", games, cursor, complete, "revision", 100);
    private SyncFixture()
    {
        Store = new(Directory.RootPath, Files, Clock);
        GatedStore = new(Store);
    }
    public static async Task<SyncFixture> Create()
    {
        var f = new SyncFixture();
        await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Games = [Game("X")],
            Bindings = [Binding()],
            Memberships = [new(Game("X").Key, "a", "binding-a", "subject", MembershipEvidence.AuthenticatedLibrary, f.Clock.GetUtcNow(), "old")],
            Health = [new("binding-a", null, null, f.Clock.GetUtcNow(), null)]
        }), default);
        f.Coordinator = new(f.GatedStore, f.Catalog, [f.Provider], f.Clock);
        await f.Coordinator.StartAsync(default);
        return f;
    }
    public async Task<LibraryOperation> Finished(string id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            var operation = Coordinator.GetOperation(id)!;
            if (operation.FinishedAt is not null) return operation;
            await Task.Yield();
        }
    }
    public static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) { timeout.Token.ThrowIfCancellationRequested(); await Task.Yield(); }
    }
    public async Task AddAccount(string id)
    {
        Catalog.Accounts = Catalog.Accounts.Add(new(id, "Synthetic", Platform.Epic, "subject", false));
        await Store.UpdateAsync((d, _) => ValueTask.FromResult(d with { Bindings = d.Bindings.Add(Binding(id)) }), default);
    }
    public async Task AssertLastGood()
    {
        await using var fresh = new LibrarySnapshotStore(Directory.RootPath, new LibraryFileSystem(), Clock);
        var d = (await fresh.ReadAsync(default)).Document;
        Assert.Equal("X", Assert.Single(d.Memberships).Key.ProductId);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), Assert.Single(d.Health).LastSuccessAt);
        Assert.DoesNotContain(d.Games, g => g.Key.ProductId == "Y");
    }
    public async ValueTask DisposeAsync() { await Coordinator.DisposeAsync(); await Store.DisposeAsync(); Directory.Dispose(); }
}
