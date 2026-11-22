using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Rules;

/// <summary>A file that passed a rule's filter, with its full path.</summary>
internal sealed record MatchedFile(string FullPath, FileRecord Record);

/// <summary>Totals for one expanded target root (a scanned folder, or a single file). Matches are kept only for PerItem rules.</summary>
internal sealed record RootScan(string RootPath, long Bytes, long Count, bool RootDenied, bool AnyDenied,
                                List<MatchedFile> Matches);

public sealed partial class RuleEvaluator
{
    /// <summary>Scan estimate (§12.8 step 4, "Scan"): resolve each target per profile, expand it in the scan tree,
    /// then walk the subtree applying FileFilter to each file.</summary>
    private Estimate ScanEstimate(RuleDefinition rule, IReadOnlyList<UserProfileInfo> profiles, EvalContext ctx)
    {
        bool keepMatches = rule.Action.ItemSelection == ItemSelection.PerItem;
        var roots = new List<RootScan>();
        if (profiles.Count == 0)
        {
            foreach (TargetDefinition target in rule.Targets)
            {
                roots.AddRange(ScanTarget(target, null, ctx, keepMatches));
            }
        }
        else
        {
            foreach (UserProfileInfo profile in profiles)
            {
                foreach (TargetDefinition target in rule.Targets)
                {
                    roots.AddRange(ScanTarget(target, profile, ctx, keepMatches));
                }
            }
        }

        return BuildScanEstimate(rule, roots);
    }

    private List<RootScan> ScanTarget(TargetDefinition target, UserProfileInfo? profile, EvalContext ctx, bool keepMatches)
    {
        var excludeFolders = new List<string>();
        foreach (string template in target.ExcludeFolders)
        {
            excludeFolders.AddRange(ctx.Resolver.Resolve(template, profile));
        }

        var filter = new FileFilter(target, excludeFolders, ctx.Options.UserExclusions, ctx.NowUtc);
        Func<string, FileRecord, bool> predicate = (path, file) =>
            filter.Matches(path, file.Name, file.Allocated, file.CreationFileTime, file.LastWriteFileTime, file.Attributes);

        var result = new List<RootScan>();
        foreach (string path in ctx.Resolver.Resolve(target.Path, profile))
        {
            ctx.Ct.ThrowIfCancellationRequested();
            if (target.Mode == TargetMode.File)
            {
                result.Add(ScanSingleFile(path, predicate, ctx, keepMatches));
                continue;
            }

            foreach (DirectoryNode node in _expander.ExpandInScan(path, ctx.Scan))
            {
                result.Add(Walk(node, node.GetFullPath(), target.Recurse, predicate, keepMatches, ctx.Ct));
            }
        }

        return result;
    }

    /// <summary>File targets name one file. A missing file contributes 0.</summary>
    private static RootScan ScanSingleFile(string path, Func<string, FileRecord, bool> predicate, EvalContext ctx, bool keepMatches)
    {
        NodeRef? node = ctx.Scan.FindNode(path);
        if (node is null || !node.Value.IsFile)
        {
            return new RootScan(path, 0, 0, false, false, []);
        }

        FileRecord file = node.Value.GetFile();
        if ((file.Flags & (FileFlags.HardLinkDuplicate | FileFlags.Removed)) != 0 || !predicate(path, file))
        {
            return new RootScan(path, 0, 0, false, false, []);
        }

        var matches = new List<MatchedFile>();
        if (keepMatches)
        {
            matches.Add(new MatchedFile(path, file));
        }

        return new RootScan(path, file.Allocated, 1, false, false, matches);
    }

    /// <summary>Walks one subtree with an explicit stack (G-19). Reparse points that were not followed and removed
    /// nodes are never entered. Files that were hard-link duplicates or removed are never counted.</summary>
    internal static RootScan Walk(DirectoryNode start, string startPath, bool recurse,
                                  Func<string, FileRecord, bool> predicate, bool keepMatches, CancellationToken ct)
    {
        bool rootDenied = (start.Flags & NodeFlags.AccessDenied) != 0;
        bool anyDenied = rootDenied;
        long bytes = 0;
        long count = 0;
        var matches = new List<MatchedFile>();
        var stack = new Stack<(DirectoryNode Dir, string Path)>();
        stack.Push((start, startPath));

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            (DirectoryNode dir, string dirPath) = stack.Pop();
            if ((dir.Flags & NodeFlags.AccessDenied) != 0)
            {
                anyDenied = true;
            }

            foreach (FileRecord file in dir.Files)
            {
                if ((file.Flags & (FileFlags.HardLinkDuplicate | FileFlags.Removed)) != 0)
                {
                    continue;
                }

                string fullPath = Path.Join(dirPath, file.Name);
                if (!predicate(fullPath, file))
                {
                    continue;
                }

                bytes += file.Allocated;
                count++;
                if (keepMatches)
                {
                    matches.Add(new MatchedFile(fullPath, file));
                }
            }

            if (!recurse)
            {
                continue;
            }

            foreach (DirectoryNode child in dir.Children)
            {
                if ((child.Flags & (NodeFlags.ReparsePointNotFollowed | NodeFlags.Removed)) != 0)
                {
                    continue;
                }

                stack.Push((child, Path.Join(dirPath, child.Name)));
            }
        }

        return new RootScan(startPath, bytes, count, rootDenied, anyDenied, matches);
    }

    /// <summary>Sums the roots. Confidence is Unknown when a root itself was denied, Approximate when any node was denied.</summary>
    private static Estimate BuildScanEstimate(RuleDefinition rule, List<RootScan> roots)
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

        var items = new List<FindingItem>();
        if (rule.Id is "user.old-outlook-ost" or "user.downloads-installers" or "user.large-files")
        {
            bool outlook = rule.Id == "user.old-outlook-ost";
            foreach (RootScan root in roots)
            {
                foreach (MatchedFile match in root.Matches)
                {
                    items.Add(FileItem(match, outlook));
                }
            }
        }
        else if (rule.Id == "machine.setup-leftovers")
        {
            foreach (RootScan root in roots.Where(root => root.Count > 0))
            {
                items.Add(FolderItem(root, FindingItemKind.WholeFolder));
            }
        }
        else if (rule.Action.ItemSelection == ItemSelection.Bulk || rule.Id == "user.dev-caches")
        {
            foreach (RootScan root in roots.Where(root => root.Count > 0))
            {
                items.Add(FolderItem(root, FindingItemKind.FolderContents));
            }
        }

        return new Estimate(bytes, confidence, count, items);
    }

    private static FindingItem FileItem(MatchedFile match, bool outlook)
    {
        FileRecord file = match.Record;
        string? note = null;
        if (outlook)
        {
            DateTime written = DateTime.FromFileTimeUtc(file.LastWriteFileTime).ToLocalTime();
            note = "Last updated " + written.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }

        return new FindingItem
        {
            Kind = FindingItemKind.File,
            Path = match.FullPath,
            DisplayName = file.Name,
            Bytes = file.Allocated,
            LogicalBytes = file.Logical,
            FileCount = 1,
            LastWriteFileTime = file.LastWriteFileTime,
            Note = note,
        };
    }

    private static FindingItem FolderItem(RootScan root, FindingItemKind kind)
    {
        string name = Path.GetFileName(root.RootPath);
        return new FindingItem
        {
            Kind = kind,
            Path = root.RootPath,
            DisplayName = string.IsNullOrEmpty(name) ? root.RootPath : name,
            Bytes = root.Bytes,
            FileCount = root.Count,
        };
    }
}
