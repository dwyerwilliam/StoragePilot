using StoragePilot.Core.Model;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Scanning;

/// <summary>Assigns a Category to every directory and file (spec 9.1 and 9.3).</summary>
internal static class Classifier
{
    private static readonly HashSet<string> PagefileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys",
    };

    private static readonly HashSet<string> DeveloperFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git",
    };

    // Extensions are lower case with the dot, as ExtensionTable.GetExtensionKey returns them.
    private static readonly HashSet<string> MailExtensions = [".ost", ".pst"];
    private static readonly HashSet<string> VirtualDiskExtensions = [".vhd", ".vhdx", ".avhdx", ".vmdk", ".vdi"];
    private static readonly HashSet<string> MediaExtensions =
    [
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".heic", ".tif", ".tiff", ".raw", ".cr2", ".nef",
        ".mp4", ".mov", ".avi", ".mkv", ".wmv", ".m4v", ".webm",
        ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma",
    ];
    private static readonly HashSet<string> InstallerExtensions =
    [
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".zip", ".7z", ".rar", ".iso", ".img",
        ".cab", ".tar", ".gz",
    ];

    public static void Classify(DirectoryNode root, ClassificationRules rules)
    {
        // Iterative DFS with a stack of (node, full path). Parents are popped before their children.
        var stack = new Stack<(DirectoryNode Node, string FullPath)>();
        stack.Push((root, PathUtil.Normalize(root.GetFullPath())));
        while (stack.Count > 0)
        {
            (DirectoryNode node, string path) = stack.Pop();

            Category inherited = node.Parent?.Category ?? Category.Other;
            Category category = inherited;
            if (rules.TryGetMappedCategory(path, out Category mapped))
            {
                category = mapped;
            }

            if (IsUnderUsersRoot(path, rules))
            {
                if (DeveloperFolderNames.Contains(node.Name))
                {
                    category = Category.Developer;
                }
                else if ((node.Flags & NodeFlags.CloudFolder) != 0 && inherited == Category.UserDocuments)
                {
                    category = Category.CloudSync;
                }
            }

            node.Category = category;

            for (int i = 0; i < node.Files.Length; i++)
            {
                node.Files[i].Category = ClassifyFile(node.Files[i].Name, path, category, rules);
            }

            foreach (DirectoryNode child in node.Children)
            {
                stack.Push((child, Path.Join(path, child.Name)));
            }
        }
    }

    private static bool IsUnderUsersRoot(string path, ClassificationRules rules) =>
        PathUtil.IsSameOrUnder(path, rules.UsersRoot);

    /// <summary>Spec 9.2.4. The first matching override wins. Otherwise the file takes its directory's category.</summary>
    private static Category ClassifyFile(string name, string directoryPath, Category directoryCategory, ClassificationRules rules)
    {
        if (PathUtil.PathEquals(directoryPath, rules.SystemDrive) && PagefileNames.Contains(name))
        {
            return Category.SystemFiles;
        }

        string extension = ExtensionTable.GetExtensionKey(name);
        if (MailExtensions.Contains(extension))
        {
            return Category.MailData;
        }

        if (VirtualDiskExtensions.Contains(extension) && directoryCategory != Category.WindowsSystem)
        {
            return Category.VirtualDisks;
        }

        if (directoryCategory is Category.UserDocuments or Category.CloudSync or Category.Other)
        {
            if (MediaExtensions.Contains(extension))
            {
                return Category.Media;
            }

            if (InstallerExtensions.Contains(extension))
            {
                return Category.InstallersArchives;
            }
        }

        return directoryCategory;
    }
}
