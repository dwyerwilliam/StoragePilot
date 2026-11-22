using Microsoft.Extensions.DependencyInjection;
using StoragePilot.App.Services;
using StoragePilot.App.ViewModels;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Scanning;
using Serilog;

namespace StoragePilot.App.Composition;

/// <summary>DI registrations (§18.3). Phase 6 adds the rules engine and its read-only services.</summary>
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

        // Rules engine (§18.3). The catalog is loaded in App.OnStartup so a broken catalog shows the fatal dialog.
        services.AddSingleton(_ => RuleCatalogLoader.Load());
        services.AddSingleton(new PolicySettings());
        services.AddSingleton<ISystemProbe, SystemProbe>();
        services.AddSingleton<PreconditionChecker>();
        services.AddSingleton<IConfigMgrCacheClient, ConfigMgrCacheClient>();
        services.AddSingleton<IProfileRemover, ProfileRemover>();
        services.AddSingleton(sp => new RecycleBin(dryRun: false, sp.GetRequiredService<ILogger>()));
        services.AddSingleton<RuleEvaluator>();

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddTransient<ScanViewModel>();
        services.AddSingleton<ExploreViewModel>();
        services.AddSingleton<PlanViewModel>();
        services.AddSingleton<SettingsViewModel>();
    }
}
