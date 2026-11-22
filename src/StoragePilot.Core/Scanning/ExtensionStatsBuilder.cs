using StoragePilot.Core.Model;

namespace StoragePilot.Core.Scanning;

internal static class ExtensionStatsBuilder
{
    /// <summary>
    /// Per-extension totals for every file that is counted (not a hard-link duplicate, not removed).
    /// Sorted by bytes, largest first. Id 0 has the empty extension name (shown as "(no extension)" in the UI).
    /// </summary>
    public static IReadOnlyList<ExtensionStat> Build(DirectoryNode root, ExtensionTable extensions)
    {
        long[] bytes = new long[extensions.Count];
        long[] counts = new long[extensions.Count];

        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode dir = stack.Pop();
            foreach (ref readonly FileRecord f in dir.Files.AsSpan())
            {
                if ((f.Flags & (FileFlags.HardLinkDuplicate | FileFlags.Removed)) != 0) continue;
                bytes[f.ExtensionId] += f.Allocated;
                counts[f.ExtensionId]++;
            }

            foreach (DirectoryNode child in dir.Children)
            {
                stack.Push(child);
            }
        }

        var result = new List<ExtensionStat>();
        for (int id = 0; id < counts.Length; id++)
        {
            if (counts[id] > 0)
            {
                result.Add(new ExtensionStat((ushort)id, extensions.GetName((ushort)id), bytes[id], counts[id]));
            }
        }

        result.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        return result;
    }
}
