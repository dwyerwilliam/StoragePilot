using StoragePilot.Core.Model;

namespace StoragePilot.Core.Scanning;

/// <summary>Sorts every directory's children and files by name, so the hard link walk is deterministic (spec 8.9).</summary>
internal static class TreeSorter
{
    /// <summary>Sorts every Children and Files array by Name (OrdinalIgnoreCase). Uses an explicit stack.</summary>
    public static void SortByName(DirectoryNode root)
    {
        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode dir = stack.Pop();
            dir.Children.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            if (dir.Files.Length > 1)
            {
                Array.Sort(dir.Files, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            }

            foreach (DirectoryNode child in dir.Children)
            {
                stack.Push(child);
            }
        }
    }
}
