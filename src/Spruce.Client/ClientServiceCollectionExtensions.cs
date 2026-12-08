using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Spruce.Client.Catalog;
using Spruce.Client.Helper;
using Spruce.Client.Platform;
using Spruce.Client.Services;
using Spruce.Core.Abstractions;
using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using Spruce.Windows;

namespace Spruce.Client;

public static class ClientServiceCollectionExtensions
{
    /// <summary>Registers the real implementation of every Spruce.Presentation service contract, plus
    /// <see cref="SpruceServices"/> built from them. Register your own <see cref="ISoundService"/> (XAudio2),
    /// <see cref="ISettingsStore"/> or <see cref="IClock"/> before calling this to replace the defaults
    /// (silent sound, %LocalAppData%\Clean My Windows\settings.json, the system clock).</summary>
    public static IServiceCollection AddSpruceClient(this IServiceCollection services) => services.AddSpruceClient(new ClientOptions());

    /// <summary>Same, with explicit paths (catalog folder, data folder, pipe name).</summary>
    public static IServiceCollection AddSpruceClient(this IServiceCollection services, ClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        services.TryAddSingleton(options);

        services.TryAddSingleton<ISettingsStore>(sp => new JsonFileSettingsStore(sp.GetRequiredService<ClientOptions>().SettingsPath));
        services.TryAddSingleton<IClock, SystemClock>();
        services.TryAddSingleton<ISoundService, SilentSoundService>();
        services.TryAddSingleton(TimeProvider.System);

        services.TryAddSingleton<SystemServices>(_ => WindowsSystem.Create());
        services.TryAddSingleton<IHelperConnection>(sp => HelperConnection.ForPipe(sp.GetRequiredService<ClientOptions>()));
        services.TryAddSingleton(sp => new ClientCatalog(sp.GetRequiredService<ClientOptions>().CatalogDirectory));
        services.TryAddSingleton<IRecycleMover, ShellRecycleMover>();
        services.TryAddSingleton<IStandbyProbe, WmiStandbyProbe>();
        services.TryAddSingleton(sp => new ClientRuntime(
            sp.GetRequiredService<SystemServices>(),
            sp.GetRequiredService<IHelperConnection>(),
            sp.GetRequiredService<ClientCatalog>(),
            sp.GetRequiredService<ClientOptions>(),
            sp.GetRequiredService<ISettingsStore>(),
            sp.GetRequiredService<IRecycleMover>(),
            sp.GetRequiredService<TimeProvider>(),
            standby: sp.GetRequiredService<IStandbyProbe>()));

        services.TryAddSingleton<IScanService>(sp => new ClientScanService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<ITweakService>(sp => new ClientTweakService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<ICleanService>(sp => new ClientCleanService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<IAppsService>(sp => new ClientAppsService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<IClutterService>(sp => new ClientClutterService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<ISpaceLensService>(sp => new ClientSpaceLensService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<IProtectionService>(sp => new ClientProtectionService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<IPerformanceService>(sp => new ClientPerformanceService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<ISystemStatusService>(sp => new ClientSystemStatusService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<IHistoryService>(sp => new ClientHistoryService(sp.GetRequiredService<ClientRuntime>()));
        services.TryAddSingleton<ISystemToolsService>(sp => new ClientToolsService(sp.GetRequiredService<ClientRuntime>()));
        // Settings › About "Check for updates" (docs/RELEASE.md). Not part of SpruceServices: the UI resolves it directly.
        services.TryAddSingleton<IUpdateService>(sp => Update.GitHubUpdateService.Create(sp.GetRequiredService<ClientOptions>()));

        services.TryAddSingleton(sp => new SpruceServices(
            Scan: sp.GetRequiredService<IScanService>(),
            Tweaks: sp.GetRequiredService<ITweakService>(),
            Clean: sp.GetRequiredService<ICleanService>(),
            Apps: sp.GetRequiredService<IAppsService>(),
            Clutter: sp.GetRequiredService<IClutterService>(),
            SpaceLens: sp.GetRequiredService<ISpaceLensService>(),
            Protection: sp.GetRequiredService<IProtectionService>(),
            Performance: sp.GetRequiredService<IPerformanceService>(),
            SystemStatus: sp.GetRequiredService<ISystemStatusService>(),
            History: sp.GetRequiredService<IHistoryService>(),
            Sound: sp.GetRequiredService<ISoundService>(),
            Settings: sp.GetRequiredService<ISettingsStore>(),
            Clock: sp.GetRequiredService<IClock>(),
            Tools: sp.GetRequiredService<ISystemToolsService>()));
        return services;
    }
}
