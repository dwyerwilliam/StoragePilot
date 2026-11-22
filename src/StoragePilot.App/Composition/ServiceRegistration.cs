using Microsoft.Extensions.DependencyInjection;
using StoragePilot.App.Services;
using StoragePilot.App.ViewModels;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Scanning;
using Serilog;

namespace StoragePilot.App.Composition;

/// <summary>DI registrations (§18.3). Phase 5 registers only the types that exist so far.</summary>
public static class ServiceRegistration
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<ILogger>(_ => Log.Logger);

        services.AddSingleton<AppState>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<ElevationService>();
        services.AddSingleton<SelectionService>();
        services.AddSingleton<ShellService>();
        services.AddSingleton<FileTypeDescriptionService>();

        services.AddSingleton<IKnownPaths, SystemKnownPaths>();
        services.AddSingleton<EnvironmentDetector>();
        services.AddSingleton<Scanner>();

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddTransient<ScanViewModel>();
        services.AddSingleton<ExploreViewModel>();
        services.AddSingleton<SettingsViewModel>();
    }
}
