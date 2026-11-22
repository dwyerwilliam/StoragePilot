namespace StoragePilot.Core.Model;

/// <summary>What kind of content a folder or file is. Drives treemap colors and plan grouping.</summary>
public enum Category : byte
{
    Other = 0,
    WindowsSystem = 1,
    Applications = 2,
    ManagedContent = 3,      // ConfigMgr, Intune, Windows Update, Delivery Optimization, Patch My PC
    CachesTemp = 4,
    UpgradeLeftovers = 5,    // Windows.old, $WINDOWS.~BT, $Windows.~WS, ESD, $GetCurrent
    UserDocuments = 6,
    Media = 7,
    InstallersArchives = 8,
    CloudSync = 9,           // OneDrive folders
    MailData = 10,           // .ost / .pst
    VirtualDisks = 11,
    Developer = 12,
    AppData = 13,
    SystemFiles = 14,        // pagefile.sys, hiberfil.sys, swapfile.sys
}
