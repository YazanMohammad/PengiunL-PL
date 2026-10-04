using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using PenguinLauncher.Models;

namespace PenguinLauncher.Services.Library;

public interface ILegacyStateReader
{
    Task<AppState> ReadAsync(CancellationToken cancellationToken);
}

public sealed class LegacyStateReadException(string code) : Exception("Stored profile data could not be read.")
{
    public string Code { get; } = code;
}

public sealed class LegacyStateReader : ILegacyStateReader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly string stateFilePath;

    public LegacyStateReader(string stateFilePath)
    {
        if (!Path.IsPathFullyQualified(stateFilePath))
            throw new ArgumentException("An absolute legacy state path is required.", nameof(stateFilePath));
        this.stateFilePath = Path.GetFullPath(stateFilePath);
    }

    public async Task<AppState> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string json;
        try
        {
            // File.Exists suppresses access errors, which must never look like deleted profiles.
            json = await File.ReadAllTextAsync(stateFilePath, cancellationToken);
        }
        catch (FileNotFoundException) { return new AppState(); }
        catch (DirectoryNotFoundException) { return new AppState(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new LegacyStateReadException("legacy_state_read_failed");
        }

        try
        {
            using var parsed = JsonDocument.Parse(json);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object ||
                parsed.RootElement.EnumerateObject().Count(p => p.Name.Equals("accounts", StringComparison.OrdinalIgnoreCase)) != 1)
                throw new LegacyStateReadException("legacy_state_corrupt");
            var state = JsonSerializer.Deserialize<AppState>(json, JsonOptions);
            Validate(state);
            return state!;
        }
        catch (JsonException)
        {
            throw new LegacyStateReadException("legacy_state_corrupt");
        }
    }

    private static void Validate(AppState? state)
    {
        static void Require([DoesNotReturnIf(false)] bool condition)
        {
            if (!condition) throw new LegacyStateReadException("legacy_state_corrupt");
        }

        Require(state is not null && state.Accounts is not null && state.Games is not null && state.GameAccountMappings is not null);
        var accountIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in state!.Accounts)
        {
            Require(account is not null && !string.IsNullOrWhiteSpace(account.Id) && account.DisplayName is not null
                && account.PlatformUserId is not null && Enum.IsDefined(account.Platform));
            Require(accountIds.Add(account!.Id));
        }
        foreach (var game in state.Games)
        {
            Require(game is not null && !string.IsNullOrWhiteSpace(game.Id) && !string.IsNullOrWhiteSpace(game.Name)
                && Enum.IsDefined(game.Platform) && game.InstallPath is not null && game.PlatformGameId is not null
                && game.AssociatedAccountIds is not null);
            Require(game!.AssociatedAccountIds.All(id => !string.IsNullOrWhiteSpace(id)));
        }
        Require(state.GameAccountMappings.All(mapping => mapping.Value is not null));
    }
}
