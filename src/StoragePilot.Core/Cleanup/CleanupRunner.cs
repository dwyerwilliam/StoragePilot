using System.Diagnostics;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Runs one cleanup session (TECHNICAL_SPEC 15.2): one session at a time, user actions before machine actions,
/// preconditions re-checked before each action, and audit records at the end.</summary>
public sealed class CleanupRunner
{
    private readonly ExecutorRegistry _executors;
    private readonly RuleCatalog _catalog;
    private readonly IMachineActionHost _machineHost;
    private readonly PreconditionChecker _preconditions;
    private readonly AuditLog _audit;
    private readonly Serilog.ILogger _log;
    private readonly string _mutexName;

    public CleanupRunner(ExecutorRegistry executors, RuleCatalog catalog, IMachineActionHost machineHost,
                         PreconditionChecker preconditions, AuditLog audit, Serilog.ILogger log,
                         string mutexName = CleanupMutex.DefaultName)
    {
        ArgumentNullException.ThrowIfNull(executors);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(machineHost);
        ArgumentNullException.ThrowIfNull(preconditions);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentException.ThrowIfNullOrEmpty(mutexName);
        _executors = executors;
        _catalog = catalog;
        _machineHost = machineHost;
        _preconditions = preconditions;
        _audit = audit;
        _log = log;
        _mutexName = mutexName;
    }

    /// <summary>Runs the whole plan. Results come back in the plan's own order.</summary>
    public async Task<CleanupSessionResult> RunAsync(CleanupPlan plan, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopAfterCurrentItem)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);

        Guid sessionId = Guid.NewGuid();
        DateTime startedUtc = DateTime.UtcNow;

        // Step 1: one session at a time. The worker never takes this lock; the UI holds it for the whole session (FR-CLN-09).
        using var mutex = new CleanupMutex(_mutexName);
        if (!mutex.TryAcquire())
        {
            _log.Warning("Another cleanup is in progress. This session was not run.");
            return BusySession(sessionId, startedUtc, plan);
        }

        // Step 4.
        long freeBefore = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;

        // Steps 2 and 3: validate, then order user actions before machine actions, LongRunning last within each group.
        var results = new ActionResult?[plan.Actions.Count];
        var userActions = new List<(CleanupAction Action, int Index)>();
        var machineActions = new List<(CleanupAction Action, int Index)>();
        var ordered = plan.Actions
            .Select((action, index) => (Action: action, Index: index))
            .OrderBy(entry => entry.Action.Scope == RuleScope.User ? 0 : 1)
            .ThenBy(entry => IsLongRunning(entry.Action) ? 1 : 0)
            .ToList();

        foreach ((CleanupAction action, int index) in ordered)
        {
            string? problem = Validate(action, context.Policy, context.Environment);
            if (problem is not null)
            {
                _log.Error("Action {RuleId} was not run: {Problem}", action.RuleId, problem);
                results[index] = Simple(action.RuleId, ActionOutcome.NotRun, problem);
                continue;
            }

            if (action.Scope == RuleScope.User)
            {
                userActions.Add((action, index));
            }
            else
            {
                machineActions.Add((action, index));
            }
        }

        // Step 5: user actions.
        IReadOnlyList<ActionResult> userResults = await ExecuteDirectAsync(
            userActions.Select(entry => entry.Action).ToList(), context, progress, stopAfterCurrentItem);
        for (int i = 0; i < userActions.Count; i++)
        {
            results[userActions[i].Index] = userResults[i];
        }

        // Step 6: elevated sessions run machine actions in this process. Otherwise they go to the machine host (the worker).
        bool workerUsed = false;
        IReadOnlyList<CleanupAction> machineList = machineActions.Select(entry => entry.Action).ToList();
        if (machineActions.Count > 0)
        {
            IReadOnlyList<ActionResult> machineResults;
            if (context.Environment.IsElevated)
            {
                machineResults = await ExecuteDirectAsync(machineList, context, progress, stopAfterCurrentItem);
            }
            else
            {
                workerUsed = true;
                try
                {
                    machineResults = await _machineHost.RunAsync(machineList, plan, progress, stopAfterCurrentItem);
                }
                catch (Exception ex)
                {
                    _log.Error(ex, "The machine action host failed.");
                    machineResults = machineList
                        .Select(action => Simple(action.RuleId, ActionOutcome.Failed, "Machine cleanup could not run."))
                        .ToList();
                }
            }

            for (int i = 0; i < machineActions.Count; i++)
            {
                results[machineActions[i].Index] = machineResults[i];
            }
        }

        // Step 7.
        var finalResults = results
            .Select((result, index) => result ?? Simple(plan.Actions[index].RuleId, ActionOutcome.NotRun, "Not run."))
            .ToList();
        long freeAfter = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;
        var session = new CleanupSessionResult
        {
            SessionId = sessionId,
            StartedUtc = startedUtc,
            FinishedUtc = DateTime.UtcNow,
            FreeBytesBefore = freeBefore,
            FreeBytesAfter = freeAfter,
            Results = finalResults,
        };

        // Audit (15.2): the whole plan goes to the user audit folder. An elevated session also writes its machine actions to the
        // machine audit folder, as a session of their own.
        WriteAudit(session, plan.Actions, context.Environment, machine: false, workerUsed);
        if (context.Environment.IsElevated && machineActions.Count > 0)
        {
            var machineSession = new CleanupSessionResult
            {
                SessionId = session.SessionId,
                StartedUtc = session.StartedUtc,
                FinishedUtc = session.FinishedUtc,
                FreeBytesBefore = session.FreeBytesBefore,
                FreeBytesAfter = session.FreeBytesAfter,
                Results = machineActions.Select(entry => finalResults[entry.Index]).ToList(),
            };
            WriteAudit(machineSession, machineList, context.Environment, machine: true, workerUsed: false);
        }

        return session;
    }

    /// <summary>Executes actions directly, in order. Used for user actions and by the worker and elevated UI. Results are
    /// aligned with the input list.</summary>
    internal async Task<IReadOnlyList<ActionResult>> ExecuteDirectAsync(IReadOnlyList<CleanupAction> actions,
        CleanupExecutionContext context, IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var results = new List<ActionResult>(actions.Count);
        foreach (CleanupAction action in actions)
        {
            results.Add(await ExecuteOneAsync(action, context, progress, stopToken));
        }

        return results;
    }

    private async Task<ActionResult> ExecuteOneAsync(CleanupAction action, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        RuleDefinition? rule = _catalog.Find(action.RuleId);
        if (rule is null)
        {
            _log.Error("Action {RuleId} names a rule that is not in the catalog.", action.RuleId);
            return Simple(action.RuleId, ActionOutcome.NotRun, "Not available in this build.", clock.Elapsed);
        }

        if (stopToken.IsCancellationRequested)
        {
            return Simple(action.RuleId, ActionOutcome.NotRun, "Stopped before this action.", clock.Elapsed);
        }

        ICleanupExecutor? executor = _executors.Find(action.ActionType);
        if (executor is null)
        {
            _log.Error("No executor is registered for {ActionType}.", action.ActionType);
            return Simple(action.RuleId, ActionOutcome.NotRun, "Not available in this build.", clock.Elapsed);
        }

        PreconditionResult precondition = _preconditions.Check(rule, context.Environment);
        if (!precondition.Satisfied)
        {
            return Simple(action.RuleId, ActionOutcome.Blocked, precondition.BlockReason, clock.Elapsed);
        }

        try
        {
            ActionResult result = await executor.ExecuteAsync(action, rule, context, progress, stopToken);
            return result with { Duration = clock.Elapsed };
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Action {RuleId} failed.", action.RuleId);
            return Simple(action.RuleId, ActionOutcome.Failed, "Something went wrong. Details are in the log.", clock.Elapsed);
        }
    }

    /// <summary>Returns the reason an action must not run, or null when it may run (15.2 step 2).</summary>
    private string? Validate(CleanupAction action, PolicySettings policy, EnvironmentInfo env)
    {
        RuleDefinition? rule = _catalog.Find(action.RuleId);
        if (rule is null)
        {
            return "The rule does not exist.";
        }

        if (action.ActionType != rule.Action.Type || action.Scope != rule.Scope)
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

        // Defense in depth: with DisableElevation, a non-elevated session never starts the worker (15.2 step 2, 19.2).
        if (action.Scope == RuleScope.Machine && policy.DisableElevation && !env.IsElevated)
        {
            return "Turned off by your organization.";
        }

        // Only personal files may differ from the catalog, and only when the user chose permanent delete (18.6.1).
        bool sameMode = action.DeleteMode == rule.Action.DeleteMode;
        bool permanentOverride = rule.Action.Type == ActionType.RecycleItems && action.DeleteMode == DeleteMode.Permanent;
        if (!sameMode && !permanentOverride)
        {
            return "The delete mode does not match its rule.";
        }

        return null;
    }

    private bool IsLongRunning(CleanupAction action) => _catalog.Find(action.RuleId)?.LongRunning ?? false;

    /// <summary>The session when another cleanup holds the mutex: every action is NotRun (15.2 step 1).</summary>
    private static CleanupSessionResult BusySession(Guid sessionId, DateTime startedUtc, CleanupPlan plan)
    {
        return new CleanupSessionResult
        {
            SessionId = sessionId,
            StartedUtc = startedUtc,
            FinishedUtc = DateTime.UtcNow,
            FreeBytesBefore = 0,
            FreeBytesAfter = 0,
            Results = plan.Actions
                .Select(action => Simple(action.RuleId, ActionOutcome.NotRun, "Another cleanup is in progress."))
                .ToList(),
        };
    }

    /// <summary>Writes one Action record per result, Item records for removed and skipped items of PerItem rules, and one
    /// session summary (20.3). session.Results[i] belongs to actions[i]. machine selects the machine audit folder. A failed
    /// write is logged; it does not change the results.</summary>
    internal void WriteAudit(CleanupSessionResult session, IReadOnlyList<CleanupAction> actions, EnvironmentInfo env,
                             bool machine, bool workerUsed)
    {
        string? targetUser = env.TargetUserProfile?.AccountName;
        try
        {
            for (int i = 0; i < session.Results.Count; i++)
            {
                ActionResult result = session.Results[i];
                CleanupAction action = actions[i];
                bool perItem = _catalog.Find(action.RuleId)?.Action.ItemSelection == ItemSelection.PerItem;

                _audit.Write(new AuditRecord
                {
                    TimestampUtc = DateTime.UtcNow,
                    SessionId = session.SessionId,
                    RecordType = "Action",
                    ProcessUser = env.ProcessUserName,
                    TargetUser = targetUser,
                    Elevated = env.IsElevated,
                    RuleId = result.RuleId,
                    ActionType = action.ActionType.ToString(),
                    Bytes = result.BytesFreed,
                    Outcome = result.Outcome.ToString(),
                    Reason = result.Message,
                }, machine);

                foreach (ApprovedItem done in result.DoneItems)
                {
                    _audit.Write(new AuditRecord
                    {
                        TimestampUtc = DateTime.UtcNow,
                        SessionId = session.SessionId,
                        RecordType = "Item",
                        ProcessUser = env.ProcessUserName,
                        TargetUser = targetUser,
                        Elevated = env.IsElevated,
                        RuleId = result.RuleId,
                        ActionType = action.ActionType.ToString(),
                        Path = done.Path,
                        Bytes = done.Bytes,
                        Outcome = "Succeeded",
                    }, machine);
                }

                if (!perItem)
                {
                    continue;
                }

                foreach (SkippedItem skipped in result.SkippedSamples)
                {
                    _audit.Write(new AuditRecord
                    {
                        TimestampUtc = DateTime.UtcNow,
                        SessionId = session.SessionId,
                        RecordType = "Item",
                        ProcessUser = env.ProcessUserName,
                        TargetUser = targetUser,
                        Elevated = env.IsElevated,
                        RuleId = result.RuleId,
                        ActionType = action.ActionType.ToString(),
                        Path = skipped.Path,
                        Outcome = "Skipped",
                        Reason = skipped.Reason.ToString(),
                    }, machine);
                }
            }

            _audit.WriteSession(new SessionSummaryRecord
            {
                SessionId = session.SessionId,
                ComputerName = env.ComputerName,
                StartedUtc = session.StartedUtc,
                FinishedUtc = session.FinishedUtc,
                ProcessUser = env.ProcessUserName,
                TargetUser = targetUser,
                Elevated = env.IsElevated,
                WorkerUsed = workerUsed,
                FreeBytesBefore = session.FreeBytesBefore,
                FreeBytesAfter = session.FreeBytesAfter,
                Results = session.Results,
            }, machine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(ex, "Writing the audit records failed.");
        }
    }

    private static ActionResult Simple(string ruleId, ActionOutcome outcome, string? message, TimeSpan duration = default) =>
        new()
        {
            RuleId = ruleId,
            Outcome = outcome,
            Message = message,
            Duration = duration,
        };
}
