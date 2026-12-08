using PenguinLauncher.Services.LibrarySync;

namespace PenguinLauncher.Endpoints;

public static class LibraryEndpoints
{
    public static void MapLibraryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/libraries");
        group.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (OperationCanceledException) when (context.HttpContext.RequestAborted.IsCancellationRequested) { throw; }
            catch (LibrarySyncException ex) { return Results.UnprocessableEntity(new { error = ex.Message }); }
            catch (Exception) { return Results.Json(new { error = "Library operation failed. Please retry or authorize again." }, statusCode: 502); }
        });
        group.MapGet("/status", async (LibrarySyncService libraries, CancellationToken cancellationToken) =>
            Results.Ok(await libraries.GetStatusesAsync(cancellationToken)));
        group.MapGet("/{accountId}/link-info", async (string accountId, LibrarySyncService libraries) =>
            Results.Ok(await libraries.GetLinkInfoAsync(accountId)));
        group.MapPost("/{accountId}/link", async (string accountId, LinkLibraryRequest? request, LibrarySyncService libraries, CancellationToken cancellationToken) =>
            request is null || string.IsNullOrWhiteSpace(request.Credential)
                ? Results.BadRequest(new { error = "A platform authorization is required." })
                : Results.Ok(await libraries.LinkAsync(accountId, request.Credential, cancellationToken)));
        group.MapPost("/{accountId}/sync", async (string accountId, LibrarySyncService libraries, CancellationToken cancellationToken) =>
            Results.Ok(await libraries.SyncAsync(accountId, cancellationToken)));
        group.MapDelete("/{accountId}/link", async (string accountId, LibrarySyncService libraries, CancellationToken cancellationToken) =>
        {
            await libraries.UnlinkAsync(accountId, cancellationToken);
            return Results.Ok(new { success = true });
        });
    }
}

public sealed record LinkLibraryRequest(string Credential);
