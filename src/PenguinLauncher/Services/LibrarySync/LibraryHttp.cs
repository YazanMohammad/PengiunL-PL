using System.Net.Http.Headers;
using System.Text.Json;

namespace PenguinLauncher.Services.LibrarySync;

internal static class LibraryHttp
{
    internal const string Failure = "The platform library could not be verified. Check the linked account, authorize again, and retry.";

    internal static async Task<JsonDocument> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        {
            try
            {
                using var response = await http.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode) throw new LibrarySyncException(Failure);
                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                if (content.Length > 16 * 1024 * 1024) throw new LibrarySyncException(Failure);
                var document = JsonDocument.Parse(content);
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    document.RootElement.TryGetProperty("errorCode", out _) ||
                    document.RootElement.TryGetProperty("errors", out var errors) &&
                    errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
                {
                    document.Dispose();
                    throw new LibrarySyncException(Failure);
                }
                return document;
            }
            catch (HttpRequestException) { throw new LibrarySyncException(Failure); }
            catch (JsonException) { throw new LibrarySyncException(Failure); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { throw new LibrarySyncException("The platform request timed out. Please retry."); }
        }
    }

    internal static HttpRequestMessage Get(string url, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    internal static JsonElement Required(JsonElement element, string property, JsonValueKind kind)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value) || value.ValueKind != kind)
            throw new LibrarySyncException(Failure);
        return value;
    }

    internal static string Text(JsonElement element, string property)
    {
        var value = Required(element, property, JsonValueKind.String).GetString();
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096) throw new LibrarySyncException(Failure);
        return value;
    }

    internal static string? OptionalText(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return Text(element, property);
    }

    internal static void Match(string actual, string expected)
    {
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new LibrarySyncException("The authorization belongs to a different platform account.");
    }
}
