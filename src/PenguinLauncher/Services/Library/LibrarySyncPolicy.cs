namespace PenguinLauncher.Services.Library;

public static class LibrarySyncPolicy
{
    public static readonly TimeSpan OverallDeadline = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan ProviderCallDeadline = TimeSpan.FromSeconds(30);
    public const int MaximumProducts = 100_000;
    public const long MaximumParsedPageBytes = 10_485_760;
    public const int MaximumRetries = 2;
    public const int MaximumConcurrentBindings = 2;
    public const int RetainedFinishedOperations = 100;
}
