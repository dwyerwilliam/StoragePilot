using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Model;
using StoragePilot.Core.Treemap;

namespace StoragePilot.App.ViewModels;

/// <summary>Sort column of the tree grid.</summary>
public enum TreeSortColumn { Name, Size, Modified, Items }

/// <summary>
/// A flattened tree in one ObservableCollection (§18.6, Explore). WPF TreeView is not used: it is too slow
/// for large trees. Every walk uses an explicit stack (G-19).
/// </summary>
public sealed partial class TreeGridViewModel : ObservableObject
{
    private const int MaxFilesPerDirectory = 1000;
    private const int MaxSearchMatches = 500;

    private readonly HashSet<DirectoryNode> _expanded = new();
    private DirectoryNode? _root;
    private HashSet<DirectoryNode>? _filterDirectories;
    private HashSet<NodeRef>? _filterFiles;
    private TreeSortColumn _sortColumn = TreeSortColumn.Size;
    private bool _sortDescending = true;

    [ObservableProperty] private bool _searchCapped;

    /// <summary>Gives each row its rule badge (set by ExploreViewModel before Load).</summary>
    public Func<NodeRef, string?>? BadgeLookup { get; set; }

    public ObservableCollection<TreeRowViewModel> Rows { get; } = new();

    /// <summary>Raised after RevealNode made a row visible. The view scrolls it into view.</summary>
    public event EventHandler<TreeRowViewModel>? RowRevealed;

    /// <summary>True while the rows show search results instead of the expanded tree.</summary>
    public bool IsFiltering => _filterDirectories is not null;

    /// <summary>Shows the root row, expanded.</summary>
    public void Load(DirectoryNode root)
    {
        _root = root;
        _expanded.Clear();
        _expanded.Add(root);
        _filterDirectories = null;
        _filterFiles = null;
        SearchCapped = false;
        Rebuild();
    }

    /// <summary>Clicking a column sorts by it. A second click on the same column reverses the order.</summary>
    public void SortBy(TreeSortColumn column)
    {
        bool descending = column == _sortColumn ? !_sortDescending : column != TreeSortColumn.Name;
        Sort(column, descending);
    }

    /// <summary>Reloads the rows after the data changed (for example after a recycle), keeping the expanded rows (18.6).</summary>
    public void Refresh() => Rebuild();

    public void Sort(TreeSortColumn column, bool descending)
    {
        _sortColumn = column;
        _sortDescending = descending;
        Rebuild();
    }

    /// <summary>Inserts the children of a directory row after it. Remembers the expanded state.</summary>
    public void Expand(TreeRowViewModel row)
    {
        if (IsFiltering || row.IsExpanded || !row.HasChildren || row.Icon == TreeRowIcon.Aggregate || !row.Node.IsDirectory)
        {
            return;
        }

        int index = Rows.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        DirectoryNode dir = row.Node.Directory!;
        _expanded.Add(dir);
        row.IsExpanded = true;

        List<TreeRowViewModel> subtree = BuildSubtree(ChildrenOf(dir), row.Depth + 1);
        for (int i = 0; i < subtree.Count; i++)
        {
            Rows.Insert(index + 1 + i, subtree[i]);
        }
    }

    /// <summary>Removes the descendant rows of a directory row. Keeps the rows' expanded state for later.</summary>
    public void Collapse(TreeRowViewModel row)
    {
        if (IsFiltering || !row.IsExpanded)
        {
            return;
        }

        row.IsExpanded = false;
        if (row.Node.IsDirectory)
        {
            _expanded.Remove(row.Node.Directory!);
        }

        int index = Rows.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        while (index + 1 < Rows.Count && Rows[index + 1].Depth > row.Depth)
        {
            Rows.RemoveAt(index + 1);
        }
    }

    [RelayCommand]
    private void Toggle(TreeRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (row.IsExpanded)
        {
            Collapse(row);
        }
        else
        {
            Expand(row);
        }
    }

    /// <summary>The nearest row above with a smaller depth. Used by the Left arrow key.</summary>
    public TreeRowViewModel? ParentOf(TreeRowViewModel row)
    {
        int index = Rows.IndexOf(row);
        for (int i = index - 1; i >= 0; i--)
        {
            if (Rows[i].Depth < row.Depth)
            {
                return Rows[i];
            }
        }

        return null;
    }

    /// <summary>Expands the ancestors of a node and returns its row, or null if it is not shown.</summary>
    public TreeRowViewModel? RevealNode(NodeRef node)
    {
        if (_root is null || !node.IsDirectory && !node.IsFile)
        {
            return null;
        }

        // Collect the ancestor directories, root first.
        var chain = new List<DirectoryNode>();
        for (DirectoryNode? current = node.IsFile ? node.Directory : node.Directory?.Parent; current is not null; current = current.Parent)
        {
            chain.Add(current);
        }

        chain.Reverse();
        foreach (DirectoryNode ancestor in chain)
        {
            TreeRowViewModel? row = FindDirectoryRow(ancestor);
            if (row is null)
            {
                return null;
            }

            Expand(row);
        }

        TreeRowViewModel? target = Rows.FirstOrDefault(r => r.Icon != TreeRowIcon.Aggregate && r.Node == node);
        if (target is not null)
        {
            RowRevealed?.Invoke(this, target);
        }

        return target;
    }

    /// <summary>Walks the whole tree on a background thread and shows the matches with their ancestors.</summary>
    public async Task ApplyFilterAsync(string? text, CancellationToken cancellationToken)
    {
        if (_root is null)
        {
            return;
        }

        string needle = text?.Trim() ?? string.Empty;
        if (needle.Length == 0)
        {
            _filterDirectories = null;
            _filterFiles = null;
            SearchCapped = false;
            Rebuild();
            return;
        }

        DirectoryNode root = _root;
        SearchResult found = await Task.Run(() => CollectMatches(root, needle, cancellationToken), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        _filterDirectories = found.Directories;
        _filterFiles = found.Files;
        SearchCapped = found.Capped;
        Rebuild();
    }

    private sealed record SearchResult(HashSet<DirectoryNode> Directories, HashSet<NodeRef> Files, bool Capped);

    /// <summary>One child of a directory, or the aggregate row that stands for the files beyond the first 1,000.</summary>
    private readonly record struct Child(NodeRef Node, bool IsAggregate, long AggregateCount, long AggregateBytes);

    private static SearchResult CollectMatches(DirectoryNode root, string needle, CancellationToken cancellationToken)
    {
        var directories = new HashSet<DirectoryNode> { root };
        var files = new HashSet<NodeRef>();
        int count = 0;
        bool capped = false;

        var stack = new Stack<DirectoryNode>();
        stack.Push(root);

        while (stack.Count > 0 && !capped)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DirectoryNode dir = stack.Pop();

            if (dir != root && !IsRemoved(dir) && dir.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                if (count == MaxSearchMatches)
                {
                    capped = true;
                    break;
                }

                count++;
                AddWithAncestors(directories, dir);
            }

            for (int i = 0; i < dir.Files.Length; i++)
            {
                FileRecord file = dir.Files[i];
                if ((file.Flags & FileFlags.Removed) != 0 || !file.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (count == MaxSearchMatches)
                {
                    capped = true;
                    break;
                }

                count++;
                files.Add(NodeRef.ForFile(dir, i));
                AddWithAncestors(directories, dir);
            }

            foreach (DirectoryNode child in dir.Children)
            {
                stack.Push(child);
            }
        }

        return new SearchResult(directories, files, capped);
    }

    private static void AddWithAncestors(HashSet<DirectoryNode> directories, DirectoryNode dir)
    {
        DirectoryNode? current = dir;
        while (current is not null && directories.Add(current))
        {
            current = current.Parent;
        }
    }

    /// <summary>Builds the visible rows for the whole tree, in pre-order, from the expanded state.</summary>
    private void Rebuild()
    {
        Rows.Clear();
        if (_root is null)
        {
            return;
        }

        var top = new List<Child> { new(NodeRef.ForDirectory(_root), false, 0, 0) };
        List<TreeRowViewModel> rows = BuildSubtree(top, 0);

        if (IsFiltering && SearchCapped)
        {
            rows.Add(new TreeRowViewModel
            {
                Node = NodeRef.ForDirectory(_root),
                Depth = 0,
                Name = "Showing the first 500 matches",
                Icon = TreeRowIcon.Aggregate,
            });
        }

        foreach (TreeRowViewModel row in rows)
        {
            Rows.Add(row);
        }
    }

    /// <summary>Explicit-stack pre-order walk. Children of an expanded row are pushed in reverse.</summary>
    private List<TreeRowViewModel> BuildSubtree(List<Child> topLevel, int topDepth)
    {
        var result = new List<TreeRowViewModel>();
        var stack = new Stack<(Child Child, int Depth)>();
        for (int i = topLevel.Count - 1; i >= 0; i--)
        {
            stack.Push((topLevel[i], topDepth));
        }

        while (stack.Count > 0)
        {
            (Child child, int depth) = stack.Pop();
            TreeRowViewModel row = CreateRow(child, depth);
            result.Add(row);

            if (child.IsAggregate || !child.Node.IsDirectory || !row.IsExpanded)
            {
                continue;
            }

            List<Child> kids = ChildrenOf(child.Node.Directory!);
            for (int i = kids.Count - 1; i >= 0; i--)
            {
                stack.Push((kids[i], depth + 1));
            }
        }

        return result;
    }

    private List<Child> ChildrenOf(DirectoryNode dir)
    {
        var directories = new List<Child>();
        foreach (DirectoryNode child in dir.Children)
        {
            if (IsRemoved(child) || (IsFiltering && !_filterDirectories!.Contains(child)))
            {
                continue;
            }

            directories.Add(new Child(NodeRef.ForDirectory(child), false, 0, 0));
        }

        var files = new List<(int Index, FileRecord File)>();
        for (int i = 0; i < dir.Files.Length; i++)
        {
            FileRecord file = dir.Files[i];
            if ((file.Flags & FileFlags.Removed) != 0)
            {
                continue;
            }

            if (IsFiltering && !_filterFiles!.Contains(NodeRef.ForFile(dir, i)))
            {
                continue;
            }

            files.Add((i, file));
        }

        // Past 1,000 files, keep the largest and add one aggregate row (§18.6).
        long extraCount = 0;
        long extraBytes = 0;
        bool aggregate = false;
        if (!IsFiltering && files.Count > MaxFilesPerDirectory)
        {
            files.Sort((a, b) => b.File.AttributedAllocated.CompareTo(a.File.AttributedAllocated));
            for (int k = MaxFilesPerDirectory; k < files.Count; k++)
            {
                extraBytes += files[k].File.AttributedAllocated;
                extraCount++;
            }

            files.RemoveRange(MaxFilesPerDirectory, files.Count - MaxFilesPerDirectory);
            aggregate = true;
        }

        var children = new List<Child>(directories.Count + files.Count + 1);
        foreach (var file in files)
        {
            children.Add(new Child(NodeRef.ForFile(dir, file.Index), false, 0, 0));
        }

        children.AddRange(directories);
        children.Sort(CompareChildren);

        if (aggregate)
        {
            children.Add(new Child(NodeRef.ForDirectory(dir), true, extraCount, extraBytes));
        }

        return children;
    }

    private int CompareChildren(Child x, Child y)
    {
        (string nameX, long sizeX, long modifiedX, long itemsX) = Keys(x.Node);
        (string nameY, long sizeY, long modifiedY, long itemsY) = Keys(y.Node);

        int result = _sortColumn switch
        {
            TreeSortColumn.Name => string.Compare(nameX, nameY, StringComparison.OrdinalIgnoreCase),
            TreeSortColumn.Modified => modifiedX.CompareTo(modifiedY),
            TreeSortColumn.Items => itemsX.CompareTo(itemsY),
            _ => sizeX.CompareTo(sizeY),
        };

        return _sortDescending ? -result : result;
    }

    private static (string Name, long Size, long Modified, long Items) Keys(NodeRef node)
    {
        if (node.IsDirectory)
        {
            DirectoryNode dir = node.Directory!;
            return (dir.Name, dir.TotalAllocated, dir.NewestWriteFileTime, dir.FileCount + dir.DirCount);
        }

        FileRecord file = node.GetFile();
        return (file.Name, file.AttributedAllocated, file.LastWriteFileTime, 1);
    }

    private TreeRowViewModel CreateRow(Child child, int depth)
    {
        if (child.IsAggregate)
        {
            return new TreeRowViewModel
            {
                Node = child.Node,
                Depth = depth,
                Name = $"{child.AggregateCount:N0} more files ({SizeFormatter.Format(child.AggregateBytes)})",
                SizeOnDisk = child.AggregateBytes,
                Files = child.AggregateCount,
                Items = child.AggregateCount,
                Icon = TreeRowIcon.Aggregate,
            };
        }

        NodeRef node = child.Node;
        if (node.IsDirectory)
        {
            DirectoryNode dir = node.Directory!;
            long parentTotal = dir.Parent?.TotalAllocated ?? 0;
            double percent = ReferenceEquals(dir, _root)
                ? 1
                : parentTotal > 0 ? (double)dir.TotalAllocated / parentTotal : 0;

            return new TreeRowViewModel
            {
                Node = node,
                RuleBadge = BadgeLookup?.Invoke(node),
                Depth = depth,
                Name = dir.Name,
                IsExpanded = IsShownExpanded(dir),
                HasChildren = dir.Children.Count > 0 || dir.Files.Length > 0,
                SizeOnDisk = dir.TotalAllocated,
                Size = dir.TotalLogical,
                PercentOfParent = Math.Clamp(percent, 0, 1),
                Items = dir.FileCount + dir.DirCount,
                Files = dir.FileCount,
                LastModifiedLocal = ToLocal(dir.NewestWriteFileTime),
                Category = dir.Category,
                CategoryText = ColorPalette.LegendLabel(dir.Category),
                Icon = DirectoryIcon(dir),
            };
        }

        FileRecord file = node.GetFile();
        long parentBytes = node.Directory!.TotalAllocated;
        return new TreeRowViewModel
        {
            Node = node,
            RuleBadge = BadgeLookup?.Invoke(node),
            Depth = depth,
            Name = file.Name,
            SizeOnDisk = file.AttributedAllocated,
            Size = file.AttributedLogical,
            PercentOfParent = parentBytes > 0 ? Math.Clamp((double)file.AttributedAllocated / parentBytes, 0, 1) : 0,
            Items = 1,
            Files = 1,
            LastModifiedLocal = ToLocal(file.LastWriteFileTime),
            Category = file.Category,
            CategoryText = ColorPalette.LegendLabel(file.Category),
            Icon = (file.Flags & FileFlags.CloudOnlineOnly) != 0 ? TreeRowIcon.Cloud
                 : (file.Flags & FileFlags.ReparsePoint) != 0 ? TreeRowIcon.Link
                 : TreeRowIcon.File,
        };
    }

    private bool IsShownExpanded(DirectoryNode dir)
    {
        return IsFiltering ? _filterDirectories!.Contains(dir) : _expanded.Contains(dir);
    }

    private TreeRowViewModel? FindDirectoryRow(DirectoryNode dir)
    {
        return Rows.FirstOrDefault(r => r.Icon != TreeRowIcon.Aggregate
                                        && r.Node.IsDirectory
                                        && ReferenceEquals(r.Node.Directory, dir));
    }

    private static TreeRowIcon DirectoryIcon(DirectoryNode dir)
    {
        if ((dir.Flags & NodeFlags.ReparsePointNotFollowed) != 0)
        {
            return TreeRowIcon.Link;
        }

        if ((dir.Flags & NodeFlags.CloudFolder) != 0)
        {
            return TreeRowIcon.Cloud;
        }

        return (dir.Flags & NodeFlags.AccessDenied) != 0 ? TreeRowIcon.Locked : TreeRowIcon.Folder;
    }

    private static bool IsRemoved(DirectoryNode dir) => (dir.Flags & NodeFlags.Removed) != 0;

    private static DateTime? ToLocal(long fileTimeUtc)
    {
        return fileTimeUtc > 0 ? DateTime.FromFileTimeUtc(fileTimeUtc).ToLocalTime() : null;
    }
}
