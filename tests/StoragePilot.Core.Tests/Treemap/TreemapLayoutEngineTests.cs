using StoragePilot.Core.Model;
using StoragePilot.Core.Treemap;
using Xunit;
using Xunit.Abstractions;

namespace StoragePilot.Core.Tests.Treemap;

public sealed class TreemapLayoutEngineTests
{
    private const int Magenta = unchecked((int)0xFFFF00FFu);
    private const int Width = 800;
    private const int Height = 600;

    private readonly ITestOutputHelper _output;

    public TreemapLayoutEngineTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Builds, by hand (no Scanner, Aggregator or Classifier):
    ///   C:\
    ///     Windows  (system.dll 400000)
    ///       Temp   (temp1.log 150000, temp2.log 50000)
    ///     Users    (doc.docx 300000, pic.jpg 200000 Media)
    ///     pagefile.sys 100000 (SystemFiles)
    /// Totals are set on every directory, consistent with the files.
    /// </summary>
    private static ScanResult BuildSyntheticScan(out DirectoryNode root, bool withUnaccounted)
    {
        root = new DirectoryNode(@"C:\", null, 0, 0, 0, 0);
        var windows = new DirectoryNode("Windows", root, 0, 0, 0, 0);
        var temp = new DirectoryNode("Temp", windows, 0, 0, 0, 0);
        var users = new DirectoryNode("Users", root, 0, 0, 0, 0);
        root.Children.Add(windows);
        root.Children.Add(users);
        windows.Children.Add(temp);

        windows.Files = [new FileRecord { Name = "system.dll", Logical = 400_000, Allocated = 400_000, Category = Category.WindowsSystem }];
        temp.Files =
        [
            new FileRecord { Name = "temp1.log", Logical = 150_000, Allocated = 150_000, Category = Category.CachesTemp },
            new FileRecord { Name = "temp2.log", Logical = 50_000, Allocated = 50_000, Category = Category.CachesTemp },
        ];
        users.Files =
        [
            new FileRecord { Name = "doc.docx", Logical = 300_000, Allocated = 300_000, Category = Category.UserDocuments },
            new FileRecord { Name = "pic.jpg", Logical = 200_000, Allocated = 200_000, Category = Category.Media },
        ];
        root.Files = [new FileRecord { Name = "pagefile.sys", Logical = 100_000, Allocated = 100_000, Category = Category.SystemFiles }];

        temp.OwnAllocated = 200_000;
        temp.TotalAllocated = 200_000;
        temp.TotalLogical = 200_000;
        temp.FileCount = 2;

        windows.OwnAllocated = 400_000;
        windows.TotalAllocated = 600_000;
        windows.TotalLogical = 600_000;
        windows.FileCount = 3;
        windows.DirCount = 1;

        users.OwnAllocated = 500_000;
        users.TotalAllocated = 500_000;
        users.TotalLogical = 500_000;
        users.FileCount = 2;

        root.OwnAllocated = 100_000;
        root.TotalAllocated = 1_200_000;
        root.TotalLogical = 1_200_000;
        root.FileCount = 6;
        root.DirCount = 3;

        long used = withUnaccounted ? 7_000_000 : 1_200_000;
        return new ScanResult
        {
            Root = root,
            Volume = new VolumeInfo(@"C:\", "NTFS", string.Empty, 10_000_000, 10_000_000 - used),
            Extensions = new ExtensionTable(),
            ExtensionStats = Array.Empty<ExtensionStat>(),
            StartedUtc = DateTime.UtcNow,
            Duration = TimeSpan.Zero,
            WasElevated = false,
            HardLinksResolved = false,
            FilesScanned = 6,
            DirectoriesScanned = 4,
            AccessDeniedCount = 0,
            ErrorCount = 0,
            AccessDeniedPaths = Array.Empty<string>(),
        };
    }

    /// <summary>
    /// Richer hand-built tree for the visual check: 6 top-level folders with different categories,
    /// nesting up to 5 levels, and about 90 files of varied sizes. Totals are set by the helpers below
    /// (no Scanner, Aggregator or Classifier). Free and unknown space are not part of this tree.
    /// </summary>
    private static ScanResult BuildRichScan(out DirectoryNode root)
    {
        root = new DirectoryNode(@"C:\", null, 0, 0, 0, 0);
        int seq = 0;

        // Varied sizes: every 9th file is large, the rest are small to medium.
        long NextSize()
        {
            seq++;
            return seq % 9 == 0 ? 25_000_000L + seq * 150_000L : 3_000L + seq * 48_611L % 400_000L;
        }

        DirectoryNode Folder(DirectoryNode parent, string name, Category category)
        {
            var dir = new DirectoryNode(name, parent, 0, 0, 0, 0) { Category = category };
            parent.Children.Add(dir);
            for (DirectoryNode? c = parent; c is not null; c = c.Parent)
            {
                c.DirCount += 1;
            }

            return dir;
        }

        void File(DirectoryNode dir, string name, Category category, long size)
        {
            dir.Files = [.. dir.Files, new FileRecord { Name = name, Logical = size, Allocated = size, Category = category }];
            dir.OwnAllocated += size;
            for (DirectoryNode? c = dir; c is not null; c = c.Parent)
            {
                c.TotalAllocated += size;
                c.TotalLogical += size;
                c.FileCount += 1;
            }
        }

        // Root-level file.
        File(root, "pagefile.sys", Category.SystemFiles, NextSize());

        // 1. Windows (WindowsSystem), 4 levels deep.
        DirectoryNode windows = Folder(root, "Windows", Category.WindowsSystem);
        DirectoryNode system32 = Folder(windows, "System32", Category.WindowsSystem);
        DirectoryNode drivers = Folder(system32, "drivers", Category.WindowsSystem);
        DirectoryNode config = Folder(system32, "config", Category.WindowsSystem);
        DirectoryNode temp = Folder(windows, "Temp", Category.CachesTemp);
        DirectoryNode logs = Folder(temp, "Logs", Category.CachesTemp);
        for (int i = 0; i < 3; i++) File(system32, $"core{i}.dll", Category.WindowsSystem, NextSize());
        for (int i = 0; i < 8; i++) File(drivers, $"drv{i}.sys", Category.WindowsSystem, NextSize());
        for (int i = 0; i < 5; i++) File(config, $"hive{i}.dat", Category.WindowsSystem, NextSize());
        for (int i = 0; i < 6; i++) File(temp, $"tmp{i}.tmp", Category.CachesTemp, NextSize());
        for (int i = 0; i < 4; i++) File(logs, $"setup{i}.log", Category.CachesTemp, NextSize());

        // 2. Program Files (Applications), 4 levels deep.
        DirectoryNode programFiles = Folder(root, "Program Files", Category.Applications);
        DirectoryNode contoso = Folder(programFiles, "Contoso", Category.Applications);
        DirectoryNode bin = Folder(contoso, "bin", Category.Applications);
        DirectoryNode data = Folder(contoso, "data", Category.Applications);
        DirectoryNode fabrikam = Folder(programFiles, "Fabrikam", Category.Applications);
        DirectoryNode x64 = Folder(fabrikam, "x64", Category.Applications);
        DirectoryNode plugins = Folder(x64, "plugins", Category.Applications);
        for (int i = 0; i < 6; i++) File(bin, $"app{i}.exe", Category.Applications, NextSize());
        for (int i = 0; i < 4; i++) File(data, $"store{i}.db", Category.AppData, NextSize());
        for (int i = 0; i < 5; i++) File(x64, $"lib{i}.dll", Category.Applications, NextSize());
        for (int i = 0; i < 3; i++) File(plugins, $"plug{i}.dll", Category.Applications, NextSize());

        // 3. ProgramData (ManagedContent via ccmcache).
        DirectoryNode programData = Folder(root, "ProgramData", Category.Other);
        DirectoryNode ccmcache = Folder(programData, "ccmcache", Category.ManagedContent);
        DirectoryNode packages = Folder(programData, "Packages", Category.Other);
        for (int i = 0; i < 6; i++) File(ccmcache, $"pkg{i}.msi", Category.ManagedContent, NextSize());
        for (int i = 0; i < 4; i++) File(packages, $"cache{i}.bin", Category.Other, NextSize());

        // 4. Users, 5 levels deep.
        DirectoryNode users = Folder(root, "Users", Category.Other);
        DirectoryNode alice = Folder(users, "alice", Category.Other);
        DirectoryNode documents = Folder(alice, "Documents", Category.UserDocuments);
        DirectoryNode pictures = Folder(alice, "Pictures", Category.Media);
        DirectoryNode year = Folder(pictures, "2025", Category.Media);
        DirectoryNode appData = Folder(alice, "AppData", Category.AppData);
        DirectoryNode local = Folder(appData, "Local", Category.AppData);
        DirectoryNode cache = Folder(local, "Cache", Category.CachesTemp);
        for (int i = 0; i < 8; i++) File(documents, $"doc{i}.docx", Category.UserDocuments, NextSize());
        for (int i = 0; i < 6; i++) File(year, $"img{i}.jpg", Category.Media, NextSize());
        for (int i = 0; i < 5; i++) File(cache, $"blob{i}.dat", Category.CachesTemp, NextSize());

        // 5. Installers (InstallersArchives).
        DirectoryNode installers = Folder(root, "Installers", Category.InstallersArchives);
        for (int i = 0; i < 6; i++) File(installers, $"setup{i}.zip", Category.InstallersArchives, NextSize());

        // 6. Dev (Developer), 3 levels deep.
        DirectoryNode dev = Folder(root, "Dev", Category.Developer);
        DirectoryNode repo = Folder(dev, "repo", Category.Developer);
        DirectoryNode src = Folder(repo, "src", Category.Developer);
        DirectoryNode build = Folder(repo, "bin", Category.Developer);
        for (int i = 0; i < 6; i++) File(src, $"module{i}.cs", Category.Developer, NextSize());
        for (int i = 0; i < 3; i++) File(build, $"out{i}.dll", Category.Developer, NextSize());

        long used = root.TotalAllocated;
        return new ScanResult
        {
            Root = root,
            Volume = new VolumeInfo(@"C:\", "NTFS", string.Empty, 10_000_000_000, 10_000_000_000 - used),
            Extensions = new ExtensionTable(),
            ExtensionStats = Array.Empty<ExtensionStat>(),
            StartedUtc = DateTime.UtcNow,
            Duration = TimeSpan.Zero,
            WasElevated = false,
            HardLinksResolved = false,
            FilesScanned = root.FileCount,
            DirectoriesScanned = root.DirCount,
            AccessDeniedCount = 0,
            ErrorCount = 0,
            AccessDeniedPaths = Array.Empty<string>(),
        };
    }

    private static TreemapOptions MagentaBackground(bool showFree = false, bool showUnaccounted = false) => new()
    {
        BackgroundRgb = 0xFF00FF,
        ShowFreeSpace = showFree,
        ShowUnaccounted = showUnaccounted,
    };

    private static int CountPixels(int[] pixels, int color)
    {
        int count = 0;
        foreach (int p in pixels)
        {
            if (p == color) count++;
        }

        return count;
    }

    [Fact]
    public void LayoutEngine_NoBackgroundPixelRemainsWithoutPseudoBlocks()
    {
        ScanResult scan = BuildSyntheticScan(out DirectoryNode root, withUnaccounted: false);
        var engine = new TreemapLayoutEngine();

        TreemapResult result = engine.Render(root, scan, Width, Height, MagentaBackground(),
                                             new CategoryColorProvider(), CancellationToken.None);

        Assert.Equal(0, CountPixels(result.Pixels, Magenta));
        Assert.Equal(Width * Height, result.Pixels.Length);
    }

    [Fact]
    public void LayoutEngine_NoBackgroundPixelRemainsWithPseudoBlocks()
    {
        ScanResult scan = BuildSyntheticScan(out DirectoryNode root, withUnaccounted: true);
        var engine = new TreemapLayoutEngine();

        TreemapResult result = engine.Render(root, scan, Width, Height, MagentaBackground(showFree: true, showUnaccounted: true),
                                             new CategoryColorProvider(), CancellationToken.None);

        Assert.Equal(0, CountPixels(result.Pixels, Magenta));
        Assert.True(result.FindCell(NodeRef.FreeSpace) >= 0, "Free space block should have a cell.");
        Assert.True(result.FindCell(NodeRef.Unaccounted) >= 0, "Unknown space block should have a cell.");
    }

    [Fact]
    public void LayoutEngine_HitTestReturnsDeepestCell()
    {
        ScanResult scan = BuildSyntheticScan(out DirectoryNode root, withUnaccounted: false);
        DirectoryNode temp = root.FindChild("Windows")!.FindChild("Temp")!;
        var engine = new TreemapLayoutEngine();
        TreemapResult result = engine.Render(root, scan, Width, Height, MagentaBackground(),
                                             new CategoryColorProvider(), CancellationToken.None);

        int fileCell = result.FindCell(NodeRef.ForFile(temp, 0));
        Assert.True(fileCell >= 0, "temp1.log should have a cell at this size.");

        RectD rect = result.Cells[fileCell].Rect;
        int hit = result.HitTest(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        Assert.Equal(fileCell, hit);
        Assert.Equal(NodeRef.ForFile(temp, 0), result.Cells[hit].Node);
    }

    [Fact]
    public void LayoutEngine_TinyFileHasNoCellButParentDoes()
    {
        var root = new DirectoryNode(@"D:\", null, 0, 0, 0, 0);
        root.Files =
        [
            new FileRecord { Name = "big.bin", Logical = 1_000_000_000, Allocated = 1_000_000_000 },
            new FileRecord { Name = "tiny.txt", Logical = 1, Allocated = 1 },
        ];
        root.OwnAllocated = 1_000_000_001;
        root.TotalAllocated = 1_000_000_001;
        root.TotalLogical = 1_000_000_001;
        root.FileCount = 2;

        ScanResult scan = BuildSyntheticScan(out _, withUnaccounted: false);
        var engine = new TreemapLayoutEngine();
        TreemapResult result = engine.Render(root, scan, 100, 100, MagentaBackground(),
                                             new CategoryColorProvider(), CancellationToken.None);

        Assert.Equal(-1, result.FindCell(NodeRef.ForFile(root, 1)));
        Assert.True(result.FindCell(NodeRef.ForDirectory(root)) >= 0);
    }

    [Fact]
    public void LayoutEngine_WritesInspectionBmp()
    {
        ScanResult scan = BuildRichScan(out DirectoryNode root);
        var options = new TreemapOptions { ShowFreeSpace = false, ShowUnaccounted = false };
        var engine = new TreemapLayoutEngine();
        TreemapResult result = engine.Render(root, scan, Width, Height, options,
                                             new CategoryColorProvider(), CancellationToken.None);

        string folder = Path.Join(Path.GetTempPath(), "SPTests");
        Directory.CreateDirectory(folder);
        string path = Path.Join(folder, "treemap-inspection.bmp");
        WriteBmp(path, result.Pixels, result.Width, result.Height);

        _output.WriteLine($"Treemap inspection image written to: {path}");
        Assert.True(new FileInfo(path).Length > 54);
    }

    /// <summary>32 bpp BMP writer: 54-byte header, rows bottom-up, pixels as 0xAARRGGBB.</summary>
    private static void WriteBmp(string path, int[] pixels, int width, int height)
    {
        int pixelBytes = width * height * 4;
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(stream);

        // BITMAPFILEHEADER (14 bytes)
        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write(54 + pixelBytes);
        writer.Write(0);
        writer.Write(54);

        // BITMAPINFOHEADER (40 bytes)
        writer.Write(40);
        writer.Write(width);
        writer.Write(height);      // positive height = bottom-up rows
        writer.Write((short)1);    // planes
        writer.Write((short)32);   // bits per pixel
        writer.Write(0);           // BI_RGB
        writer.Write(pixelBytes);
        writer.Write(2835);        // 72 dpi horizontal
        writer.Write(2835);        // 72 dpi vertical
        writer.Write(0);
        writer.Write(0);

        for (int y = height - 1; y >= 0; y--)
        {
            for (int x = 0; x < width; x++)
            {
                writer.Write(pixels[y * width + x]);
            }
        }
    }
}
