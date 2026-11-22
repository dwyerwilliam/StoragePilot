using System.IO.Enumeration;
using StoragePilot.Core.Model;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Rules;

/// <summary>Expands a resolved target path, with optional wildcard directory segments, into real folders (§11.3).
/// Reparse points (junctions, symlinks, mount points) are never entered and never returned.</summary>
public sealed class TargetExpander
{
    private readonly Serilog.ILogger _log;

    public TargetExpander(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    /// <summary>Live mode: returns existing directories (or the file, for File targets). Never enters reparse points.</summary>
    public IReadOnlyList<string> ExpandLive(string resolvedPath)
    {
        string normalized = PathUtil.Normalize(resolvedPath);
        string root = PathUtil.SystemDriveRoot;
        if (!PathUtil.IsStrictlyUnder(normalized, root))
        {
            return [];
        }

        string[] segments = normalized.Substring(root.Length).Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = new List<string> { root };
        foreach (string segment in segments)
        {
            var next = new List<string>();
            foreach (string parent in current)
            {
                if (segment.Contains('*') || segment.Contains('?'))
                {
                    foreach (string child in EnumerateChildDirectories(parent))
                    {
                        if (FileSystemName.MatchesSimpleExpression(segment, Path.GetFileName(child), ignoreCase: true))
                        {
                            next.Add(child);
                        }
                    }
                }
                else
                {
                    string candidate = Path.Join(parent, segment);
                    if (Directory.Exists(candidate) || File.Exists(candidate))
                    {
                        next.Add(candidate);
                    }
                }
            }

            current = next.Where(path => !IsReparsePoint(path)).ToList();
            if (current.Count == 0)
            {
                return [];
            }
        }

        return current.Where(path => !PathUtil.PathEquals(path, root)).ToList();
    }

    /// <summary>Scan mode: returns matching DirectoryNodes from the scan tree (skips ReparsePointNotFollowed nodes).</summary>
    public IReadOnlyList<DirectoryNode> ExpandInScan(string resolvedPath, ScanResult scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        string normalized = PathUtil.Normalize(resolvedPath);
        string rootName = scan.Root.Name;
        if (!PathUtil.IsSameOrUnder(normalized, rootName))
        {
            return [];
        }

        string remainder = normalized.Substring(rootName.Length);
        string[] segments = remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = new List<DirectoryNode> { scan.Root };
        foreach (string segment in segments)
        {
            var next = new List<DirectoryNode>();
            bool wildcard = segment.Contains('*') || segment.Contains('?');
            foreach (DirectoryNode parent in current)
            {
                if (wildcard)
                {
                    foreach (DirectoryNode child in parent.Children)
                    {
                        if (FileSystemName.MatchesSimpleExpression(segment, child.Name, ignoreCase: true))
                        {
                            next.Add(child);
                        }
                    }
                }
                else
                {
                    DirectoryNode? child = parent.FindChild(segment);
                    if (child is not null)
                    {
                        next.Add(child);
                    }
                }
            }

            current = next.Where(node => (node.Flags & NodeFlags.ReparsePointNotFollowed) == 0).ToList();
            if (current.Count == 0)
            {
                return [];
            }
        }

        return current;
    }

    private static IEnumerable<string> EnumerateChildDirectories(string parent)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return Directory.EnumerateDirectories(parent, "*", options);
    }

    /// <summary>Fail safe on links (§11.3): decided from FILE_ATTRIBUTE_REPARSE_POINT only, never from the tag.
    /// If the attributes cannot be read, the item counts AS a reparse point, so it is neither entered nor returned.</summary>
    private bool IsReparsePoint(string fullPath)
    {
        try
        {
            return (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "Could not read attributes of {Path}. It is treated as a link and skipped.", fullPath);
            return true;
        }
    }
}
