using PenguinLauncher.Models;
using PenguinLauncher.Services.LaunchManager;

namespace PenguinLauncher.Tests.Fixtures;

// Native session/process effects terminate here; no delay or vendor I/O occurs.
public sealed class RecordingLaunchEffects : ILaunchEffects
{
    public List<string> Calls { get; } = [];
    public List<Game> LaunchedGames { get; } = [];
    public Account? ActiveAccount { get; set; }
    public bool SwapSucceeds { get; set; } = true;
    public bool LaunchSucceeds { get; set; } = true;

    public Task<Account?> GetActiveAccountAsync(Platform platform, CancellationToken ct)
    {
        Calls.Add($"active:{platform}");
        return Task.FromResult(ActiveAccount);
    }

    public Task<bool> SwapAsync(Platform platform, Account account, CancellationToken ct)
    {
        Calls.Add($"swap:{platform}:{account.Id}");
        return Task.FromResult(SwapSucceeds);
    }

    public Task DelayAfterSwapAsync(CancellationToken ct)
    {
        Calls.Add("delay");
        return Task.CompletedTask;
    }

    public Task<bool> LaunchAsync(Game game, CancellationToken ct)
    {
        Calls.Add($"launch:{game.Id}");
        LaunchedGames.Add(game);
        return Task.FromResult(LaunchSucceeds);
    }
}
