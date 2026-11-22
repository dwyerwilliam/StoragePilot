namespace StoragePilot.Core.Native;

internal static class Win32Constants
{
    // Access rights
    public const uint FILE_LIST_DIRECTORY = 0x0001;
    public const uint FILE_READ_ATTRIBUTES = 0x0080;
    public const uint FILE_WRITE_ATTRIBUTES = 0x0100;

    // Share modes
    public const uint FILE_SHARE_READ = 0x1;
    public const uint FILE_SHARE_WRITE = 0x2;
    public const uint FILE_SHARE_DELETE = 0x4;
    public const uint FILE_SHARE_ALL = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;

    // Creation / flags
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

    // FILE_INFO_BY_HANDLE_CLASS
    public const int FileAttributeTagInfo = 9;
    public const int FileIdBothDirectoryInfo = 10;

    // File attributes
    public const uint FILE_ATTRIBUTE_READONLY = 0x1;
    public const uint FILE_ATTRIBUTE_HIDDEN = 0x2;
    public const uint FILE_ATTRIBUTE_SYSTEM = 0x4;
    public const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    public const uint FILE_ATTRIBUTE_ARCHIVE = 0x20;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    public const uint FILE_ATTRIBUTE_TEMPORARY = 0x100;
    public const uint FILE_ATTRIBUTE_SPARSE_FILE = 0x200;
    public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
    public const uint FILE_ATTRIBUTE_COMPRESSED = 0x800;
    public const uint FILE_ATTRIBUTE_OFFLINE = 0x1000;
    public const uint FILE_ATTRIBUTE_RECALL_ON_OPEN = 0x40000;
    public const uint FILE_ATTRIBUTE_PINNED = 0x80000;
    public const uint FILE_ATTRIBUTE_UNPINNED = 0x100000;
    public const uint FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS = 0x400000;

    // Reparse tags
    public const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;   // junctions and volume mount points
    public const uint IO_REPARSE_TAG_SYMLINK = 0xA000000C;
    public const uint IO_REPARSE_TAG_CLOUD = 0x9000001A;         // base cloud tag (OneDrive etc.)
    public const uint IO_REPARSE_TAG_CLOUD_MASK = 0xFFFF0FFF;    // (tag & mask) == IO_REPARSE_TAG_CLOUD for CLOUD_1..CLOUD_F
    public const uint IO_REPARSE_TAG_APPEXECLINK = 0x8000001B;
    public const uint IO_REPARSE_TAG_PROJFS = 0x9000001C;
    public const uint IO_REPARSE_TAG_WOF = 0x80000017;
    public const uint IO_REPARSE_TAG_DEDUP = 0x80000013;

    // Win32 errors
    public const int ERROR_SUCCESS = 0;
    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_PATH_NOT_FOUND = 3;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_NO_MORE_FILES = 18;
    public const int ERROR_SHARING_VIOLATION = 32;
    public const int ERROR_NOT_ALL_ASSIGNED = 1300;
    public const int ERROR_CANCELLED = 1223;

    // Recycle bin
    public const uint SHERB_NOCONFIRMATION = 0x1;
    public const uint SHERB_NOPROGRESSUI = 0x2;
    public const uint SHERB_NOSOUND = 0x4;
    public const int E_UNEXPECTED = unchecked((int)0x8000FFFF); // returned when the bin is already empty

    // SHFileOperation
    public const uint FO_DELETE = 0x0003;
    public const ushort FOF_SILENT = 0x0004;
    public const ushort FOF_NOCONFIRMATION = 0x0010;
    public const ushort FOF_ALLOWUNDO = 0x0040;
    public const ushort FOF_NOERRORUI = 0x0400;
    public const ushort FOF_WANTNUKEWARNING = 0x4000;

    // Cloud files
    public const int CF_PIN_STATE_UNPINNED = 2;
    public const int CF_SET_PIN_FLAG_NONE = 0;

    // WTS
    public const int WTS_CURRENT_SESSION = -1;
    public const int WTSUserName = 5;
    public const int WTSDomainName = 7;

    // Token privileges
    public const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    public const uint TOKEN_QUERY = 0x0008;
    public const uint SE_PRIVILEGE_ENABLED = 0x00000002;

    // Shell
    public const uint SHGFI_TYPENAME = 0x400;
    public const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    public const uint SHOP_FILEPATH = 0x2;
}
