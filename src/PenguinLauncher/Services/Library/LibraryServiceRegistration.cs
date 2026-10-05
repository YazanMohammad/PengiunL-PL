using Microsoft.Extensions.DependencyInjection.Extensions;
using PenguinLauncher.Services.LaunchManager;

namespace PenguinLauncher.Services.Library;

public static class LibraryServiceRegistration
{
    public static IServiceCollection AddLibraryServices(this IServiceCollection services)
    {
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PenguinLauncher");
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ILegacyStateReader>(_ => new LegacyStateReader(Path.Combine(appData, "state.json")));
        services.TryAddSingleton<IStoredAccountCatalog, StoredAccountCatalog>();
        services.TryAddSingleton<ILibraryFileSystem, LibraryFileSystem>();
        services.TryAddSingleton<ILibrarySnapshotStore>(provider => new LibrarySnapshotStore(Path.Combine(appData, "library"),
            provider.GetRequiredService<ILibraryFileSystem>(), provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<LibraryProjectionService>();
        services.TryAddSingleton<LibraryLaunchPolicy>();
        services.TryAddSingleton<ILaunchEffects, LaunchEffects>();
        services.TryAddSingleton<LibraryMigration>();
        services.TryAddSingleton<IInstallationProbe, InstallationProbe>();
        services.TryAddSingleton<LocalLibraryDiscovery>();
        // No production online connector is shipped. DI's empty provider
        // enumeration is intentional; later connectors register their own.
        services.TryAddSingleton<LibrarySyncCoordinator>();
        services.AddHostedService(provider => provider.GetRequiredService<LibrarySyncCoordinator>());
        return services;
    }
}
