using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

/// <summary>The §9.4 colors as 0x00RRGGBB.</summary>
public static class ColorPalette
{
    public static uint ForCategory(Category category) => category switch
    {
        Category.WindowsSystem => 0x4A78C2,
        Category.Applications => 0x8E5CC4,
        Category.ManagedContent => 0xE07B39,
        Category.CachesTemp => 0xD9B43A,
        Category.UpgradeLeftovers => 0xC8553D,
        Category.UserDocuments => 0x4FA35A,
        Category.Media => 0x2BA6A4,
        Category.InstallersArchives => 0xA0785A,
        Category.CloudSync => 0x3FA7E0,
        Category.MailData => 0x5B5FC7,
        Category.VirtualDisks => 0xC04A86,
        Category.Developer => 0x8AB833,
        Category.AppData => 0xB07A9E,
        Category.SystemFiles => 0x6E7781,
        _ => 0x9AA0A6, // Category.Other and unknown values
    };

    public static string LegendLabel(Category category) => category switch
    {
        Category.WindowsSystem => "Windows",
        Category.Applications => "Apps",
        Category.ManagedContent => "IT-managed content",
        Category.CachesTemp => "Caches & temp",
        Category.UpgradeLeftovers => "Windows upgrade leftovers",
        Category.UserDocuments => "Your files",
        Category.Media => "Photos, music & video",
        Category.InstallersArchives => "Installers & archives",
        Category.CloudSync => "OneDrive",
        Category.MailData => "Outlook data",
        Category.VirtualDisks => "Virtual disks",
        Category.Developer => "Developer files",
        Category.AppData => "App data",
        Category.SystemFiles => "Page & hibernation files",
        _ => "Other",
    };

    /// <summary>File-type mode palette: the 12 largest extensions, in §9.4 order.</summary>
    public static IReadOnlyList<uint> FileTypes { get; } =
    [
        0x4A78C2, 0xE07B39, 0x4FA35A, 0xC04A86, 0xD9B43A, 0x2BA6A4,
        0x8E5CC4, 0xC8553D, 0x3FA7E0, 0x8AB833, 0xA0785A, 0x5B5FC7,
    ];

    public const uint OtherFileType = 0x8A8F98;
    public const uint FreeSpaceLight = 0xE6E6E6;
    public const uint FreeSpaceDark = 0x3A3A3A;
    public const uint Unaccounted = 0x505050;
}
