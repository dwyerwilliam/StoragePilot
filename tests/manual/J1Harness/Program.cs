using Serilog;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Scanning;

namespace StoragePilot.J1Harness;

/// <summary>
/// Headless journey J1 (FUNCTIONAL_SPEC J1, TECHNICAL_SPEC 22.5) for a DISPOSABLE Windows container or VM only.
/// After Seed-TestData.ps1 it scans C:, evaluates the rules, selects what J1 selects (every preselected user finding,
/// plus all old installers in Downloads), runs the real cleanup, snapshots C:\Users again and checks that nothing outside
/// the selected findings was removed. Exit code 0 = PASS, 1 = FAIL, 2 = refused.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (System.Environment.GetEnvironmentVariable("SP_TEST_VM") != "1")
        {
            Console.Error.WriteLine("J1Harness refuses to run: set SP_TEST_VM=1 on a disposable container or VM only.");
            return 2;
        }

        string snapshotFolder = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : @"C:\SP-Test";
        // With --expect-report-only the container sets the ReportOnly policy first: nothing may be removed at all (FR-POL-04).
        bool expectReportOnly = args.Contains("--expect-report-only");
        string beforeCsv = Path.Join(snapshotFolder, "before.csv");
        if (!File.Exists(beforeCsv))
        {
            Console.Error.WriteLine($"No {beforeCsv}. Run Seed-TestData.ps1 first.");
            return 2;
        }

        using Serilog.Core.Logger log = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(Path.Join(snapshotFolder, "harness.log"))
            .CreateLogger();

        var failures = new List<string>();

        // Steps 1-3 of J1: detect, scan, evaluate.
        var paths = new SystemKnownPaths(log);
        EnvironmentInfo env = await new EnvironmentDetector(paths, log).DetectAsync(CancellationToken.None);
        Console.WriteLine($"User: {env.ProcessUserName}, elevated: {env.IsElevated}, profiles: {env.Profiles.Count}, target: {env.TargetUserProfile?.ProfilePath}");

        ScanResult scan = await new Scanner(log).ScanAsync(new ScanOptions
        {
            RootPath = PathUtil.SystemDriveRoot,
            IsElevated = System.Environment.IsPrivilegedProcess,
            KnownPaths = paths,
            OneDriveRoots = env.OneDriveAccounts.Select(account => account.UserFolder).ToList(),
        }, null, CancellationToken.None);

        RuleCatalog catalog = RuleCatalogLoader.Load();
        // The real policy key, read exactly as the App and the CLI read it (19.2).
        PolicySettings policy = PolicyReader.Read(new RegistryPolicySource(), log);
        Console.WriteLine($"Policy: report-only {policy.ReportOnly}, managed {policy.IsManaged}");
        if (expectReportOnly && !policy.ReportOnly)
        {
            failures.Add("Report-only mode was expected, but the policy does not say ReportOnly.");
        }
        var preconditions = new PreconditionChecker(new SystemProbe());
        var recycleBin = new RecycleBin(dryRun: false, log);   // the container's own Recycle Bin
        var evaluator = new RuleEvaluator(catalog, paths, policy, preconditions, new ConfigMgrCacheClient(log), recycleBin,
                                          new ProfileRemover(paths, log), log);
        IReadOnlyList<Finding> findings = await evaluator.EvaluateAsync(scan, env, new EvaluationOptions(), CancellationToken.None);

        // Steps 3-5: the preselected user findings, plus every old installer in Downloads. Admin items stay unticked, and
        // the Recycle Bin is emptied only as a next step on the Results page, so it is not part of this selection.
        var selections = new List<(Finding Finding, IReadOnlyList<FindingItem>? SelectedItems)>();
        foreach (Finding finding in findings)
        {
            if (finding.Rule.Scope != RuleScope.User || finding.Rule.Id == "user.recycle-bin")
            {
                continue;
            }

            if (finding.Rule.Id == "user.downloads-installers")
            {
                selections.Add((finding, finding.Items));
            }
            else if (finding.DefaultSelected && finding.Rule.Action.ItemSelection == ItemSelection.Bulk)
            {
                selections.Add((finding, null));
            }
        }

        CleanupPlan plan = CleanupPlanBuilder.Build(selections, env, DeleteMode.RecycleBin, []);
        Console.WriteLine($"Plan: {plan.Actions.Count} actions: {string.Join(", ", plan.Actions.Select(action => action.RuleId))}");

        // Step 6: Clean selected, wired exactly like CleanupSessionFactory (Phase 7: machine actions never run).
        var denyList = new DenyList(paths, env.Profiles.Select(profile => profile.ProfilePath).ToList(),
                                    env.OneDriveAccounts.Select(account => account.UserFolder).ToList());
        var guard = new PathSafetyGuard(denyList, policy, [], log);
        var tokens = new PathTokenResolver(paths, env.OneDriveAccounts);
        var targets = new TargetExpander(log);
        var context = new CleanupExecutionContext
        {
            Environment = env,
            Paths = paths,
            Policy = policy,
            Tokens = tokens,
            Targets = targets,
            Guard = guard,
            Deleter = new FileDeleter(guard, dryRun: false, log),
            RecycleBin = recycleBin,
            UserExclusions = [],
            NowUtc = DateTime.UtcNow,
        };
        var executors = new ExecutorRegistry(
        [
            new DeleteMatchingFilesExecutor(log), new DeleteItemsExecutor(log), new RecycleItemsExecutor(log),
            new EmptyRecycleBinExecutor(log), new OneDriveFreeUpSpaceExecutor(log),
        ]);
        var runner = new CleanupRunner(executors, catalog, new InProcessMachineActionHost(log), preconditions,
                                       new AuditLog(Path.Join(snapshotFolder, "audit"), null, log), log);
        CleanupSessionResult session = await runner.RunAsync(plan, context, new Progress<ActionProgress>(_ => { }), CancellationToken.None);

        foreach (ActionResult result in session.Results)
        {
            string skips = string.Join(" ", result.SkipCounts.Select(pair => $"{pair.Key}={pair.Value}"));
            Console.WriteLine($"  {result.RuleId,-32} {result.Outcome,-18} freed {result.BytesFreed,14:N0} B  done {result.ItemsDone,6}  skipped {result.ItemsSkipped,6} {skips} {result.Message}");
        }

        // Step 8: measured free space.
        Console.WriteLine($"Free space: {session.FreeBytesBefore:N0} -> {session.FreeBytesAfter:N0} (measured freed {session.MeasuredBytesFreed:N0} B)");
        if (session.MeasuredBytesFreed <= 0 && !expectReportOnly)
        {
            failures.Add("Measured free space did not increase.");
        }

        // The diff: every file that left C:\Users must be explained by a selected finding.
        Dictionary<string, string> before = ReadSnapshot(beforeCsv);
        HashSet<string> after = TakeSnapshot(@"C:\Users");
        List<string> removed = before.Keys.Where(path => !after.Contains(path)).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
        List<string> roots = SelectedRoots(selections, tokens, targets);
        List<string> items = plan.Actions.SelectMany(action => action.ApprovedItems ?? []).Select(item => PathUtil.Normalize(item.Path)).ToList();
        List<string> unexplained = removed
            .Where(path => !roots.Any(root => PathUtil.IsStrictlyUnder(path, root)) && !items.Any(item => PathUtil.IsSameOrUnder(path, item)))
            .ToList();
        Console.WriteLine($"Removed from C:\\Users: {removed.Count} files; explained by the selection: {removed.Count - unexplained.Count}");
        foreach (string path in unexplained)
        {
            failures.Add($"Removed but not selected: {path}");
        }

        if (expectReportOnly)
        {
            foreach (string path in removed)
            {
                failures.Add($"Report-only, but this was removed: {path}");
            }
        }

        // Specific seed expectations (Seed-TestData.ps1).
        string profilePath = System.Environment.GetEnvironmentVariable("USERPROFILE") ?? string.Empty;
        string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
        for (int i = 1; i <= 5; i++)
        {
            if (expectReportOnly)
            {
                ExpectPresent(Path.Join(temp, $"sp-old-{i}.tmp"), "old temp file (report-only)", failures);
            }
            else
            {
                ExpectGone(Path.Join(temp, $"sp-old-{i}.tmp"), "old temp file", failures);
            }
            ExpectPresent(Path.Join(temp, $"sp-fresh-{i}.tmp"), "fresh temp file", failures);
        }

        ExpectPresent(Path.Join(temp, "sp-locked.tmp"), "locked temp file", failures);
        ExpectPresent(Path.Join(profilePath, "Documents", "SP-Shared", "big.bin"), "hard-linked file", failures);
        ExpectPresent(Path.Join(profilePath, "Downloads", "SP-link1.bin"), "hard link in Downloads", failures);
        ExpectPresent(Path.Join(profilePath, "Desktop", "SP-link2.bin"), "hard link on Desktop", failures);
        ExpectPresent(Path.Join(profilePath, "Videos", "SP-big.mp4"), "2 GB video (not selected)", failures);
        string loop = Path.Join(profilePath, "loop");
        if (!Directory.Exists(loop) || (File.GetAttributes(loop) & FileAttributes.ReparsePoint) == 0)
        {
            failures.Add($"The junction loop {loop} is missing or is no longer a junction.");
        }

        foreach (string name in new[] { "sp-old-setup.msi", "sp-old-tool.zip", "sp-old-disc.iso" })
        {
            string installer = Path.Join(profilePath, "Downloads", name);
            Console.WriteLine($"  {name}: {(File.Exists(installer) ? "still in Downloads" : "moved to the Recycle Bin")}");
        }

        Console.WriteLine();
        if (failures.Count == 0)
        {
            Console.WriteLine("J1 RESULT: PASS");
            return 0;
        }

        Console.WriteLine($"J1 RESULT: FAIL ({failures.Count})");
        foreach (string failure in failures)
        {
            Console.WriteLine("  - " + failure);
        }

        return 1;
    }

    /// <summary>The live roots of every selected bulk finding, resolved the same way the executors resolve them.</summary>
    private static List<string> SelectedRoots(List<(Finding Finding, IReadOnlyList<FindingItem>? SelectedItems)> selections,
                                              PathTokenResolver tokens, TargetExpander targets)
    {
        var roots = new List<string>();
        foreach ((Finding finding, IReadOnlyList<FindingItem>? selectedItems) in selections)
        {
            if (selectedItems is not null)
            {
                continue;
            }

            foreach (UserProfileInfo profile in finding.Profiles)
            {
                foreach (TargetDefinition target in finding.Rule.Targets)
                {
                    foreach (string resolved in tokens.Resolve(target.Path, profile))
                    {
                        roots.AddRange(targets.ExpandLive(resolved).Select(PathUtil.Normalize));
                    }
                }
            }
        }

        return roots;
    }

    private static void ExpectGone(string path, string what, List<string> failures)
    {
        if (File.Exists(path))
        {
            failures.Add($"The {what} {path} should have been removed.");
        }
    }

    private static void ExpectPresent(string path, string what, List<string> failures)
    {
        if (!File.Exists(path))
        {
            failures.Add($"The {what} {path} was removed.");
        }
    }

    /// <summary>Reads before.csv as written by Export-Csv: a quoted header, then "FullName","Length","LastWriteTime".</summary>
    private static Dictionary<string, string> ReadSnapshot(string csvPath)
    {
        var rows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadLines(csvPath).Skip(1))
        {
            List<string> fields = ParseCsvLine(line);
            if (fields.Count >= 2)
            {
                rows[fields[0]] = fields[1];
            }
        }

        return rows;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }

    /// <summary>The same walk as Seed-TestData.ps1: explicit stack, reparse points skipped, unreadable folders skipped.</summary>
    private static HashSet<string> TakeSnapshot(string root)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            string[] children;
            try
            {
                children = Directory.GetFileSystemEntries(directory);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (string child in children)
            {
                try
                {
                    FileAttributes attributes = File.GetAttributes(child);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        pending.Push(child);
                    }
                    else
                    {
                        files.Add(child);
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    // Skipped, as in the seed snapshot.
                }
            }
        }

        return files;
    }
}
