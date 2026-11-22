namespace StoragePilot.Core.Model;

public enum NodeKind : byte { Directory, File, FreeSpace, Unaccounted }

/// <summary>Points at a directory, a file (directory + index), or a pseudo block. Value type, cheap to copy.</summary>
public readonly record struct NodeRef(NodeKind Kind, DirectoryNode? Directory, int FileIndex)
{
    public static NodeRef ForDirectory(DirectoryNode directory) => new(NodeKind.Directory, directory, -1);
    public static NodeRef ForFile(DirectoryNode parent, int fileIndex) => new(NodeKind.File, parent, fileIndex);
    public static NodeRef FreeSpace { get; } = new(NodeKind.FreeSpace, null, -1);
    public static NodeRef Unaccounted { get; } = new(NodeKind.Unaccounted, null, -1);

    public bool IsDirectory => Kind == NodeKind.Directory && Directory is not null;
    public bool IsFile => Kind == NodeKind.File && Directory is not null && FileIndex >= 0;

    public FileRecord GetFile() => IsFile ? Directory!.Files[FileIndex] : throw new InvalidOperationException("Not a file.");

    public string GetName() => Kind switch
    {
        NodeKind.Directory => Directory!.Name,
        NodeKind.File => Directory!.Files[FileIndex].Name,
        NodeKind.FreeSpace => "Free space",
        _ => "Unknown space",
    };

    public string? GetFullPath() => Kind switch
    {
        NodeKind.Directory => Directory!.GetFullPath(),
        NodeKind.File => Path.Join(Directory!.GetFullPath(), Directory.Files[FileIndex].Name),
        _ => null,
    };
}
