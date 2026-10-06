using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Endpoints;

public class LibraryAccountDeletionTests
{
    [Theory]
    [InlineData("a", "a")]
    [InlineData("A", "A")]
    public async Task DeletionInvalidatesBeforeProfileRemoval(string routeId, string bindingAccountId)
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Bindings = d.Bindings.Select(b => b with { AppAccountId = bindingAccountId }).ToImmutableArray(),
            Memberships = d.Memberships.Select(m => m with { AppAccountId = bindingAccountId }).ToImmutableArray()
        }), default);
        var pageEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finalPage = new TaskCompletionSource<LibraryPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var removeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var removeRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Provider.Steps.Enqueue((_, _, _) => { pageEntered.SetResult(); return finalPage.Task; });
        f.Swapper.Remove = async id => { Assert.Equal("a", id); removeEntered.SetResult(); return await removeRelease.Task; };
        try
        {
            var sync = await f.Client.PostAsync("/api/library/accounts/a/sync", null);
            Assert.Equal(HttpStatusCode.Accepted, sync.StatusCode);
            var id = (await sync.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
            await pageEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var deletion = f.Client.DeleteAsync($"/api/accounts/{routeId}");
            await removeEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var document = (await f.Store.ReadAsync(default)).Document;
            Assert.All(document.Bindings, b => Assert.Equal(BindingState.Disconnected, b.State));
            Assert.Equal([1L, 5L], document.Bindings.Select(b => b.Generation));
            finalPage.SetResult(LibraryApiFixture.FinalPage);
            Assert.Equal("cancelled", (await f.FinishedAsync(id)).State);
            Assert.Equal("old", Assert.Single((await f.Store.ReadAsync(default)).Document.Memberships).Key.ProductId);
            removeRelease.SetResult(true);
            Assert.Equal(HttpStatusCode.OK, (await deletion).StatusCode);
            Assert.Equal(1, f.Swapper.RemovalCalls);
            Assert.Equal(0, f.Swapper.ForbiddenCalls);
        }
        finally { finalPage.TrySetResult(LibraryApiFixture.FinalPage); removeRelease.TrySetResult(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedProfileDeletionKeepsSyncDisabled(bool throws)
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        f.Swapper.Remove = _ => throws ? throw new InvalidOperationException("synthetic-secret-canary") : Task.FromResult(false);
        var response = await f.Client.DeleteAsync("/api/accounts/a");
        await LibraryEndpointsTests.AssertError(response, HttpStatusCode.UnprocessableEntity, "profile_deletion_failed");
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("refresh remains disabled", body);
        Assert.DoesNotContain("synthetic-secret-canary", body);
        var document = (await f.Store.ReadAsync(default)).Document;
        Assert.All(document.Bindings, b => Assert.Equal(BindingState.Disconnected, b.State));
        Assert.Single(document.Memberships);
        await LibraryEndpointsTests.AssertError(await f.Client.PostAsync("/api/library/accounts/a/sync", null), HttpStatusCode.Conflict, "connection_required");
        Assert.Equal(f.LegacyBytes, await File.ReadAllBytesAsync(f.LegacyPath));
    }

    [Fact]
    public async Task UnknownDeletionIsPassive404()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        var response = await f.Client.DeleteAsync("/api/accounts/missing");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, f.Swapper.RemovalCalls);
        Assert.Equal(0, f.Swapper.ForbiddenCalls);
        Assert.All((await f.Store.ReadAsync(default)).Document.Bindings, b => Assert.Equal(BindingState.Connected, b.State));
    }

    [Fact]
    public async Task FailedInvalidationNeverRemovesProfile()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        f.GatedStore.BeforeNextUpdate = () => throw new LibraryStoreException("storage_write_failed");
        await LibraryEndpointsTests.AssertError(await f.Client.DeleteAsync("/api/accounts/a"), HttpStatusCode.InternalServerError, "library_storage_failed");
        Assert.Equal(0, f.Swapper.RemovalCalls);
        Assert.All((await f.Store.ReadAsync(default)).Document.Bindings, b => Assert.Equal(BindingState.Connected, b.State));
    }

    [Fact]
    public async Task SyncErrorCannotExposeSecretCanary()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        f.GatedStore.BeforeNextUpdate = () => throw new InvalidOperationException("synthetic-secret-canary " + LibraryApiFixture.Token);
        var response = await f.Client.PostAsync("/api/library/accounts/a/sync", null);
        await LibraryEndpointsTests.AssertError(response, HttpStatusCode.InternalServerError, "library_failed");
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("synthetic-secret-canary", body);
        Assert.DoesNotContain(LibraryApiFixture.Token, body);
        Assert.Empty(f.Provider.Calls);
    }

    [Theory]
    [InlineData("/api/library/status")]
    [InlineData("/api/library/accounts")]
    [InlineData("/api/games/")]
    [InlineData("/api/games/?rescan=true")]
    [InlineData("/api/games/scan")]
    [InlineData("/api/accounts/a")]
    public async Task StoredProfileFailureIsSafeAtActualHandlers(string route)
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        await File.WriteAllTextAsync(f.LegacyPath, "{ synthetic-secret-canary " + LibraryApiFixture.Token);
        var response = route == "/api/games/scan" ? await f.Client.PostAsync(route, null)
            : route == "/api/accounts/a" ? await f.Client.DeleteAsync(route) : await f.Client.GetAsync(route);
        await LibraryEndpointsTests.AssertError(response, HttpStatusCode.InternalServerError, "stored_profiles_unavailable");
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("synthetic-secret-canary", body);
        Assert.DoesNotContain(LibraryApiFixture.Token, body);
        Assert.Empty(f.Provider.Calls);
        Assert.Equal(0, f.Scanner.Calls);
        Assert.Equal(0, f.Swapper.ForbiddenCalls);
        Assert.Equal(0, f.Swapper.RemovalCalls);
    }
}
