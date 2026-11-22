using System.Runtime.InteropServices;
using StoragePilot.Core.Native;

namespace StoragePilot.App.Services;

/// <summary>Windows type names for extensions, such as "Text Document" for ".txt". Cached. UI thread only (§18.6).</summary>
public sealed class FileTypeDescriptionService
{
    private readonly Dictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Extension with its dot, such as ".txt".</summary>
    public string GetDescription(string extension)
    {
        if (_cache.TryGetValue(extension, out string? cached))
        {
            return cached;
        }

        string description = Query(extension);
        _cache[extension] = description;
        return description;
    }

    private static string Query(string extension)
    {
        // SHGFI_USEFILEATTRIBUTES: Windows answers from the extension alone and never touches the file.
        var info = new NativeMethods.SHFILEINFOW { szDisplayName = string.Empty, szTypeName = string.Empty };
        IntPtr result = NativeMethods.SHGetFileInfoW(
            "x" + extension,
            Win32Constants.FILE_ATTRIBUTE_NORMAL,
            ref info,
            (uint)Marshal.SizeOf<NativeMethods.SHFILEINFOW>(),
            Win32Constants.SHGFI_TYPENAME | Win32Constants.SHGFI_USEFILEATTRIBUTES);

        if (result != IntPtr.Zero && !string.IsNullOrWhiteSpace(info.szTypeName))
        {
            return info.szTypeName;
        }

        return extension.TrimStart('.') + " file";
    }
}
