using StoragePilot.Core.Model;
using StoragePilot.Core.Native;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Scanning;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

/// <summary>In-memory tree and fixed paths: the classifier never touches the disk.</summary>
public sealed class ClassifierTests
{
    private sealed class FixedKnownPaths : IKnownPaths
    {
        public string SystemDrive => "C:\\";
        public string WinDir => "C:\\Windows";
        public string ProgramData => "C:\\ProgramData";
        public string ProgramFiles => "C:\\Program Files";
        public string ProgramFilesX86 => "C:\\Program Files (x86)";
        public string UsersRoot => "C:\\Users";
        public UserFolders GetUserFolders(UserProfileInfo profile) => throw new NotSupportedException();
    }

    private static DirectoryNode Dir(string name, DirectoryNode? parent, NodeFlags flags = NodeFlags.None)
    {
        var node = new DirectoryNode(name, parent, Win32Constants.FILE_ATTRIBUTE_DIRECTORY, 0, 0, 0)
        {
            Flags = flags,
        };
        parent?.Children.Add(node);
        return node;
    }

    private static void AddFiles(DirectoryNode dir, params string[] names)
    {
        dir.Files = names.Select(n => new FileRecord { Name = n, Category = Category.Other }).ToArray();
    }

    private static Category FileCategory(DirectoryNode dir, string name) =>
        dir.Files.Single(f => f.Name == name).Category;

    [Fact]
    public void Classifier_AssignsCategories()
    {
        var paths = new FixedKnownPaths();
        DirectoryNode root = Dir("C:\\", null);
        DirectoryNode windows = Dir("Windows", root);
        DirectoryNode ccmcache = Dir("ccmcache", windows);
        DirectoryNode users = Dir("Users", root);
        DirectoryNode alice = Dir("alice", users);
        DirectoryNode oneDrive = Dir("OneDrive - Contoso", alice, NodeFlags.CloudFolder);
        DirectoryNode projects = Dir("Projects", alice);
        DirectoryNode nodeModules = Dir("node_modules", projects);
        DirectoryNode pictures = Dir("Pictures", alice);
        DirectoryNode downloads = Dir("Downloads", alice);
        DirectoryNode mail = Dir("Mail", alice);

        AddFiles(root, "pagefile.sys", "hiberfil.sys", "notes.txt");
        AddFiles(mail, "archive.ost", "old.pst");
        AddFiles(ccmcache, "installer.msi");
        AddFiles(windows, "disk.vhdx");
        AddFiles(alice, "disk.vhdx");
        AddFiles(nodeModules, "index.js");
        AddFiles(pictures, "photo.jpg");
        AddFiles(downloads, "setup.exe");
        AddFiles(oneDrive, "doc.docx");

        var rules = ClassificationRules.Create(paths, [alice.GetFullPath()], []);
        Classifier.Classify(root, rules);

        // Pagefile and hibernation files sit directly in the system drive root.
        Assert.Equal(Category.SystemFiles, FileCategory(root, "pagefile.sys"));
        Assert.Equal(Category.SystemFiles, FileCategory(root, "hiberfil.sys"));
        Assert.Equal(Category.Other, FileCategory(root, "notes.txt"));

        // Mail data by extension, from any location.
        Assert.Equal(Category.MailData, FileCategory(mail, "archive.ost"));
        Assert.Equal(Category.MailData, FileCategory(mail, "old.pst"));

        // Virtual disks are not reclassified inside the Windows folder.
        Assert.Equal(Category.WindowsSystem, windows.Category);
        Assert.Equal(Category.WindowsSystem, FileCategory(windows, "disk.vhdx"));
        Assert.Equal(Category.VirtualDisks, FileCategory(alice, "disk.vhdx"));

        // {WinDir}\ccmcache is managed content and so are its files.
        Assert.Equal(Category.ManagedContent, ccmcache.Category);
        Assert.Equal(Category.ManagedContent, FileCategory(ccmcache, "installer.msi"));

        // OneDrive folder (CloudFolder flag under a user folder): CloudSync, and so is its content.
        Assert.Equal(Category.CloudSync, oneDrive.Category);
        Assert.Equal(Category.CloudSync, FileCategory(oneDrive, "doc.docx"));

        // node_modules under the profile is developer content and it passes that on to its files.
        Assert.Equal(Category.Developer, nodeModules.Category);
        Assert.Equal(Category.Developer, FileCategory(nodeModules, "index.js"));

        // Media and installers are recognized inside user documents.
        Assert.Equal(Category.UserDocuments, pictures.Category);
        Assert.Equal(Category.Media, FileCategory(pictures, "photo.jpg"));
        Assert.Equal(Category.InstallersArchives, FileCategory(downloads, "setup.exe"));
        Assert.Equal(Category.UserDocuments, users.Category);
    }

    [Fact]
    public void Classifier_CloudFolderUnderUsersRootBecomesCloudSyncWithoutRulePath()
    {
        var paths = new FixedKnownPaths();
        DirectoryNode root = Dir("C:\\", null);
        DirectoryNode users = Dir("Users", root);
        DirectoryNode alice = Dir("alice", users);
        DirectoryNode documents = Dir("Documents", alice, NodeFlags.CloudFolder);

        var rules = ClassificationRules.Create(paths, [alice.GetFullPath()], []);
        Classifier.Classify(root, rules);

        Assert.Equal(Category.CloudSync, documents.Category);
    }
}
