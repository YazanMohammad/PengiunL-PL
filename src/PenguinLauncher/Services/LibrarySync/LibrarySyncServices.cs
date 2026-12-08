using Microsoft.AspNetCore.DataProtection;

namespace PenguinLauncher.Services.LibrarySync;

public static class LibrarySyncServices
{
    public static IServiceCollection AddPenguinLibrarySync(this IServiceCollection services)
    {
        services.AddSingleton(_ => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 16 * 1024 * 1024 });
        services.AddSingleton<IPlatformLibraryClient, SteamLibraryClient>();
        services.AddSingleton<IPlatformLibraryClient, EpicLibraryClient>();
        services.AddSingleton<IPlatformLibraryClient, EaLibraryClient>();
        services.AddSingleton(_ =>
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PenguinLauncher", "library-sync");
            if (!OperatingSystem.IsWindows())
                return new LibraryStore(new EphemeralDataProtectionProvider(), directory, writesEnabled: false);
            var protection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(directory, "keys")), builder =>
                builder.SetApplicationName("PenguinLauncher.LibrarySync").ProtectKeysWithDpapi());
            return new LibraryStore(protection, Path.Combine(directory, "accounts"));
        });
        services.AddSingleton<LibrarySyncService>();
        return services;
    }
}
