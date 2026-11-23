using System.Globalization;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Rules;

public sealed partial class RuleEvaluator
{
    private const int MaxAccessDeniedItems = 20;

    /// <summary>Api estimates (§12.8 step 4, "Api") with the fallbacks the spec requires.</summary>
    private Estimate ApiEstimate(RuleDefinition rule, IReadOnlyList<UserProfileInfo> profiles, EvalContext ctx) => rule.Id switch
    {
        "user.recycle-bin" => RecycleBinEstimate(),
        "machine.configmgr-cache" => ConfigMgrEstimate(rule, profiles, ctx),
        _ => throw new InvalidOperationException($"No API estimator is defined for {rule.Id}."),
    };

    /// <summary>Special estimates (§13.4). Unknown ids throw, so the rule becomes NotApplicable.</summary>
    private Estimate SpecialEstimate(RuleDefinition rule, IReadOnlyList<UserProfileInfo> profiles, EvalContext ctx) => rule.Id switch
    {
        "user.onedrive-free-up-space" => OneDriveEstimate(rule, ctx),
        "machine.stale-profiles" => StaleProfilesEstimate(rule, ctx),
        "info.unaccounted" => UnaccountedEstimate(ctx),
        "info.outlook-active" => OutlookActiveEstimate(rule, profiles, ctx),
        "info.virtual-disks" => VirtualDisksEstimate(ctx),
        "info.onedrive-pinned" => OneDrivePinnedEstimate(ctx),
        "info.other-profiles" => OtherProfilesEstimate(ctx),
        "info.fslogix" => new Estimate(0, SizeConfidence.Unknown, 0, []),
        _ => throw new InvalidOperationException($"No special estimator is defined for {rule.Id}."),
    };

    private Estimate RecycleBinEstimate()
    {
        (long bytes, long count) = _recycleBin.Query(_paths.SystemDrive);
        var items = new List<FindingItem>();
        if (bytes > 0 || count > 0)
        {
            items.Add(new FindingItem
            {
                Kind = FindingItemKind.FolderContents,
                Path = _paths.SystemDrive,
                DisplayName = "Recycle Bin",
                Bytes = bytes,
                FileCount = count,
            });
        }

        return new Estimate(bytes, SizeConfidence.Exact, count, items);
    }

    /// <summary>Elevated: sums the eligible ConfigMgr cache elements. Otherwise (or when the client is missing) the
    /// cache folder is estimated by a scan, with confidence Approximate.</summary>
    private Estimate ConfigMgrEstimate(RuleDefinition rule, IReadOnlyList<UserProfileInfo> profiles, EvalContext ctx)
    {
        if (!ctx.Env.IsElevated || !_configMgr.IsAvailable())
        {
            Estimate fallback = ScanEstimate(rule, profiles, ctx);
            return fallback.Confidence == SizeConfidence.Unknown ? fallback : fallback with { Confidence = SizeConfidence.Approximate };
        }

        int catalogDays = ParseInt(rule, "minDaysSinceReference");
        int minDays = Math.Max(catalogDays, _policy.ConfigMgrCacheMinDays ?? 0);
        DateTime cutoffUtc = ctx.NowUtc.AddDays(-minDays);

        long bytes = 0;
        long count = 0;
        var items = new List<FindingItem>();
        foreach (ConfigMgrCacheElement element in _configMgr.GetElements())
        {
            if (element.ReferenceCount != 0 || element.LastReferenceTimeUtc > cutoffUtc)
            {
                continue;
            }

            bytes += element.SizeBytes;
            count++;
            items.Add(new FindingItem
            {
                Kind = FindingItemKind.CacheElement,
                Path = element.Location,
                DisplayName = element.ContentId,
                Bytes = element.SizeBytes,
                ExternalId = element.CacheElementId,
                Note = MainFileNote(element.Location, ctx),
            });
        }

        return new Estimate(bytes, SizeConfidence.Exact, count, items);
    }

    private static string? MainFileNote(string folder, EvalContext ctx)
    {
        DirectoryNode? node = ctx.Scan.FindDirectory(folder);
        if (node is null || node.Files.Length == 0)
        {
            return null;
        }

        return "Main file: " + node.Files.MaxBy(file => file.Allocated).Name;
    }

    /// <summary>Files that are not cloud-only or pinned, have stored data, and are older than the age limit.</summary>
    private Estimate OneDriveEstimate(RuleDefinition rule, EvalContext ctx)
    {
        int days = ParseInt(rule, "minDaysSinceWrite");
        long cutoff = ctx.NowUtc.AddDays(-days).ToFileTimeUtc();
        Func<string, FileRecord, bool> predicate = (_, file) =>
            (file.Flags & (FileFlags.CloudOnlineOnly | FileFlags.CloudPinned)) == 0
            && file.AttributedAllocated > 0
            && file.NewestTimestamp <= cutoff;

        var roots = new List<RootScan>();
        var items = new List<FindingItem>();
        foreach (OneDriveAccount account in ctx.Env.OneDriveAccounts)
        {
            DirectoryNode? top = ctx.Scan.FindDirectory(account.UserFolder);
            if (top is null)
            {
                continue;
            }

            string topPath = top.GetFullPath();
            RootScan loose = Walk(top, topPath, false, predicate, false, ctx.Ct);
            roots.Add(loose);
            if (loose.Count > 0)
            {
                items.Add(FolderItem("Files in this folder", topPath, loose.Bytes, loose.Count));
            }

            foreach (DirectoryNode child in top.Children)
            {
                if ((child.Flags & (NodeFlags.ReparsePointNotFollowed | NodeFlags.Removed)) != 0)
                {
                    continue;
                }

                string childPath = Path.Join(topPath, child.Name);
                RootScan folder = Walk(child, childPath, true, predicate, false, ctx.Ct);
                roots.Add(folder);
                if (folder.Count > 0)
                {
                    items.Add(FolderItem(child.Name, childPath, folder.Bytes, folder.Count));
                }
            }
        }

        return Combine(roots, items);
    }

    private Estimate StaleProfilesEstimate(RuleDefinition rule, EvalContext ctx)
    {
        if (!ctx.Env.IsElevated)
        {
            return new Estimate(0, SizeConfidence.Unknown, 0, [], FindingStatus.NotApplicable);
        }

        int catalogDays = ParseInt(rule, "minDaysUnused");
        int minDays = Math.Max(catalogDays, _policy.StaleProfileDays ?? 0);

        var protectedSids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in _policy.ProtectedProfiles)
        {
            if (entry.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase))
            {
                protectedSids.Add(entry);
                continue;
            }

            foreach (UserProfileInfo profile in ctx.Env.Profiles)
            {
                if (string.Equals(profile.AccountName, entry, StringComparison.OrdinalIgnoreCase))
                {
                    protectedSids.Add(profile.Sid);
                }
            }
        }

        string interactiveSid = ctx.Env.InteractiveUser?.Sid ?? string.Empty;
        IReadOnlyList<RemovableProfile> candidates =
            _profileRemover.GetCandidates(minDays, protectedSids, interactiveSid, ctx.Env.ProcessUserSid);

        long bytes = 0;
        long count = 0;
        bool approximate = false;
        var items = new List<FindingItem>();
        foreach (RemovableProfile candidate in candidates)
        {
            DirectoryNode? node = ctx.Scan.FindDirectory(candidate.LocalPath);
            long size = node?.TotalAllocated ?? 0;
            if (node is null)
            {
                approximate = true;
            }

            bytes += size;
            count++;
            items.Add(new FindingItem
            {
                Kind = FindingItemKind.Profile,
                Path = candidate.LocalPath,
                DisplayName = candidate.AccountName,
                Bytes = size,
                ExternalId = candidate.Sid,
                ProfileSid = candidate.Sid,
                Note = "Last used " + candidate.LastUseUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
        }

        return new Estimate(bytes, approximate ? SizeConfidence.Approximate : SizeConfidence.Exact, count, items);
    }

    private static Estimate UnaccountedEstimate(EvalContext ctx)
    {
        List<FindingItem> items = ctx.Scan.AccessDeniedPaths
            .Take(MaxAccessDeniedItems)
            .Select(path => new FindingItem
            {
                Kind = FindingItemKind.Aggregate,
                Path = path,
                DisplayName = path,
                Bytes = 0,
            })
            .ToList();
        return new Estimate(ctx.Scan.UnaccountedBytes, SizeConfidence.Approximate, ctx.Scan.AccessDeniedCount, items);
    }

    /// <summary>.ost files in the target that were written in the last 30 days.</summary>
    private Estimate OutlookActiveEstimate(RuleDefinition rule, IReadOnlyList<UserProfileInfo> profiles, EvalContext ctx)
    {
        long cutoff = ctx.NowUtc.AddDays(-30).ToFileTimeUtc();
        Func<string, FileRecord, bool> predicate = (path, file) =>
            file.AttributedAllocated > 0
            && file.LastWriteFileTime >= cutoff
            && path.EndsWith(".ost", StringComparison.OrdinalIgnoreCase);

        var roots = new List<RootScan>();
        foreach (UserProfileInfo profile in profiles)
        {
            foreach (TargetDefinition target in rule.Targets)
            {
                foreach (string path in ctx.Resolver.Resolve(target.Path, profile))
                {
                    foreach (DirectoryNode node in _expander.ExpandInScan(path, ctx.Scan))
                    {
                        roots.Add(Walk(node, node.GetFullPath(), target.Recurse, predicate, true, ctx.Ct));
                    }
                }
            }
        }

        return Combine(roots, roots.SelectMany(root => root.Matches).Select(match => FileItem(match, false)).ToList());
    }

    private Estimate VirtualDisksEstimate(EvalContext ctx)
    {
        Func<string, FileRecord, bool> predicate = (_, file) =>
            file.Category == Category.VirtualDisks && file.AttributedAllocated > 0;
        RootScan root = Walk(ctx.Scan.Root, ctx.Scan.Root.Name, true, predicate, true, ctx.Ct);
        return Combine([root], root.Matches.Select(match => FileItem(match, false)).ToList());
    }

    private Estimate OneDrivePinnedEstimate(EvalContext ctx)
    {
        Func<string, FileRecord, bool> predicate = (_, file) =>
            (file.Flags & FileFlags.CloudPinned) != 0 && file.AttributedAllocated > 0;
        var roots = new List<RootScan>();
        foreach (OneDriveAccount account in ctx.Env.OneDriveAccounts)
        {
            DirectoryNode? top = ctx.Scan.FindDirectory(account.UserFolder);
            if (top is not null)
            {
                roots.Add(Walk(top, top.GetFullPath(), true, predicate, true, ctx.Ct));
            }
        }

        return Combine(roots, roots.SelectMany(root => root.Matches).Select(match => FileItem(match, false)).ToList());
    }

    /// <summary>When not elevated, counts the profiles we cannot read. Bytes are unknown.</summary>
    private Estimate OtherProfilesEstimate(EvalContext ctx)
    {
        if (ctx.Env.IsElevated)
        {
            return new Estimate(0, SizeConfidence.Unknown, 0, [], FindingStatus.NothingFound);
        }

        DirectoryNode? users = ctx.Scan.FindDirectory(_paths.UsersRoot);
        if (users is null)
        {
            return new Estimate(0, SizeConfidence.Unknown, 0, [], FindingStatus.NothingFound);
        }

        long count = users.Children.Count(child =>
            (child.Flags & NodeFlags.AccessDenied) != 0
            && !IsSharedProfileName(child.Name));
        return new Estimate(0, SizeConfidence.Unknown, count, [], count == 0 ? FindingStatus.NothingFound : null);
    }

    private static bool IsSharedProfileName(string name) =>
        name.Equals("Public", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Default", StringComparison.OrdinalIgnoreCase)
        || name.Equals("All Users", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Default User", StringComparison.OrdinalIgnoreCase);

    private static Estimate Combine(List<RootScan> roots, List<FindingItem> items)
    {
        long bytes = 0;
        long count = 0;
        bool rootDenied = false;
        bool anyDenied = false;
        foreach (RootScan root in roots)
        {
            bytes += root.Bytes;
            count += root.Count;
            rootDenied |= root.RootDenied;
            anyDenied |= root.AnyDenied;
        }

        SizeConfidence confidence = rootDenied ? SizeConfidence.Unknown
            : anyDenied ? SizeConfidence.Approximate
            : SizeConfidence.Exact;
        return new Estimate(bytes, confidence, count, items);
    }

    private static FindingItem FolderItem(string displayName, string path, long bytes, long count) => new()
    {
        Kind = FindingItemKind.FolderContents,
        Path = path,
        DisplayName = displayName,
        Bytes = bytes,
        FileCount = count,
        Note = count + " files",
    };

    private static int ParseInt(RuleDefinition rule, string name)
    {
        if (!rule.Action.Parameters.TryGetValue(name, out string? text)
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
        {
            throw new InvalidOperationException($"Rule {rule.Id} has no valid '{name}' parameter.");
        }

        return value;
    }
}
