using System.Diagnostics;
using System.Runtime.InteropServices;
using StoragePilot.Core.Native;
using StoragePilot.Core.Safety;
using Xunit;

namespace StoragePilot.Core.Tests.Infrastructure;

/// <summary>Per-test temporary folder. Test file-system work stays inside Root (§22.2, G-06).</summary>
public sealed class TestSandbox : IDisposable
{
    public string Root { get; }

    public TestSandbox()
    {
        Root = Path.Join(Path.GetTempPath(), "SPTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string PathOf(string relative) => Path.Join(Root, relative);

    public string CreateDirectory(string relative)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(path);
        return path;
    }

    public string CreateFile(string relative, int sizeBytes = 0, DateTime? creationUtc = null, DateTime? lastWriteUtc = null)
    {
        var path = PathOf(relative);
        string? parent = Path.GetDirectoryName(path);
        if (parent is not null)
        {
            Directory.CreateDirectory(parent);
        }

        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.SetLength(sizeBytes);
        }

        if (creationUtc is { } created)
        {
            File.SetCreationTimeUtc(path, created);
        }

        if (lastWriteUtc is { } written)
        {
            File.SetLastWriteTimeUtc(path, written);
        }

        return path;
    }

    /// <summary>Test-only junction creation through cmd.exe mklink /J.</summary>
    public string CreateJunction(string relativeLink, string targetFullPath)
    {
        var link = PathOf(relativeLink);
        var startInfo = new ProcessStartInfo(Path.Join(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("/c");
        startInfo.ArgumentList.Add("mklink");
        startInfo.ArgumentList.Add("/J");
        startInfo.ArgumentList.Add(link);
        startInfo.ArgumentList.Add(targetFullPath);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start cmd.exe for mklink.");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"mklink /J failed with exit code {process.ExitCode}.");
        }

        return link;
    }

    /// <summary>Test-only hard link through NativeMethods.CreateHardLinkW (§22.2).</summary>
    public string CreateHardLink(string relativeNew, string existingFullPath)
    {
        var newPath = PathOf(relativeNew);
        if (!NativeMethods.CreateHardLinkW(newPath, existingFullPath, IntPtr.Zero))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError(), "CreateHardLinkW failed.");
        }

        return newPath;
    }

    public FileStream LockFile(string fullPath) =>
        new(fullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    /// <summary>Fails the test if a path escaped the sandbox (G-06, §22.2).</summary>
    public void AssertInside(string path) =>
        Assert.True(PathUtil.IsSameOrUnder(PathUtil.Normalize(path), Root), $"Path escaped sandbox: {path}");

    public void Dispose()
    {
        if (!Directory.Exists(Root))
        {
            return;
        }

        // 1) Remove junctions first. Directory.Delete on a junction removes only the link.
        //    Walk with an explicit stack and never descend into a reparse point.
        var junctions = new List<string>();
        var stack = new Stack<string>();
        stack.Push(Root);
        while (stack.Count > 0)
        {
            var directory = stack.Pop();
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
                {
                    junctions.Add(child);
                }
                else
                {
                    stack.Push(child);
                }
            }
        }

        foreach (var junction in junctions)
        {
            Directory.Delete(junction, recursive: false);
        }

        // 2) Then delete the sandbox itself.
        Directory.Delete(Root, recursive: true);
    }
}
