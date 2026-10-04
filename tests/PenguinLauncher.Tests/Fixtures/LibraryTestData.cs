using PenguinLauncher.Models;

namespace PenguinLauncher.Tests.Fixtures;

public static class LibraryTestData
{
    public static Account Account(string id = "account-a", Platform platform = Platform.Epic) =>
        new(id, "Synthetic profile", platform, "synthetic-subject-" + id, false)
        {
            SessionBackupPath = "synthetic-backup",
            LastLogin = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc)
        };

    public static Game Game(string id = "epic-public-a", Platform platform = Platform.Epic,
        string platformGameId = "opaque-product-a") =>
        new(id, "Shared synthetic title", platform, "historical-install", "synthetic://launch",
            "synthetic-cover", "synthetic-background", ["account-a", "account-b"], true)
        {
            PlatformGameId = platformGameId
        };

    public static AppState LegacyState() => new()
    {
        Games = [Game()],
        Accounts = [Account(), Account("account-b"), Account("mapped-only")],
        GameAccountMappings = new() { ["epic-public-a"] = "mapped-only" }
    };
}
