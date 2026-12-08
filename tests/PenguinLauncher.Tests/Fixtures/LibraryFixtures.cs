using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.GameScanner;

namespace PenguinLauncher.Tests.Fixtures;

public sealed class FixtureGameScanner(Platform platform, params Game[] games) : IGameScanner
{
    public Platform Platform => platform;
    public int ScanCalls { get; private set; }
    public bool IsInstalled() => true;
    public Task<List<Game>> ScanAsync()
    {
        ScanCalls++;
        return Task.FromResult(games.ToList());
    }
}

public sealed class FixtureAccountSwapper(Platform platform, params Account[] accounts) : IAccountSwapper
{
    public Platform Platform => platform;
    public int ActiveCalls { get; private set; }
    public Account? LastSwapAccount { get; private set; }
    public Task<List<Account>> GetAvailableAccountsAsync() => Task.FromResult(accounts.ToList());
    public Task<Account?> GetActiveAccountAsync()
    {
        ActiveCalls++;
        return Task.FromResult<Account?>(accounts.FirstOrDefault(a => a.IsActive));
    }
    public Task<bool> SwapToAccountAsync(Account account)
    {
        LastSwapAccount = account;
        return Task.FromResult(false);
    }
    public Task BackupCurrentSessionAsync(string accountId) => throw new InvalidOperationException("Fixture cannot back up vendor sessions.");
    public Task<bool> AddAccountAsync(Account account) => throw new InvalidOperationException("Fixture cannot add vendor profiles.");
    public Task<bool> RemoveAccountAsync(string accountId) => throw new InvalidOperationException("Fixture cannot remove vendor profiles.");
    public Task<Account?> CaptureActiveSessionAsync(string? customDisplayName = null) => throw new InvalidOperationException("Fixture cannot capture vendor sessions.");
    public Task<bool> LogoutAsync() => throw new InvalidOperationException("Fixture cannot logout vendor sessions.");
}
