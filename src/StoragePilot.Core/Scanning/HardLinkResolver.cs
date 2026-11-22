using StoragePilot.Core.Model;

namespace StoragePilot.Core.Scanning;

internal static class HardLinkResolver
{
    /// <summary>Marks every non-first occurrence of a FileId as HardLinkDuplicate. Requires TreeSorter first.</summary>
    public static void Resolve(DirectoryNode root, long fileCountHint)
    {
        var seen = new HashSet<long>((int)Math.Min(fileCountHint, 50_000_000));
        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode dir = stack.Pop();
            FileRecord[] files = dir.Files;
            for (int i = 0; i < files.Length; i++)
            {
                long id = files[i].FileId;
                if (id != 0 && !seen.Add(id))
                {
                    files[i].Flags |= FileFlags.HardLinkDuplicate; // modify the array element in place
                }
            }

            // Push in reverse so children pop in ascending name order (deterministic pre-order DFS).
            for (int c = dir.Children.Count - 1; c >= 0; c--)
            {
                stack.Push(dir.Children[c]);
            }
        }
    }
}
