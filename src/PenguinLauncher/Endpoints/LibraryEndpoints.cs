using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;

namespace PenguinLauncher.Endpoints;

public static class LibraryEndpoints
{
    public static void MapLibraryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/library");
        group.MapGet("/status", async (LibrarySyncCoordinator coordinator, CancellationToken ct) =>
        {
            try { return Results.Ok(await coordinator.GetStatusAsync(ct)); }
            catch (Exception error) { return Failure(error); }
        });
        group.MapGet("/accounts", async (IStoredAccountCatalog catalog, CancellationToken ct) =>
        {
            try { return Results.Ok((await catalog.ReadAsync(ct)).Select(a => a with { SessionBackupPath = null })); }
            catch (Exception error) { return Failure(error); }
        });
        group.MapPost("/accounts/{accountId}/sync", async (string accountId, LibrarySyncCoordinator coordinator, CancellationToken ct) =>
        {
            try
            {
                var operation = await coordinator.StartSyncAsync(accountId, ct);
                return Results.Accepted($"/api/library/operations/{operation.Id}", operation);
            }
            catch (Exception error) { return Failure(error); }
        });
        group.MapGet("/operations/{operationId}", (string operationId, LibrarySyncCoordinator coordinator) =>
        {
            var operation = coordinator.GetOperation(operationId);
            return operation is null
                ? Results.Json(new LibraryError("operation_not_found", "Library operation was not found."), statusCode: 404)
                : Results.Ok(operation);
        });
        group.MapPost("/accounts/{accountId}/disconnect", async (string accountId, LibrarySyncCoordinator coordinator, CancellationToken ct) =>
        {
            try
            {
                await coordinator.DisconnectAsync(accountId, ct);
                return Results.Ok(new { success = true });
            }
            catch (Exception error) { return Failure(error); }
        });
    }

    // This boundary owns new failures so the legacy global Exception.Message
    // handler cannot serialize storage or provider details.
    internal static IResult Failure(Exception error) => error switch
    {
        LibraryProjectionException projection => Results.Json(projection.Error, statusCode: 500),
        LibraryOperationException { Code: "account_not_found" } => Results.Json(new LibraryError("account_not_found", "Stored account was not found."), statusCode: 404),
        LibraryOperationException { Code: "provider_unavailable" } => Results.Json(new LibraryError("provider_unavailable", "Library provider is unavailable."), statusCode: 409),
        LibraryOperationException { Code: "connection_required" } => Results.Json(new LibraryError("connection_required", "A library connection is required."), statusCode: 409),
        LibraryOperationException { Code: "sync_draining" } => Results.Json(new LibraryError("sync_draining", "Previous library refresh is still stopping."), statusCode: 409),
        LibraryOperationException { Code: "coordinator_stopped" } => Results.Json(new LibraryError("coordinator_stopped", "Library refresh is unavailable."), statusCode: 409),
        LibraryStoreException => Results.Json(new LibraryError("library_storage_failed", "Library storage could not be accessed."), statusCode: 500),
        LegacyStateReadException => Results.Json(new LibraryError("stored_profiles_unavailable", "Stored profiles could not be read."), statusCode: 500),
        _ => Results.Json(new LibraryError("library_failed", "Library operation failed."), statusCode: 500)
    };
}
