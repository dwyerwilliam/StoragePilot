namespace StoragePilot.Core.Model;

/// <summary>A folder in the scan tree.</summary>
public sealed class DirectoryNode
{
    private Dictionary<string, DirectoryNode>? _childIndex;

    public DirectoryNode(string name, DirectoryNode? parent, uint attributes, uint reparseTag,
                         long creationFileTime, long lastWriteFileTime)
    {
        Name = name;
        Parent = parent;
        Depth = parent is null ? 0 : parent.Depth + 1;
        Attributes = attributes;
        ReparseTag = reparseTag;
        CreationFileTime = creationFileTime;
        LastWriteFileTime = lastWriteFileTime;
    }

    /// <summary>"C:\" for the root; otherwise the folder name only.</summary>
    public string Name { get; }
    public DirectoryNode? Parent { get; }
    public int Depth { get; }
    public uint Attributes { get; }
    public uint ReparseTag { get; }
    public long CreationFileTime { get; }
    public long LastWriteFileTime { get; }

    /// <summary>Written only by the scanner worker that enumerated this directory (§8.5).</summary>
    public List<DirectoryNode> Children { get; } = new();

    /// <summary>Written only by the scanner worker that enumerated this directory (§8.5).</summary>
    public FileRecord[] Files { get; set; } = Array.Empty<FileRecord>();

    public NodeFlags Flags { get; set; }
    public Category Category { get; set; }

    // ---- Aggregates: written ONLY by Aggregator (§8.10) and ScanResult.ApplyRemoval (§6.8). ----
    public long TotalAllocated { get; set; }
    public long TotalLogical { get; set; }
    public long OwnAllocated { get; set; }
    public long FileCount { get; set; }
    public long DirCount { get; set; }
    public long NewestWriteFileTime { get; set; }

    public bool IsRoot => Parent is null;

    /// <summary>Builds the full path by walking up to the root. Example: "C:\Windows\Temp".</summary>
    public string GetFullPath()
    {
        if (Parent is null)
        {
            return Name;
        }

        var parts = new string[Depth];
        DirectoryNode node = this;
        for (int i = Depth - 1; i >= 0; i--)
        {
            parts[i] = node.Name;
            node = node.Parent!; // non-null: Depth counts the ancestors
        }

        string rest = string.Join('\\', parts);
        return node.Name.EndsWith('\\') ? node.Name + rest : node.Name + "\\" + rest;
    }

    /// <summary>Finds a direct child folder by name (case-insensitive). Call only after the scan completes.</summary>
    public DirectoryNode? FindChild(string name)
    {
        if (Children.Count <= 32)
        {
            foreach (DirectoryNode child in Children)
            {
                if (string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return child;
                }
            }

            return null;
        }

        _childIndex ??= BuildIndex();
        return _childIndex.TryGetValue(name, out DirectoryNode? found) ? found : null;
    }

    /// <summary>Must be called whenever Children changes after the scan.</summary>
    internal void InvalidateChildIndex() => _childIndex = null;

    private Dictionary<string, DirectoryNode> BuildIndex()
    {
        var index = new Dictionary<string, DirectoryNode>(Children.Count, StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryNode child in Children)
        {
            index.TryAdd(child.Name, child);
        }

        return index;
    }
}
