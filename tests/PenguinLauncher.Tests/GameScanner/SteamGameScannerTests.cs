using Microsoft.Extensions.Logging.Abstractions;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.GameScanner;

public class SteamGameScannerTests
{
    // Synthetic account and app IDs; these fixtures never use real Steam data.
    private const string AccountA = "steam_76561197960265829";
    private const string AccountB = "steam_76561197960265930";
    private const string AppId = "99001001";

    [Fact]
    public async Task ScanAsync_InstalledGameWithoutAccountEvidence_RemainsUnassociated()
    {
        using var tree = new SteamTree();
        tree.KnownAccounts();
        tree.Manifest(AppId);

        var game = Assert.Single(await tree.Scanner.ScanAsync());

        Assert.Equal($"steam_{AppId}", game.Id);
        Assert.True(game.IsInstalled);
        Assert.Empty(game.AssociatedAccountIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScanAsync_SharedHistory_RetainsBothAccountsEvenIfOnlyOneHasATicket(bool installed)
    {
        using var tree = new SteamTree();
        tree.KnownAccounts();
        tree.LocalConfig("101", $"\"{AppId}\" {{ \"LastPlayed\" \"123\" }}", $"\"{AppId}\" \"synthetic-ticket\"");
        tree.LocalConfig("202", $"\"{AppId}\" {{ \"LastPlayed\" \"456\" }}");
        if (installed) tree.Manifest(AppId, AccountA["steam_".Length..]);

        var game = Assert.Single(await tree.Scanner.ScanAsync());

        Assert.Equal(installed, game.IsInstalled);
        Assert.Equal(new[] { AccountA, AccountB }, game.AssociatedAccountIds.OrderBy(id => id));
    }

    [Fact]
    public async Task ScanAsync_History_UsesImmediateAppChildrenNotNestedTelemetry()
    {
        using var tree = new SteamTree();
        tree.LocalConfig("101", $$"""
            "{{AppId}}"
            {
                "LastPlayed" "99007777"
                "Telemetry"
                {
                    "99009999" { "Counter" "1" }
                    "apps" { "99008888" { "Counter" "2" } }
                }
            }
            "99006666" "not-an-app-object"
            "480" { "LastPlayed" "1" }
            """
        );

        var game = Assert.Single(await tree.Scanner.ScanAsync());

        Assert.Equal(AppId, game.PlatformGameId);
        Assert.False(game.IsInstalled);
        Assert.Equal(new[] { AccountA }, game.AssociatedAccountIds);
        Assert.Equal($"steam://install/{AppId}", game.LaunchUri);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScanAsync_TicketOnlyAccountWithoutLoginHistory_IsDiscovered(bool installed)
    {
        using var tree = new SteamTree();
        tree.Write("userdata/202/config/localconfig.vdf", $$"""
            "UserLocalConfigStore"
            {
                "apptickets"
                {
                    "{{AppId}}" "synthetic-unverified-ticket"
                    "480" "ignored"
                    "Telemetry" { "99009999" "not-a-ticket" }
                }
            }
            """
        );
        if (installed) tree.Manifest(AppId);

        var game = Assert.Single(await tree.Scanner.ScanAsync());

        Assert.Equal(AppId, game.PlatformGameId);
        Assert.Equal(installed, game.IsInstalled);
        Assert.Equal(new[] { AccountB }, game.AssociatedAccountIds);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ScanAsync_HiddenLibraryEvidence_IsNotReintroduced(bool installed, bool hideBoth)
    {
        using var tree = new SteamTree();
        tree.KnownAccounts();
        tree.LocalConfig("101", $"\"{AppId}\" {{}}", $"\"{AppId}\" \"synthetic-ticket-a\"");
        tree.LocalConfig("202", $"\"{AppId}\" {{}}", $"\"{AppId}\" \"synthetic-ticket-b\"");
        tree.Hidden("101", AppId);
        if (hideBoth) tree.Hidden("202", AppId);
        if (installed) tree.Manifest(AppId, AccountA["steam_".Length..]);

        var games = await tree.Scanner.ScanAsync();

        if (hideBoth && !installed)
        {
            Assert.Empty(games);
            return;
        }
        var game = Assert.Single(games);
        Assert.Equal(installed, game.IsInstalled);
        Assert.Equal(hideBoth ? Array.Empty<string>() : new[] { AccountB }, game.AssociatedAccountIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScanAsync_DistinctAccountLibraries_StayDistinct(bool installed)
    {
        using var tree = new SteamTree();
        const string otherApp = "99001002";
        tree.KnownAccounts();
        tree.LocalConfig("101", $"\"{AppId}\" {{}}", $"\"{AppId}\" \"synthetic-a\"");
        tree.LocalConfig("202", $"\"{otherApp}\" {{}}", $"\"{otherApp}\" \"synthetic-b\"");
        if (installed)
        {
            tree.Manifest(AppId);
            tree.Manifest(otherApp);
        }

        var games = await tree.Scanner.ScanAsync();

        Assert.Equal(2, games.Count);
        Assert.Equal(new[] { AppId }, games.Where(g => g.AssociatedAccountIds.Contains(AccountA)).Select(g => g.PlatformGameId));
        Assert.Equal(new[] { otherApp }, games.Where(g => g.AssociatedAccountIds.Contains(AccountB)).Select(g => g.PlatformGameId));
        Assert.All(games, game => Assert.Equal(installed, game.IsInstalled));
    }

    [Fact]
    public async Task ScanAsync_MultipleLibraries_PreservesInstalledMetadataAndMergesDuplicates()
    {
        using var tree = new SteamTree();
        const string otherApp = "99001002";
        const string secondary = "synthetic-secondary-library";
        tree.KnownAccounts();
        tree.Manifest(AppId, AccountA["steam_".Length..]);
        tree.Manifest(AppId, AccountB["steam_".Length..], secondary);
        tree.Manifest(otherApp, library: secondary);
        tree.Manifest("480", library: secondary);
        tree.LocalConfig("202", $"\"{otherApp}\" {{}}");
        tree.Write("steamapps/libraryfolders.vdf", $$"""
            "libraryfolders"
            {
                "0" { "path" "{{tree.Root.Replace('\\', '/')}}" }
                "1" { "path" "{{Path.Combine(tree.Root, secondary).Replace('\\', '/')}}" }
                "2" { "path" "{{Path.Combine(tree.Root, secondary).Replace('\\', '/')}}" }
            }
            """
        );

        var games = await tree.Scanner.ScanAsync();

        Assert.Equal(2, games.Count);
        var game = Assert.Single(games, g => g.PlatformGameId == AppId);
        Assert.Equal($"Synthetic Steam {AppId}", game.Name);
        Assert.Equal(Path.Combine(tree.Root, "steamapps", "common", $"Synthetic-{AppId}"), game.InstallPath);
        Assert.Equal($"steam://rungameid/{AppId}", game.LaunchUri);
        Assert.Equal($"https://cdn.cloudflare.steamstatic.com/steam/apps/{AppId}/header.jpg", game.CoverImageUrl);
        Assert.Equal($"https://cdn.cloudflare.steamstatic.com/steam/apps/{AppId}/library_hero.jpg", game.BackgroundImageUrl);
        Assert.Equal(new[] { AccountA, AccountB }, game.AssociatedAccountIds.OrderBy(id => id));
        var secondaryGame = Assert.Single(games, g => g.PlatformGameId == otherApp);
        Assert.Equal(Path.Combine(tree.Root, secondary, "steamapps", "common", $"Synthetic-{otherApp}"), secondaryGame.InstallPath);
        Assert.Equal(new[] { AccountB }, secondaryGame.AssociatedAccountIds);
        Assert.All(games, g => Assert.True(g.IsInstalled));
    }

    [Fact]
    public async Task ScanAsync_ExplicitMissingRoot_DoesNotFallBackToLiveSteam()
    {
        using var tree = new SteamTree();
        var scanner = SteamGameScanner.ForSteamRoot(Path.Combine(tree.Root, "missing"), NullLogger<SteamGameScanner>.Instance);

        Assert.False(scanner.IsInstalled());
        Assert.Empty(scanner.GetKnownAccounts());
        Assert.Empty(await scanner.ScanAsync());
    }

    [Fact]
    public void GetKnownAccounts_ExplicitRoot_ReadsOnlySyntheticLoginUsers()
    {
        using var tree = new SteamTree();
        tree.KnownAccounts();

        var accounts = tree.Scanner.GetKnownAccounts();

        Assert.True(tree.Scanner.IsInstalled());
        Assert.Equal(new[] { AccountA, AccountB }, accounts.Select(account => account.Id));
        Assert.False(accounts[0].IsActive);
        Assert.True(accounts[1].IsActive);
    }

    [Fact]
    public async Task ScanAsync_LocalConfigWithEscapedQuotesAndComments_KeepsStructuralBoundaries()
    {
        using var tree = new SteamTree();
        tree.Write("userdata/101/config/localconfig.vdf", """
            "UserLocalConfigStore"
            {
                "WebStorage" { "json" "{\"nested\": {\"apps\": {\"99009999\": {}}}}" }
                "Software" { "Valve" { "Steam" { "apps" { "99001001" {} } } } }
                // "Software" { "Valve" { "Steam" { "apps" { "99008888" {} } } } }
                "apptickets" { "99001002" "synthetic-ticket" }
            }
            """
        );

        var games = await tree.Scanner.ScanAsync();

        Assert.Equal(new[] { AppId, "99001002" }, games.Select(g => g.PlatformGameId).OrderBy(id => id));
        Assert.All(games, game => Assert.Equal(new[] { AccountA }, game.AssociatedAccountIds));
    }

    [Theory]
    [InlineData("\"UserLocalConfigStore\" { \"apptickets\" { \"99001001\" \"synthetic-ticket\" }")]
    [InlineData("\"UserLocalConfigStore\" { \"apptickets\" { \"99001001\" \"synthetic-ticket\" } /* unclosed")]
    [InlineData("\"UserLocalConfigStore\" { \"apptickets\" { \"99001001\" \"synthetic-ticket\" } \"dangling\"")]
    [InlineData("\"UserLocalConfigStore\" { \"apptickets\" { \"99001001\" \"unterminated")]
    public async Task ScanAsync_MalformedLocalConfig_DoesNotEmitPartialAccountEvidence(string config)
    {
        using var tree = new SteamTree();
        tree.KnownAccounts();
        tree.Manifest(AppId);
        tree.Write("userdata/101/config/localconfig.vdf", config);

        var game = Assert.Single(await tree.Scanner.ScanAsync());

        Assert.True(game.IsInstalled);
        Assert.Empty(game.AssociatedAccountIds);
    }

    [Theory]
    [InlineData("99001001")]
    [InlineData("\"99001001\"")]
    public async Task ScanAsync_HiddenLastOwnerWithoutOtherEvidence_StaysUnassociated(string hiddenItem)
    {
        using var tree = new SteamTree();
        tree.KnownAccounts();
        tree.Manifest(AppId, AccountA["steam_".Length..]);
        tree.Write("userdata/101/config/cloudstorage/cloud-storage-namespace-1.json",
            "{ \"user-collections.hidden\": { \"added\": [" + hiddenItem + "] } }");

        var game = Assert.Single(await tree.Scanner.ScanAsync());

        Assert.Empty(game.AssociatedAccountIds);
    }

    private sealed class SteamTree : IDisposable
    {
        private readonly TemporaryDirectory directory = new();
        public string Root => directory.RootPath;
        public SteamGameScanner Scanner { get; }

        public SteamTree()
        {
            Scanner = SteamGameScanner.ForSteamRoot(Root, NullLogger<SteamGameScanner>.Instance);
        }

        public void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void KnownAccounts() => Write("config/loginusers.vdf", """
            "users"
            {
                "76561197960265829" { "AccountName" "synthetic-a" "MostRecent" "0" }
                "76561197960265930" { "AccountName" "synthetic-b" "MostRecent" "1" }
            }
            """);

        public void Manifest(string appId, string lastOwner = "0", string? library = null)
        {
            Write(Path.Combine(library ?? "", "steamapps", $"appmanifest_{appId}.acf"), $$"""
                "AppState"
                {
                    "appid" "{{appId}}"
                    "name" "Synthetic Steam {{appId}}"
                    "installdir" "Synthetic-{{appId}}"
                    "StateFlags" "4"
                    "LastOwner" "{{lastOwner}}"
                }
                """);
        }

        public void LocalConfig(string accountId32, string apps, string tickets = "") =>
            Write($"userdata/{accountId32}/config/localconfig.vdf", $$"""
                "UserLocalConfigStore"
                {
                    "Software" { "Valve" { "Steam" { "apps" { {{apps}} } } } }
                    "apptickets" { {{tickets}} }
                }
                """);

        public void Hidden(string accountId32, string appId) =>
            Write($"userdata/{accountId32}/config/cloudstorage/cloud-storage-namespace-1.json", $$"""
                { "user-collections.hidden": { "added": ["{{appId}}"] } }
                """);

        public void Dispose() => directory.Dispose();
    }
}
