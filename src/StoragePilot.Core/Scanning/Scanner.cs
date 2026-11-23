using System.Diagnostics;
using System.Threading.Channels;
using StoragePilot.Core.Model;
using StoragePilot.Core.Native;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Scanning;

public sealed class Scanner
{
    private readonly Serilog.ILogger _log;

    public Scanner(Serilog.ILogger log) => _log = log;

    /// <summary>
    /// Enumeration half of the scan (spec 8.3). Post-processing (sort, hard links, classification,
    /// aggregation, extension stats) is appended by Phase 2 tasks 4 and 5.
    /// </summary>
    internal async Task<EnumerationOutput> EnumerateAsync(ScanOptions options, IProgress<ScanProgress>? progress,
                                                          CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        DateTime startedUtc = DateTime.UtcNow;
        VolumeInfo volumeBefore = VolumeInfo.Read(options.RootPath);
        if (options.IsElevated)
        {
            PrivilegeHelper.TryEnableBackupPrivilege(_log);
        }

        var root = new DirectoryNode(options.RootPath, null, Win32Constants.FILE_ATTRIBUTE_DIRECTORY, 0, 0, 0);
        var extensions = new ExtensionTable();
        var counters = new ScanCounters { Pending = 1 };   // 1 = the root, written below
        var channel = Channel.CreateUnbounded<DirectoryNode>(
            new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });
        channel.Writer.TryWrite(root);
        var names = new NamePool();   // Phase 10: one per scan, shared by the workers, dropped after the scan

        using var progressCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task progressTask = ReportProgressLoopAsync(counters, volumeBefore.UsedBytes, stopwatch, progress, progressCts.Token);

        var workers = new Task[options.WorkerCount];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Run(() => WorkerLoopAsync(channel, counters, extensions, names, cancellationToken), cancellationToken);
        }

        try
        {
            await Task.WhenAll(workers).ConfigureAwait(false); // throws OperationCanceledException on cancel
        }
        finally
        {
            progressCts.Cancel();
            try { await progressTask.ConfigureAwait(false); } catch (OperationCanceledException) { /* normal end */ }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new EnumerationOutput(root, extensions, counters, volumeBefore, startedUtc, stopwatch);
    }

    /// <summary>Runs the whole scan (spec 8.1). Throws OperationCanceledException on cancel; the partial tree is discarded.</summary>
    public async Task<ScanResult> ScanAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        EnumerationOutput output = await EnumerateAsync(options, progress, cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => PostProcess(output, options), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Post-processing, single thread, in the order of spec 8.1 step 4. Step c (classification) is added in Phase 2 task 5.</summary>
    private static ScanResult PostProcess(EnumerationOutput output, ScanOptions options)
    {
        DirectoryNode root = output.Root;
        ScanCounters counters = output.Counters;

        TreeSorter.SortByName(root);                                                          // a
        bool ntfs = string.Equals(output.VolumeBefore.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase);
        if (ntfs)
        {
            HardLinkResolver.Resolve(root, counters.Files);                                  // b
        }

        ClassificationRules rules = CreateClassificationRules(root, options);                 // c (rules need the profiles)
        Classifier.Classify(root, rules);

        Aggregator.Aggregate(root);                                                           // d
        IReadOnlyList<ExtensionStat> stats = ExtensionStatsBuilder.Build(root, output.Extensions); // e
        VolumeInfo volumeAfter = VolumeInfo.Read(options.RootPath);                           // f

        return new ScanResult
        {
            Root = root,
            Volume = volumeAfter,
            Extensions = output.Extensions,
            ExtensionStats = stats,
            StartedUtc = output.StartedUtc,
            Duration = output.Stopwatch.Elapsed,
            WasElevated = options.IsElevated,
            HardLinksResolved = ntfs,
            FilesScanned = Interlocked.Read(ref counters.Files),
            DirectoriesScanned = Interlocked.Read(ref counters.Directories),
            AccessDeniedCount = Interlocked.Read(ref counters.AccessDenied),
            ErrorCount = Interlocked.Read(ref counters.Errors),
            AccessDeniedPaths = counters.AccessDeniedPaths.ToArray(),
        };
    }

    /// <summary>
    /// Builds the classification rules from the scanned tree (spec 9.2). Profile folders are the children of the
    /// UsersRoot node, minus the system profiles. OneDrive* children of each profile are added as OneDrive roots.
    /// </summary>
    private static ClassificationRules CreateClassificationRules(DirectoryNode root, ScanOptions options)
    {
        var profileFolders = new List<string>();
        var oneDriveRoots = new List<string>(options.OneDriveRoots);

        DirectoryNode? usersNode = FindDirectoryByPath(root, PathUtil.Normalize(options.KnownPaths.UsersRoot));
        if (usersNode is not null)
        {
            foreach (DirectoryNode profile in usersNode.Children)
            {
                if (ExcludedProfileNames.Contains(profile.Name))
                {
                    continue;
                }

                profileFolders.Add(profile.GetFullPath());
                foreach (DirectoryNode child in profile.Children)
                {
                    if (child.Name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase))
                    {
                        oneDriveRoots.Add(child.GetFullPath());
                    }
                }
            }
        }

        return ClassificationRules.Create(options.KnownPaths, profileFolders, oneDriveRoots);
    }

    private static readonly HashSet<string> ExcludedProfileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Public", "Default", "Default User", "All Users",
    };

    /// <summary>Walks down from the scan root by name. Returns null if the path is not in the tree.</summary>
    private static DirectoryNode? FindDirectoryByPath(DirectoryNode root, string normalizedPath)
    {
        string rootPath = PathUtil.Normalize(root.GetFullPath());
        if (PathUtil.PathEquals(normalizedPath, rootPath))
        {
            return root;
        }

        if (!PathUtil.IsStrictlyUnder(normalizedPath, rootPath))
        {
            return null;
        }

        string remainder = normalizedPath.Substring(rootPath.Length).TrimStart('\\');
        DirectoryNode current = root;
        foreach (string segment in remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            DirectoryNode? child = current.FindChild(segment);
            if (child is null)
            {
                return null;
            }

            current = child;
        }

        return current;
    }

    private async Task WorkerLoopAsync(Channel<DirectoryNode> channel, ScanCounters counters,
                                       ExtensionTable extensions, NamePool names, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[DirectoryEnumerator.BufferSize];   // one per worker, reused
        var entries = new List<RawEntry>(512);
        var files = new List<FileRecord>(512);

        await foreach (DirectoryNode dir in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                ProcessDirectory(dir, buffer, entries, files, channel.Writer, counters, extensions, names);
            }
            catch (Exception ex) // boundary: one bad directory must never stop the scan (G-20: logged)
            {
                dir.Flags |= NodeFlags.EnumerationError;
                Interlocked.Increment(ref counters.Errors);
                _log.Warning(ex, "Unexpected error scanning {Path}", dir.GetFullPath());
            }
            finally
            {
                // Decrement AFTER the children of this directory were queued (they incremented Pending first).
                if (Interlocked.Decrement(ref counters.Pending) == 0)
                {
                    channel.Writer.TryComplete();
                }
            }
        }
    }

    private void ProcessDirectory(DirectoryNode dir, byte[] buffer, List<RawEntry> entries, List<FileRecord> files,
                                  ChannelWriter<DirectoryNode> writer, ScanCounters counters, ExtensionTable extensions,
                                  NamePool names)
    {
        string path = dir.GetFullPath();
        counters.CurrentPath = path;

        EnumStatus status = DirectoryEnumerator.Enumerate(path, buffer, entries, out int error, names);
        if (status != EnumStatus.Ok)
        {
            switch (status)
            {
                case EnumStatus.AccessDenied:
                    dir.Flags |= NodeFlags.AccessDenied;
                    Interlocked.Increment(ref counters.AccessDenied);
                    counters.RecordDenied(path);
                    break;
                case EnumStatus.NotFound:
                    dir.Flags |= NodeFlags.Vanished;
                    break;
                default:
                    dir.Flags |= NodeFlags.EnumerationError;
                    Interlocked.Increment(ref counters.Errors);
                    _log.Debug("Could not list {Path}, Win32 error {Error}", path, error);
                    break;
            }

            return;
        }

        Interlocked.Increment(ref counters.Directories);
        files.Clear();
        long allocatedHere = 0;

        foreach (RawEntry entry in entries)
        {
            if (entry.IsDirectory)
            {
                uint tag = entry.ReparseTag;
                if (entry.IsReparsePoint && tag == 0)
                {
                    tag = DirectoryEnumerator.ReadReparseTag(Path.Join(path, entry.Name)); // 0 on failure
                }

                var child = new DirectoryNode(entry.Name, dir, entry.Attributes, tag,
                                              entry.CreationFileTime, entry.LastWriteFileTime);
                dir.Children.Add(child);

                switch (TraversalPolicy.Decide(entry.Attributes, tag))
                {
                    case TraversalDecision.Traverse:
                        Interlocked.Increment(ref counters.Pending);
                        writer.TryWrite(child);
                        break;
                    case TraversalDecision.TraverseCloud:
                        child.Flags |= NodeFlags.CloudFolder;
                        Interlocked.Increment(ref counters.Pending);
                        writer.TryWrite(child);
                        break;
                    case TraversalDecision.DoNotTraverse:
                        child.Flags |= NodeFlags.ReparsePointNotFollowed;
                        break;
                }
            }
            else
            {
                files.Add(CreateFileRecord(entry, extensions));
                allocatedHere += entry.Allocated;
            }
        }

        dir.Files = files.Count == 0 ? Array.Empty<FileRecord>() : files.ToArray();
        Interlocked.Add(ref counters.Files, files.Count);
        Interlocked.Add(ref counters.AllocatedBytes, allocatedHere);
    }

    private static FileRecord CreateFileRecord(in RawEntry e, ExtensionTable extensions)
    {
        FileFlags flags = FileFlags.None;
        if ((e.Attributes & (Win32Constants.FILE_ATTRIBUTE_OFFLINE | Win32Constants.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS)) != 0)
            flags |= FileFlags.CloudOnlineOnly;
        if ((e.Attributes & Win32Constants.FILE_ATTRIBUTE_PINNED) != 0)
            flags |= FileFlags.CloudPinned;
        if (e.IsReparsePoint)
            flags |= FileFlags.ReparsePoint;

        return new FileRecord
        {
            Name = e.Name,
            Logical = e.Logical,
            Allocated = e.Allocated,      // keep the reported value even for online-only files (it is real, usually 0)
            CreationFileTime = e.CreationFileTime,
            LastWriteFileTime = e.LastWriteFileTime,
            FileId = e.FileId,
            Attributes = e.Attributes,
            ExtensionId = extensions.GetOrAddForFileName(e.Name),
            Category = Category.Other,    // set by Classifier
            Flags = flags,
        };
    }

    private static async Task ReportProgressLoopAsync(ScanCounters c, long volumeUsed, Stopwatch sw,
        IProgress<ScanProgress>? progress, CancellationToken token)
    {
        if (progress is null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(150));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                progress.Report(new ScanProgress(
                    Interlocked.Read(ref c.Files), Interlocked.Read(ref c.Directories),
                    Interlocked.Read(ref c.AllocatedBytes), Interlocked.Read(ref c.AccessDenied),
                    c.CurrentPath, sw.Elapsed, volumeUsed));
            }
        }
        catch (OperationCanceledException) { /* normal end */ }
    }

    /// <summary>Result of the enumeration phase, consumed by the post-processing steps.</summary>
    internal sealed record EnumerationOutput(DirectoryNode Root, ExtensionTable Extensions, ScanCounters Counters,
                                             VolumeInfo VolumeBefore, DateTime StartedUtc, Stopwatch Stopwatch);
}
