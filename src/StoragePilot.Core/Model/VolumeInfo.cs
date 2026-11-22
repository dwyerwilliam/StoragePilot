namespace StoragePilot.Core.Model;

/// <summary>Capacity snapshot of the scanned volume.</summary>
public sealed record VolumeInfo(string RootPath, string FileSystem, string Label, long TotalBytes, long FreeBytes)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double FreePercent => TotalBytes <= 0 ? 0 : FreeBytes * 100.0 / TotalBytes;

    /// <summary>Reads live values. Use DriveInfo.TotalFreeSpace (volume free), NOT AvailableFreeSpace (quota-limited).</summary>
    public static VolumeInfo Read(string rootPath)
    {
        var drive = new DriveInfo(rootPath);
        return new VolumeInfo(rootPath, drive.DriveFormat, drive.VolumeLabel, drive.TotalSize, drive.TotalFreeSpace);
    }
}
