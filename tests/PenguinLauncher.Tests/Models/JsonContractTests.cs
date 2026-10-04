using System.Text.Json;
using System.Text.Json.Serialization;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using Xunit;

namespace PenguinLauncher.Tests.Models;

// DTO contracts with explicit web serialization options; these do not verify Program.Main wiring.
public class JsonContractTests
{
    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    [Fact]
    public void Game_DtoContract_UsesCamelCaseAndStringPlatform()
    {
        var game = new Game("game-a", "Synthetic game", Platform.Steam, "synthetic-install",
            null, null, null, ["account-a"], IsInstalled: true)
        {
            PlatformGameId = "42"
        };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(game, CreateOptions()));
        var root = json.RootElement;

        Assert.Equal("Steam", root.GetProperty("platform").GetString());
        Assert.Equal("account-a", Assert.Single(root.GetProperty("associatedAccountIds").EnumerateArray()).GetString());
        Assert.Equal("42", root.GetProperty("platformGameId").GetString());
        Assert.True(root.GetProperty("isInstalled").GetBoolean());
        Assert.Equal("game-a", root.GetProperty("id").GetString());
        Assert.Equal("Synthetic game", root.GetProperty("name").GetString());
        Assert.Equal("synthetic-install", root.GetProperty("installPath").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("launchUri").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("coverImageUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("backgroundImageUrl").ValueKind);
        Assert.Equal("Installed", root.GetProperty("installationStatus").GetString());
        Assert.Empty(root.GetProperty("memberships").EnumerateArray());
        Assert.True(root.GetProperty("canPlay").GetBoolean());
        Assert.False(root.GetProperty("canInstall").GetBoolean());
    }

    [Fact]
    public void LegacyUninstalledGame_DefaultsToKnownNotInstalledWithoutActions()
    {
        var game = new Game("game-a", "Synthetic game", Platform.Steam, "", null, null, null, [], false);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(game, CreateOptions()));

        Assert.Equal("NotInstalled", json.RootElement.GetProperty("installationStatus").GetString());
        Assert.False(json.RootElement.GetProperty("isInstalled").GetBoolean());
        Assert.False(json.RootElement.GetProperty("canPlay").GetBoolean());
        Assert.False(json.RootElement.GetProperty("canInstall").GetBoolean());
        Assert.Empty(game.Memberships);
    }

    [Fact]
    public void ProjectedLegacyIdentityPreservesOriginalPlatformMetadata()
    {
        var document = LibraryDocument.Empty with
        {
            Games = [new(new(Platform.Epic, "legacy:epic-public"), "epic-public", "Synthetic game",
                "cover", "background", "synthetic://launch", false) { PlatformGameId = "original-platform-id" }]
        };
        var game = Assert.Single(new LibraryProjectionService().Project(document, []));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(game, CreateOptions()));

        Assert.Equal("epic-public", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("original-platform-id", json.RootElement.GetProperty("platformGameId").GetString());
        Assert.Equal("Unknown", json.RootElement.GetProperty("installationStatus").GetString());
        Assert.Equal("cover", json.RootElement.GetProperty("coverImageUrl").GetString());
        Assert.Equal("background", json.RootElement.GetProperty("backgroundImageUrl").GetString());
        Assert.Equal("synthetic://launch", json.RootElement.GetProperty("launchUri").GetString());
    }

    [Fact]
    public void MembershipDtoUsesCamelCaseAndEvidenceStrings()
    {
        var game = new Game("public", "Synthetic game", Platform.Steam, "", null, null, null, ["a"], false)
        {
            Memberships = [new("a", MembershipEvidence.LocalLibraryCache,
                new(2026, 10, 5, 0, 0, 0, TimeSpan.Zero), true, false)]
        };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(game, CreateOptions()));
        var membership = Assert.Single(json.RootElement.GetProperty("memberships").EnumerateArray());

        Assert.Equal("a", membership.GetProperty("accountId").GetString());
        Assert.Equal("LocalLibraryCache", membership.GetProperty("evidence").GetString());
        Assert.Equal("2026-10-05T00:00:00+00:00", membership.GetProperty("observedAt").GetString());
        Assert.True(membership.GetProperty("isStale").GetBoolean());
        Assert.False(membership.GetProperty("canAutoSelect").GetBoolean());
    }

    [Fact]
    public void LegacyGameJsonWithoutAdditiveFieldsStillDeserializes()
    {
        var game = JsonSerializer.Deserialize<Game>(
            """{"id":"public","name":"Synthetic game","platform":"Steam","installPath":"synthetic-install","launchUri":null,"coverImageUrl":null,"backgroundImageUrl":null,"associatedAccountIds":[],"isInstalled":true,"platformGameId":"42"}""",
            CreateOptions());

        Assert.NotNull(game);
        Assert.Equal("42", game.PlatformGameId);
        Assert.Equal(InstallationStatus.Installed, game.InstallationStatus);
        Assert.Empty(game.Memberships);
        Assert.True(game.CanPlay);
        Assert.False(game.CanInstall);
    }

    [Theory]
    [InlineData(true, false, "NotInstalled")]
    [InlineData(false, true, "Installed")]
    public void LegacyObjectInitializerUsesFinalInstallationState(bool initial, bool final, string status)
    {
        var game = new Game("public", "Synthetic game", Platform.Epic, "synthetic-path",
            null, null, null, [], initial)
        { IsInstalled = final };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(game, CreateOptions()));

        Assert.Equal(final, json.RootElement.GetProperty("isInstalled").GetBoolean());
        Assert.Equal(status, json.RootElement.GetProperty("installationStatus").GetString());
        Assert.Equal(final, json.RootElement.GetProperty("canPlay").GetBoolean());
    }

    [Theory]
    [InlineData("", null, "synthetic-path", null, true)]
    [InlineData("", null, "", "synthetic://launch", true)]
    [InlineData("synthetic-path", null, "", null, false)]
    [InlineData("", "synthetic://launch", "", null, false)]
    public void LegacyObjectInitializerUsesFinalLaunchMetadata(string initialPath, string? initialUri,
        string finalPath, string? finalUri, bool canPlay)
    {
        var game = new Game("public", "Synthetic game", Platform.Steam, initialPath,
            initialUri, null, null, [])
        { InstallPath = finalPath, LaunchUri = finalUri };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(game, CreateOptions()));

        Assert.Equal(canPlay, json.RootElement.GetProperty("canPlay").GetBoolean());
    }

    [Theory]
    [InlineData(true, false, "NotInstalled")]
    [InlineData(false, true, "Installed")]
    public void LegacyRecordCopyUsesCurrentInstallationState(bool initial, bool final, string status)
    {
        var original = new Game("public", "Synthetic game", Platform.Steam, "synthetic-path",
            null, null, null, [], initial);
        var copy = original with { IsInstalled = final };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(copy, CreateOptions()));

        Assert.Equal(final, json.RootElement.GetProperty("isInstalled").GetBoolean());
        Assert.Equal(status, json.RootElement.GetProperty("installationStatus").GetString());
        Assert.Equal(final, json.RootElement.GetProperty("canPlay").GetBoolean());
        Assert.Equal(initial, original.IsInstalled);
    }

    [Theory]
    [InlineData("", null, "synthetic-path", null, true)]
    [InlineData("", null, "", "synthetic://launch", true)]
    [InlineData("synthetic-path", null, "", null, false)]
    [InlineData("", "synthetic://launch", "", null, false)]
    public void LegacyRecordCopyUsesCurrentLaunchMetadata(string initialPath, string? initialUri,
        string finalPath, string? finalUri, bool canPlay)
    {
        var original = new Game("public", "Synthetic game", Platform.Steam, initialPath,
            initialUri, null, null, []);
        var copy = original with { InstallPath = finalPath, LaunchUri = finalUri };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(copy, CreateOptions()));

        Assert.Equal(canPlay, json.RootElement.GetProperty("canPlay").GetBoolean());
    }

    [Fact]
    public void ExplicitProjectionOverridesSurviveRecordCopyAndJsonRoundTrip()
    {
        var document = LibraryDocument.Empty with
        {
            Games = [new(new(Platform.Steam, "product"), "public", "Synthetic game", null, null,
                "synthetic://launch", true)]
        };
        var projected = Assert.Single(new LibraryProjectionService().Project(document, []));
        var copy = projected with { IsInstalled = true, InstallPath = "synthetic-path" };
        var restored = JsonSerializer.Deserialize<Game>(JsonSerializer.Serialize(copy, CreateOptions()), CreateOptions());

        Assert.NotNull(restored);
        Assert.Equal(InstallationStatus.Unknown, restored.InstallationStatus);
        Assert.False(restored.CanPlay);
        Assert.False(restored.CanInstall);
    }

    [Fact]
    public void LaunchRequest_DtoContract_SerializesIdentifiers()
    {
        var request = new LaunchRequest("game-a", "account-a");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(request, CreateOptions()));

        Assert.Equal("game-a", json.RootElement.GetProperty("gameId").GetString());
        Assert.Equal("account-a", json.RootElement.GetProperty("accountId").GetString());
    }

    [Fact]
    public void LaunchRequest_DtoContract_DeserializesCamelCaseIdentifiers()
    {
        var request = JsonSerializer.Deserialize<LaunchRequest>(
            """{"gameId":"game-a","accountId":"account-a"}""", CreateOptions());

        Assert.NotNull(request);
        Assert.Equal("game-a", request.GameId);
        Assert.Equal("account-a", request.AccountId);
    }

    [Fact]
    public void LaunchResult_DtoContract_SerializesOutcome()
    {
        var result = new LaunchResult(true, "synthetic launch", false);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result, CreateOptions()));

        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("synthetic launch", json.RootElement.GetProperty("message").GetString());
        Assert.False(json.RootElement.GetProperty("accountSwapped").GetBoolean());
    }
}
