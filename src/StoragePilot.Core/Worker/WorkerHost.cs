using System.Security.Principal;
using System.Text;
using System.Text.Json;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Json;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Worker;

/// <summary>The elevated helper (TECHNICAL_SPEC 16.5). It runs only the machine actions of a plan that the UI wrote, after it has
/// checked the plan path, the plan's age and every action again. It shows no window.</summary>
public static class WorkerHost
{
    private const int ExitFailed = 1;
    private const int ExitBadPlan = 2;
    private const int ExitNotElevated = 3;

    /// <summary>Called by Program.Main before any WPF object exists. Blocks until the worker ends.</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return RunAsync(args).GetAwaiter().GetResult();
    }

    private static async Task<int> RunAsync(string[] args)
    {
        // Step 1 and 2.
        if (args.Length != 4 || args[0] != WorkerProtocol.Argument)
        {
            return ExitBadPlan;
        }

        if (!IsElevated())
        {
            return ExitNotElevated;
        }

        // Step 3.
        AppLogging.ConfigureForWorker();
        Serilog.ILogger log = Serilog.Log.Logger;
        try
        {
            return await RunConfiguredAsync(args, log);
        }
        finally
        {
            Serilog.Log.CloseAndFlush();
        }
    }

    private static async Task<int> RunConfiguredAsync(string[] args, Serilog.ILogger log)
    {
        string planPath = args[1];
        string progressPath = args[2];
        string cancelPath = args[3];

        // Step 4. The plan path is checked before anything is read from it.
        var paths = new SystemKnownPaths(log);
        if (!WorkerProtocol.ValidatePaths(planPath, progressPath, cancelPath, paths.UsersRoot, DateTime.UtcNow, out string error))
        {
            log.Error("The worker refused the plan: {Reason}", error);
            return ExitBadPlan;
        }

        // Step 5.
        CleanupPlan? plan;
        try
        {
            plan = JsonSerializer.Deserialize(await File.ReadAllTextAsync(planPath, Encoding.UTF8),
                StoragePilotJsonContext.Default.CleanupPlan);
        }
        catch (JsonException ex)
        {
            log.Error(ex, "The plan file is not valid JSON.");
            return ExitBadPlan;
        }

        if (plan is null)
        {
            log.Error("The plan file is empty.");
            return ExitBadPlan;
        }

        string id = Path.GetFileNameWithoutExtension(planPath)["plan-".Length..];
        Guid sessionId = Guid.ParseExact(id, "N");

        // Step 6. Nothing from the UI process is trusted except rule ids, approved item paths and exclusions.
        EnvironmentInfo env = await new EnvironmentDetector(paths, log).DetectAsync(CancellationToken.None);
        PolicySettings policy = PolicyReader.Read(new RegistryPolicySource(), log);
        RuleCatalog catalog = RuleCatalogLoader.Load();

        // Step 8. A guard for this machine, with no Recycle Bin and no owner window.
        var denyList = new DenyList(paths, env.Profiles.Select(profile => profile.ProfilePath).ToList(),
            env.OneDriveAccounts.Select(account => account.UserFolder).ToList());
        var guard = new PathSafetyGuard(denyList, policy, plan.UserExclusions, log);
        var context = new CleanupExecutionContext
        {
            Environment = env,
            Paths = paths,
            Policy = policy,
            Tokens = new PathTokenResolver(paths, env.OneDriveAccounts),
            Targets = new TargetExpander(log),
            Guard = guard,
            Deleter = new FileDeleter(guard, dryRun: false, log),
            RecycleBin = null,
            UserExclusions = plan.UserExclusions,
            NowUtc = DateTime.UtcNow,
            OwnerWindow = IntPtr.Zero,
            DryRun = false,
        };

        var executors = new ExecutorRegistry(new ICleanupExecutor[]
        {
            new DeleteMatchingFilesExecutor(log),
            new DeleteItemsExecutor(log),
            new RecycleItemsExecutor(log),
            new EmptyRecycleBinExecutor(log),
            new OneDriveFreeUpSpaceExecutor(log),
            new ConfigMgrCacheExecutor(new ConfigMgrCacheClient(log), log),
            new WindowsUpdateCacheExecutor(new ServiceControl(log), log),
            new DeliveryOptimizationExecutor(new SystemToolRunner(log), log),
            new DiskCleanupHandlerExecutor(new RegistryWriter(), new SystemToolRunner(log), log),
            new DismComponentCleanupExecutor(new SystemToolRunner(log), log),
            new RemoveUserProfilesExecutor(new ProfileRemover(paths, log), log),
        });
        var audit = new AuditLog(AppPaths.UserAudit, policy.MachineAuditEnabled ? AppPaths.MachineAudit : null, log);
        var runner = new CleanupRunner(executors, catalog, new InProcessMachineActionHost(log),
            new PreconditionChecker(new SystemProbe()), audit, log);

        // Step 9. The cancel file stops the run after the current item.
        using var finished = new CancellationTokenSource();
        using var stop = new CancellationTokenSource();
        Task watcher = WatchForCancelAsync(cancelPath, stop, finished.Token);

        using var writer = new LineWriter(progressPath);
        try
        {
            // Step 10.
            writer.Write(new WorkerMessage { Type = WorkerMessageType.Started, TimestampUtc = DateTime.UtcNow });
            var progress = new DelegateProgress(p => writer.Write(new WorkerMessage
            {
                Type = WorkerMessageType.Progress,
                TimestampUtc = DateTime.UtcNow,
                Progress = p,
            }));

            long freeBefore = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;
            DateTime startedUtc = DateTime.UtcNow;
            var actionsRun = new List<CleanupAction>();
            var results = new List<ActionResult>();

            foreach (CleanupAction action in plan.Actions)
            {
                // Step 7. Only machine actions that match their catalog rule run here.
                string? problem = Validate(action, catalog, policy);
                ActionResult result;
                if (problem is null)
                {
                    IReadOnlyList<ActionResult> ran = await runner.ExecuteDirectAsync([action], context, progress, stop.Token);
                    result = ran[0];
                }
                else
                {
                    log.Error("Machine action {RuleId} was not run: {Problem}", action.RuleId, problem);
                    result = new ActionResult { RuleId = action.RuleId, Outcome = ActionOutcome.NotRun, Message = problem };
                }

                actionsRun.Add(action);
                results.Add(result);
                writer.Write(new WorkerMessage
                {
                    Type = WorkerMessageType.ActionResult,
                    TimestampUtc = DateTime.UtcNow,
                    Result = result,
                });
            }

            // Step 11. Machine audit records, then Done.
            var session = new CleanupSessionResult
            {
                SessionId = sessionId,
                StartedUtc = startedUtc,
                FinishedUtc = DateTime.UtcNow,
                FreeBytesBefore = freeBefore,
                FreeBytesAfter = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes,
                Results = results,
            };
            runner.WriteAudit(session, actionsRun, env, machine: true, workerUsed: true);
            writer.Write(new WorkerMessage { Type = WorkerMessageType.Done, TimestampUtc = DateTime.UtcNow, ExitCode = 0 });
            return 0;
        }
        catch (Exception ex)
        {
            // Step 12.
            log.Fatal(ex, "The worker stopped with an unexpected error.");
            writer.Write(new WorkerMessage
            {
                Type = WorkerMessageType.Error,
                TimestampUtc = DateTime.UtcNow,
                Error = "The administrator helper stopped with an error. Details are in the log.",
            });
            return ExitFailed;
        }
        finally
        {
            finished.Cancel();
            await IgnoreCancellation(watcher);
        }
    }

    /// <summary>Returns the reason an action must not run in the worker, or null when it may run (16.5 step 7).</summary>
    private static string? Validate(CleanupAction action, RuleCatalog catalog, PolicySettings policy)
    {
        if (action.Scope != RuleScope.Machine)
        {
            return "User actions don't run in the administrator helper.";
        }

        RuleDefinition? rule = catalog.Find(action.RuleId);
        if (rule is null)
        {
            return "The rule does not exist.";
        }

        if (rule.Scope != RuleScope.Machine || action.ActionType != rule.Action.Type || action.Scope != rule.Scope)
        {
            return "The action does not match its rule.";
        }

        if (rule.Action.Type == ActionType.InfoOnly || rule.Safety == SafetyLevel.InfoOnly)
        {
            return "This is information only.";
        }

        if (policy.DisabledRules.Contains(rule.Id))
        {
            return "Turned off by your organization.";
        }

        if (action.DeleteMode != rule.Action.DeleteMode)
        {
            return "The delete mode does not match its rule.";
        }

        return null;
    }

    /// <summary>Polls for the cancel file every 500 ms and cancels the run when it appears.</summary>
    private static async Task WatchForCancelAsync(string cancelPath, CancellationTokenSource stop, CancellationToken finished)
    {
        try
        {
            while (!finished.IsCancellationRequested)
            {
                if (File.Exists(cancelPath))
                {
                    await stop.CancelAsync();
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), finished);
            }
        }
        catch (OperationCanceledException)
        {
            // The run ended first.
        }
    }

    private static async Task IgnoreCancellation(Task watcher)
    {
        try
        {
            await watcher;
        }
        catch (OperationCanceledException)
        {
            // Expected when the run ends before a cancel file appears.
        }
    }

    private static bool IsElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Appends one compact JSON line per message and flushes it to disk (16.5 step 10).</summary>
    private sealed class LineWriter : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

        private readonly FileStream _stream;
        private readonly object _gate = new();

        public LineWriter(string path)
        {
            _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        }

        public void Write(WorkerMessage message)
        {
            byte[] bytes = Utf8.GetBytes(WorkerProtocol.ToLine(message) + "\n");
            lock (_gate)
            {
                _stream.Write(bytes, 0, bytes.Length);
                _stream.Flush(flushToDisk: true);
            }
        }

        public void Dispose() => _stream.Dispose();
    }

    /// <summary>Forwards each progress report to the writer.</summary>
    private sealed class DelegateProgress : IProgress<ActionProgress>
    {
        private readonly Action<ActionProgress> _report;

        public DelegateProgress(Action<ActionProgress> report) => _report = report;

        public void Report(ActionProgress value) => _report(value);
    }
}
