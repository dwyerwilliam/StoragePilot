namespace StoragePilot.Core.Native;

/// <summary>One directory entry as returned by the OS, before it becomes a DirectoryNode or FileRecord.</summary>
internal readonly record struct RawEntry(
    string Name, uint Attributes, uint ReparseTag, long Logical, long Allocated,
    long CreationFileTime, long LastWriteFileTime, long FileId)
{
    public bool IsDirectory => (Attributes & Win32Constants.FILE_ATTRIBUTE_DIRECTORY) != 0;
    public bool IsReparsePoint => (Attributes & Win32Constants.FILE_ATTRIBUTE_REPARSE_POINT) != 0;
}
