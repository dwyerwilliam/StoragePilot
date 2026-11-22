using StoragePilot.Core.Native;

namespace StoragePilot.Core.Scanning;

internal enum TraversalDecision { Traverse, TraverseCloud, DoNotTraverse }

/// <summary>Decides whether a child directory may be entered. Spec 8.4 is the single source of truth.</summary>
internal static class TraversalPolicy
{
    public static TraversalDecision Decide(uint attributes, uint reparseTag)
    {
        if ((attributes & Win32Constants.FILE_ATTRIBUTE_REPARSE_POINT) == 0)
        {
            return TraversalDecision.Traverse;
        }

        // OneDrive / cloud files folders: tags CLOUD and CLOUD_1..CLOUD_F. Listing them does not download files.
        if ((reparseTag & Win32Constants.IO_REPARSE_TAG_CLOUD_MASK) == Win32Constants.IO_REPARSE_TAG_CLOUD)
        {
            return TraversalDecision.TraverseCloud;
        }

        // Junctions, symlinks, volume mount points, ProjFS, unknown tags: never enter.
        return TraversalDecision.DoNotTraverse;
    }
}
