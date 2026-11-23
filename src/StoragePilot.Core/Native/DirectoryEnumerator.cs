using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static StoragePilot.Core.Native.Win32Constants;

namespace StoragePilot.Core.Native;

internal enum EnumStatus { Ok, AccessDenied, NotFound, Error }

/// <summary>Lists one directory (non-recursive) using GetFileInformationByHandleEx.</summary>
internal static class DirectoryEnumerator
{
    public const int BufferSize = 64 * 1024;

    /// <param name="path">Normalized Win32 path, e.g. "C:\Users". NOT prefixed.</param>
    /// <param name="buffer">Reusable buffer of exactly BufferSize bytes, one per thread.</param>
    /// <param name="results">Cleared, then filled with entries (never "." or "..").</param>
    /// <param name="names">Phase 10: the scan's NamePool (§8.3), so equal names share one string. Null = a new string per entry.</param>
    public static EnumStatus Enumerate(string path, byte[] buffer, List<RawEntry> results, out int win32Error,
                                       Scanning.NamePool? names = null)
    {
        results.Clear();
        using SafeFileHandle handle = NativeMethods.CreateFileW(
            Safety.PathUtil.ToLongPathForm(path),
            FILE_LIST_DIRECTORY,
            FILE_SHARE_ALL,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS, // required to open a directory; with SeBackupPrivilege it also bypasses ACLs
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            win32Error = Marshal.GetLastPInvokeError();
            return MapError(win32Error);
        }

        while (true)
        {
            if (!NativeMethods.GetFileInformationByHandleEx(handle, FileIdBothDirectoryInfo, buffer, (uint)buffer.Length))
            {
                win32Error = Marshal.GetLastPInvokeError();
                if (win32Error == ERROR_NO_MORE_FILES)
                {
                    win32Error = ERROR_SUCCESS;
                    return EnumStatus.Ok;
                }

                return MapError(win32Error);
            }

            ParseBuffer(buffer, results, names);
        }
    }

    /// <returns>The reparse tag, or 0 if it could not be read (treat 0 as non-traversable).</returns>
    public static uint ReadReparseTag(string fullPath)
    {
        using SafeFileHandle handle = NativeMethods.CreateFileW(
            Safety.PathUtil.ToLongPathForm(fullPath),
            FILE_READ_ATTRIBUTES,
            FILE_SHARE_ALL,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            return 0;
        }

        // FILE_ATTRIBUTE_TAG_INFO: uint FileAttributes; uint ReparseTag; (8 bytes)
        byte[] info = new byte[8];
        if (!NativeMethods.GetFileInformationByHandleEx(handle, FileAttributeTagInfo, info, (uint)info.Length))
        {
            return 0;
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(4));
    }

    private static void ParseBuffer(byte[] buffer, List<RawEntry> results, Scanning.NamePool? names)
    {
        ReadOnlySpan<byte> all = buffer;
        int offset = 0;
        while (true)
        {
            ReadOnlySpan<byte> e = all.Slice(offset);
            uint next = BinaryPrimitives.ReadUInt32LittleEndian(e);
            long creation = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(8));
            long lastWrite = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(24));
            long endOfFile = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(40));
            long allocation = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(48));
            uint attributes = BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(56));
            int nameBytes = (int)BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(60));
            uint eaSize = BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(64));
            long fileId = BinaryPrimitives.ReadInt64LittleEndian(e.Slice(96));
            ReadOnlySpan<char> chars = MemoryMarshal.Cast<byte, char>(e.Slice(104, nameBytes));
            string name = names is null ? new string(chars) : names.Get(chars);

            if (name != "." && name != "..")
            {
                uint tag = (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 ? eaSize : 0;
                results.Add(new RawEntry(name, attributes, tag, endOfFile, allocation,
                    Math.Max(0, creation), Math.Max(0, lastWrite), fileId));
            }

            if (next == 0)
            {
                break;
            }

            offset += (int)next;
        }
    }

    private static EnumStatus MapError(int error) => error switch
    {
        ERROR_ACCESS_DENIED => EnumStatus.AccessDenied,
        ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND => EnumStatus.NotFound,
        _ => EnumStatus.Error,
    };
}
