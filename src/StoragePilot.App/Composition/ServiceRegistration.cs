using Microsoft.Extensions.DependencyInjection;
using StoragePilot.App.Services;
using StoragePilot.App.ViewModels;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Reporting;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Scanning;
using Serilog;

namespace StoragePilot.App.Composition;

/// <summary>DI registrations (§18.3). Phase 7 adds the cleanup executors, the audit log and the session factory.</summary>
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
        services.AddSingleton<ReportExporter>();

        services.AddSingleton<IKnownPaths, SystemKnownPaths>();
        services.AddSingleton<EnvironmentDetector>();
        services.AddSingleton<Scanner>();

        // Rules engine (§18.3). The catalog is loaded in App.OnStartup so a broken catalog shows the fatal dialog.
        services.AddSingleton(_ => RuleCatalogLoader.Load());
        services.AddSingleton(sp => PolicyReader.Read(new RegistryPolicySource(), sp.GetRequiredService<ILogger>()));
        services.AddSingleton<ISystemProbe, SystemProbe>();
        services.AddSingleton<PreconditionChecker>();
        services.AddSingleton<IConfigMgrCacheClient, ConfigMgrCacheClient>();
        services.AddSingleton<IProfileRemover, ProfileRemover>();
        services.AddSingleton<ISystemToolRunner, SystemToolRunner>();
        services.AddSingleton<IServiceControl, ServiceControl>();
        services.AddSingleton<IRegistryWriter, RegistryWriter>();
        services.AddSingleton(sp => new RecycleBin(dryRun: false, sp.GetRequiredService<ILogger>()));
        services.AddSingleton<RuleEvaluator>();
        services.AddSingleton<ReportBuilder>();

        // Cleanup (§18.3). Each executor is an ICleanupExecutor; the registry rejects two for the same ActionType.
        services.AddSingleton<ICleanupExecutor, DeleteMatchingFilesExecutor>();
        services.AddSingleton<ICleanupExecutor, DeleteItemsExecutor>();
        services.AddSingleton<ICleanupExecutor, RecycleItemsExecutor>();
        services.AddSingleton<ICleanupExecutor, EmptyRecycleBinExecutor>();
        services.AddSingleton<ICleanupExecutor, OneDriveFreeUpSpaceExecutor>();
        services.AddSingleton<ICleanupExecutor, ConfigMgrCacheExecutor>();
        services.AddSingleton<ICleanupExecutor, WindowsUpdateCacheExecutor>();
        services.AddSingleton<ICleanupExecutor, DeliveryOptimizationExecutor>();
        services.AddSingleton<ICleanupExecutor, DiskCleanupHandlerExecutor>();
        services.AddSingleton<ICleanupExecutor, DismComponentCleanupExecutor>();
        services.AddSingleton<ICleanupExecutor, RemoveUserProfilesExecutor>();
        services.AddSingleton<ExecutorRegistry>();
        services.AddSingleton(sp =>
        {
            PolicySettings policy = sp.GetRequiredService<PolicySettings>();
            string? machineAudit = policy.MachineAuditEnabled ? AppPaths.MachineAudit : null;
            return new AuditLog(AppPaths.UserAudit, machineAudit, sp.GetRequiredService<ILogger>());
        });
        services.AddSingleton<CleanupSessionFactory>();

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddTransient<ScanViewModel>();
        services.AddSingleton<ExploreViewModel>();
        services.AddSingleton<PlanViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<ProgressViewModel>();
        services.AddTransient<ResultsViewModel>();
        services.AddTransient<HistoryViewModel>();
    }
}
