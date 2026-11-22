using StoragePilot.Core.Native;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Scanning;

namespace StoragePilot.Core.Cleanup;

/// <summary>One file found by SafeTreeWalker, with the same attributes and sizes the scan used.</summary>
internal readonly record struct WalkedFile(string FullPath, string Name, long Allocated, long Logical,
                                           uint Attributes, long CreationFileTime, long LastWriteFileTime);

/// <summary>Walks a tree for deletion (TECHNICAL_SPEC 15.4). It uses DirectoryEnumerator and an explicit stack, never
/// recursion, and never enters a reparse point unless the caller allows cloud folders.</summary>
internal static class SafeTreeWalker
{
    /// <summary>Yields files under root. Never enters reparse-point directories (unless allowCloudFolders and the tag is cloud).</summary>
    public static IEnumerable<WalkedFile> EnumerateFiles(string root, bool recurse, bool allowCloudFolders, CancellationToken ct)
    {
        string normalizedRoot = PathUtil.Normalize(root);
        byte[] buffer = new byte[DirectoryEnumerator.BufferSize];
        var entries = new List<RawEntry>();
        var pending = new Stack<string>();
        pending.Push(normalizedRoot);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string directory = pending.Pop();
            if (DirectoryEnumerator.Enumerate(directory, buffer, entries, out _) != EnumStatus.Ok)
            {
                continue; // Unreadable or vanished folders are skipped, as in the scan.
            }

            foreach (RawEntry entry in entries)
            {
                string fullPath = Path.Join(directory, entry.Name);
                if (entry.IsDirectory)
                {
                    if (recurse && CanEnter(entry, allowCloudFolders))
                    {
                        pending.Push(fullPath);
                    }

                    continue;
                }

                yield return new WalkedFile(fullPath, entry.Name, entry.Allocated, entry.Logical,
                                            entry.Attributes, entry.CreationFileTime, entry.LastWriteFileTime);
            }
        }
    }

    /// <summary>Directories under root (excluding root), deepest first. Never enters reparse points.</summary>
    public static IEnumerable<string> EnumerateDirectoriesDeepestFirst(string root, CancellationToken ct)
    {
        string normalizedRoot = PathUtil.Normalize(root);
        byte[] buffer = new byte[DirectoryEnumerator.BufferSize];
        var entries = new List<RawEntry>();
        var pending = new Stack<string>();
        var found = new List<string>();
        pending.Push(normalizedRoot);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string directory = pending.Pop();
            if (DirectoryEnumerator.Enumerate(directory, buffer, entries, out _) != EnumStatus.Ok)
            {
                continue;
            }

            foreach (RawEntry entry in entries)
            {
                if (!entry.IsDirectory || TraversalPolicy.Decide(entry.Attributes, entry.ReparseTag) != TraversalDecision.Traverse)
                {
                    continue;
                }

                string child = Path.Join(directory, entry.Name);
                found.Add(child);
                pending.Push(child);
            }
        }

        // Pre-order reversed: every folder appears after all of its subfolders.
        found.Reverse();
        return found;
    }

    private static bool CanEnter(RawEntry entry, bool allowCloudFolders)
    {
        TraversalDecision decision = TraversalPolicy.Decide(entry.Attributes, entry.ReparseTag);
        return decision == TraversalDecision.Traverse
               || (allowCloudFolders && decision == TraversalDecision.TraverseCloud);
    }
}
