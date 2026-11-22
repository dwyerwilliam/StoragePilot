using StoragePilot.Core.Model;

namespace StoragePilot.Core.Scanning;

internal static class Aggregator
{
    public static void Aggregate(DirectoryNode root)
    {
        // 1) Pre-order list. 2) Walk it backwards: every child is processed before its parent.
        var order = new List<DirectoryNode>();
        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode d = stack.Pop();
            order.Add(d);
            foreach (DirectoryNode child in d.Children)
            {
                stack.Push(child);
            }
        }

        for (int i = order.Count - 1; i >= 0; i--)
        {
            DirectoryNode d = order[i];
            long ownAllocated = 0, ownLogical = 0, fileCount = 0, dirCount = 0;
            long newest = d.LastWriteFileTime;

            foreach (ref readonly FileRecord f in d.Files.AsSpan())
            {
                if ((f.Flags & FileFlags.Removed) != 0) continue;
                ownAllocated += f.AttributedAllocated;
                ownLogical += f.AttributedLogical;
                fileCount++;
                if (f.LastWriteFileTime > newest) newest = f.LastWriteFileTime;
            }

            long totalAllocated = ownAllocated, totalLogical = ownLogical;
            foreach (DirectoryNode child in d.Children)
            {
                if ((child.Flags & NodeFlags.Removed) != 0) continue;
                totalAllocated += child.TotalAllocated;
                totalLogical += child.TotalLogical;
                fileCount += child.FileCount;
                dirCount += 1 + child.DirCount;
                if (child.NewestWriteFileTime > newest) newest = child.NewestWriteFileTime;
            }

            d.OwnAllocated = ownAllocated;
            d.TotalAllocated = totalAllocated;
            d.TotalLogical = totalLogical;
            d.FileCount = fileCount;
            d.DirCount = dirCount;
            d.NewestWriteFileTime = newest;
        }
    }
}
