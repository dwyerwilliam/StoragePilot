using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Model;

/// <summary>Everything a scan produced. Immutable after post-processing except ApplyRemoval and IsStale.</summary>
public sealed class ScanResult
{
    public required DirectoryNode Root { get; init; }
    public required VolumeInfo Volume { get; init; }
    public required ExtensionTable Extensions { get; init; }
    public required IReadOnlyList<ExtensionStat> ExtensionStats { get; init; }
    public required DateTime StartedUtc { get; init; }
    public required TimeSpan Duration { get; init; }
    public required bool WasElevated { get; init; }
    public required bool HardLinksResolved { get; init; }
    public required long FilesScanned { get; init; }
    public required long DirectoriesScanned { get; init; }
    public required long AccessDeniedCount { get; init; }
    public required long ErrorCount { get; init; }
    public required IReadOnlyList<string> AccessDeniedPaths { get; init; } // first 500 only

    /// <summary>Set to true after any cleanup or manual delete (FR-CLN-11).</summary>
    public bool IsStale { get; set; }

    /// <summary>Used space the scan could not attribute (FR-SCN-10). Never negative.</summary>
    public long UnaccountedBytes => Math.Max(0, Volume.UsedBytes - Root.TotalAllocated);

    /// <summary>Finds a directory by full path. Returns null if not in the tree.</summary>
    public DirectoryNode? FindDirectory(string fullPath)
    {
        string normalized = PathUtil.Normalize(fullPath);
        if (PathUtil.PathEquals(normalized, Root.Name))
        {
            return Root;
        }

        if (!PathUtil.IsSameOrUnder(normalized, Root.Name))
        {
            return null;
        }

        string remainder = normalized.Substring(Root.Name.Length);
        DirectoryNode current = Root;
        foreach (string segment in remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            DirectoryNode? child = current.FindChild(segment);
            if (child is null)
            {
                return null;
            }

            current = child;
        }

        return current;
    }

    /// <summary>Finds a file or directory by full path.</summary>
    public NodeRef? FindNode(string fullPath)
    {
        DirectoryNode? directory = FindDirectory(fullPath);
        if (directory is not null)
        {
            return NodeRef.ForDirectory(directory);
        }

        string normalized = PathUtil.Normalize(fullPath);
        string? parentPath = Path.GetDirectoryName(normalized);
        if (parentPath is null)
        {
            return null;
        }

        DirectoryNode? parent = FindDirectory(parentPath);
        if (parent is null)
        {
            return null;
        }

        string name = Path.GetFileName(normalized);
        for (int i = 0; i < parent.Files.Length; i++)
        {
            if (string.Equals(parent.Files[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return NodeRef.ForFile(parent, i);
            }
        }

        return null;
    }

    /// <summary>Marks a node removed and subtracts its sizes from all ancestors.</summary>
    public void ApplyRemoval(NodeRef node)
    {
        if (node.IsFile)
        {
            DirectoryNode dir = node.Directory!;
            if ((dir.Files[node.FileIndex].Flags & FileFlags.Removed) != 0)
            {
                IsStale = true;
                return;
            }

            // Read the attributed sizes before the Removed flag is set (they are 0 once removed).
            long allocated = dir.Files[node.FileIndex].AttributedAllocated;
            long logical = dir.Files[node.FileIndex].AttributedLogical;
            dir.Files[node.FileIndex].Flags |= FileFlags.Removed;
            dir.OwnAllocated -= allocated;

            for (DirectoryNode? current = dir; current is not null; current = current.Parent)
            {
                current.TotalAllocated -= allocated;
                current.TotalLogical -= logical;
                current.FileCount -= 1;
            }
        }
        else if (node.IsDirectory)
        {
            DirectoryNode target = node.Directory!;
            if (target.Parent is null)
            {
                throw new InvalidOperationException("The root directory cannot be removed.");
            }

            if ((target.Flags & NodeFlags.Removed) != 0)
            {
                IsStale = true;
                return;
            }

            long allocated = target.TotalAllocated;
            long logical = target.TotalLogical;
            long files = target.FileCount;
            long dirs = target.DirCount + 1;

            target.Parent.Children.Remove(target);
            target.Parent.InvalidateChildIndex();
            target.Flags |= NodeFlags.Removed;

            for (DirectoryNode? current = target.Parent; current is not null; current = current.Parent)
            {
                current.TotalAllocated -= allocated;
                current.TotalLogical -= logical;
                current.FileCount -= files;
                current.DirCount -= dirs;
            }
        }
        else
        {
            throw new ArgumentException("Only files and directories can be removed.", nameof(node));
        }

        IsStale = true;
    }
}
