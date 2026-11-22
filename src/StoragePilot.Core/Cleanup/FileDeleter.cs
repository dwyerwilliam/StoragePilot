using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>The result of one delete request. Deleted with a null Reason means success (a dry run also reports success).</summary>
public readonly record struct DeleteOutcome(bool Deleted, SkipReason? Reason, string? Detail);

/// <summary>The only class allowed to call File.Delete and Directory.Delete (TECHNICAL_SPEC 15.3, G-02). Every call asks
/// PathSafetyGuard first. It never retries, never deletes recursively and never changes ACLs or ownership.</summary>
public sealed class FileDeleter
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    private readonly PathSafetyGuard _guard;
    private readonly bool _dryRun;
    private readonly Serilog.ILogger _log;

    public FileDeleter(PathSafetyGuard guard, bool dryRun, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(log);
        _guard = guard;
        _dryRun = dryRun;
        _log = log;
    }

    public DeleteOutcome DeleteFile(string fullPath, IReadOnlyList<string> allowedRoots, DeleteIntent intent)
    {
        SafetyVerdict verdict = _guard.CheckDelete(fullPath, allowedRoots, intent);
        if (!verdict.Allowed)
        {
            return new DeleteOutcome(false, SkipReason.Protected, verdict.Reason);
        }

        if (_dryRun)
        {
            return new DeleteOutcome(true, null, "dry run");
        }

        try
        {
            FileAttributes attributes = File.GetAttributes(fullPath);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                // Clear only the read-only bit. Nothing else about the file changes.
                File.SetAttributes(fullPath, attributes & ~FileAttributes.ReadOnly);
            }

            File.Delete(fullPath);
            return new DeleteOutcome(true, null, null);
        }
        catch (Exception ex)
        {
            return Failure(fullPath, ex);
        }
    }

    public DeleteOutcome DeleteEmptyDirectory(string fullPath, IReadOnlyList<string> allowedRoots, DeleteIntent intent)
    {
        if (intent is not (DeleteIntent.EmptyDirectoryUnderRoot or DeleteIntent.WholeFolderRoot))
        {
            throw new ArgumentException("Directories need EmptyDirectoryUnderRoot or WholeFolderRoot.", nameof(intent));
        }

        SafetyVerdict verdict = _guard.CheckDelete(fullPath, allowedRoots, intent);
        if (!verdict.Allowed)
        {
            return new DeleteOutcome(false, SkipReason.Protected, verdict.Reason);
        }

        try
        {
            if (Directory.EnumerateFileSystemEntries(fullPath).Any())
            {
                return new DeleteOutcome(false, null, "Not empty");
            }

            if (_dryRun)
            {
                return new DeleteOutcome(true, null, "dry run");
            }

            Directory.Delete(fullPath, recursive: false);
            return new DeleteOutcome(true, null, null);
        }
        catch (Exception ex)
        {
            return Failure(fullPath, ex);
        }
    }

    private DeleteOutcome Failure(string fullPath, Exception ex)
    {
        SkipReason reason = ex switch
        {
            FileNotFoundException or DirectoryNotFoundException => SkipReason.NotFound,
            UnauthorizedAccessException => SkipReason.AccessDenied,
            PathTooLongException => SkipReason.PathTooLong,
            IOException io when io.HResult is SharingViolation or LockViolation => SkipReason.InUse,
            _ => SkipReason.Other,
        };

        if (reason is SkipReason.Other)
        {
            _log.Warning(ex, "Delete failed for {Path}.", fullPath);
        }
        else
        {
            _log.Debug("Delete skipped for {Path}: {Reason}.", fullPath, reason);
        }

        return new DeleteOutcome(false, reason, ex.Message);
    }
}
