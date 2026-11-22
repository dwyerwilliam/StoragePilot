namespace StoragePilot.Core.Model;

/// <summary>Compact per-file record. Stored in arrays on DirectoryNode to keep memory low (NFR-02).</summary>
public struct FileRecord
{
    public string Name;               // file name only, never a path
    public long Logical;              // EndOfFile in bytes
    public long Allocated;            // AllocationSize in bytes ("size on disk")
    public long CreationFileTime;     // FILETIME UTC (100 ns since 1601-01-01); 0 = unknown
    public long LastWriteFileTime;    // FILETIME UTC; 0 = unknown
    public long FileId;               // NTFS file reference number; equal for all hard links of one file
    public uint Attributes;           // raw FILE_ATTRIBUTE_* bits
    public ushort ExtensionId;        // index into ExtensionTable; 0 = no extension
    public Category Category;
    public FileFlags Flags;

    /// <summary>Size on disk counted toward totals. 0 for hard-link duplicates and removed files.</summary>
    public readonly long AttributedAllocated =>
        (Flags & (FileFlags.HardLinkDuplicate | FileFlags.Removed)) != 0 ? 0 : Allocated;

    /// <summary>Logical size counted toward totals. 0 for hard-link duplicates and removed files.</summary>
    public readonly long AttributedLogical =>
        (Flags & (FileFlags.HardLinkDuplicate | FileFlags.Removed)) != 0 ? 0 : Logical;

    /// <summary>Age reference: the newer of creation and last-write time (§12.5).</summary>
    public readonly long NewestTimestamp => Math.Max(CreationFileTime, LastWriteFileTime);
}
