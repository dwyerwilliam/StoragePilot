using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Safety;

/// <summary>Guard tests from TECHNICAL_SPEC 14.5 and 22.3 (Safety row). Literal C:\ paths use FakeKnownPaths: nothing is
/// created or deleted, and the guard only reads attributes of paths that may not exist.</summary>
public sealed class PathSafetyGuardTests
{
    private const string Profile = @"C:\Users\dana";

    private static PathSafetyGuard CreateGuard(PolicySettings? policy = null, IReadOnlyList<string>? exclusions = null)
    {
        var denyList = new DenyList(new FakeKnownPaths(), [Profile], []);
        return new PathSafetyGuard(denyList, policy ?? new PolicySettings(), exclusions ?? [], Serilog.Core.Logger.None);
    }

    private static EnvironmentInfo MakeEnvironment(bool elevated = false, params OneDriveAccount[] oneDrive)
    {
        var interactive = new UserProfileInfo("S-1-5-21-1-1-1-1000", "dana", Profile, IsInteractiveUser: true, IsProcessUser: true);
        return new EnvironmentInfo
        {
            OsBuild = 26100,
            OsUbr = 0,
            OsDisplayVersion = "24H2",
            OsEdition = "Pro",
            ComputerName = "TESTPC",
            IsElevated = elevated,
            ProcessUserName = "TESTPC\\dana",
            ProcessUserSid = "S-1-5-21-1-1-1-1000",
            InteractiveUser = new InteractiveUser("", "dana", "S-1-5-21-1-1-1-1000", Profile),
            Management = new ManagementSignals(),
            Profiles = [interactive],
            OneDriveAccounts = oneDrive,
            CleanmgrAvailable = true,
        };
    }

    [Fact]
    public void Guard_DeniesSystemFileEvenUnderAllowedTempRoot()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\Windows\System32\kernel32.dll", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
    }

    [Fact]
    public void Guard_DeniesNonNormalizedPath()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\Windows\Temp\..\System32\x.dll", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Path is not normalized", verdict.Reason);
    }

    [Fact]
    public void Guard_AllowsCaseInsensitiveFileUnderRoot()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\WINDOWS\TEMP\a.tmp", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.True(verdict.Allowed, verdict.Reason);
    }

    [Fact]
    public void Guard_AllowsNormalFileUnderRoot()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\Windows\Temp\a.tmp", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.True(verdict.Allowed, verdict.Reason);
    }

    [Fact]
    public void Guard_DeniesPrefixTrickSibling()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\Windows\TempX\a.tmp", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Outside the cleanup location", verdict.Reason);
    }

    [Fact]
    public void Guard_DeniesRootItselfAsFileUnderRoot()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\Windows\Temp", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
    }

    [Fact]
    public void Guard_DeniesShortNamePath()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\PROGRA~1\x", [@"C:\PROGRA~1"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Short (8.3) path names are not allowed", verdict.Reason);
    }

    [Fact]
    public void Guard_DeniesAlternateDataStream()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\Windows\Temp\a.txt:stream", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Alternate data streams are not allowed", verdict.Reason);
    }

    [Theory]
    [InlineData(@"\\server\share\x")]
    [InlineData(@"\\?\C:\Windows\Temp\x")]
    public void Guard_DeniesUncAndDevicePaths(string path)
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(path, [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
    }

    [Fact]
    public void Guard_DeniesPathOnAnotherDrive()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"D:\Temp\x", [@"D:\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Not on the system drive", verdict.Reason);
    }

    [Fact]
    public void Guard_DeniesProfileAppDataProtectFolderEvenWhenRoot()
    {
        string path = @"C:\Users\dana\AppData\Roaming\Microsoft\Protect\x";
        SafetyVerdict verdict = CreateGuard().CheckDelete(path, [@"C:\Users\dana\AppData\Roaming\Microsoft\Protect"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Protected system location", verdict.Reason);
    }

    [Fact]
    public void Guard_DeniesProtectedFileName()
    {
        SafetyVerdict verdict = CreateGuard().CheckDelete(@"C:\Users\dana\Documents\mail.pst", [@"C:\Users\dana\Documents"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Protected file", verdict.Reason);
    }

    [Fact]
    public void ReportOnly_GuardDeniesEverything()
    {
        var policy = new PolicySettings { ReportOnly = true };
        PathSafetyGuard guard = CreateGuard(policy);

        SafetyVerdict temp = guard.CheckDelete(@"C:\Windows\Temp\a.tmp", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        SafetyVerdict profile = guard.CheckDelete(@"C:\Users\dana\Downloads\a.zip", [@"C:\Users\dana\Downloads"], DeleteIntent.FileUnderRoot);
        bool manualAllowed = guard.CheckManualRecycle(@"C:\Users\dana\Documents\notes.txt", MakeEnvironment(), out _).Allowed;

        Assert.False(temp.Allowed);
        Assert.False(profile.Allowed);
        Assert.False(manualAllowed);
        Assert.Equal("Cleaning is turned off by your organization", temp.Reason);
    }

    [Fact]
    public void Guard_DeniesExcludedPath()
    {
        PathSafetyGuard guard = CreateGuard(exclusions: [@"C:\Windows\Temp\keep"]);
        SafetyVerdict verdict = guard.CheckDelete(@"C:\Windows\Temp\keep\a.tmp", [@"C:\Windows\Temp"], DeleteIntent.FileUnderRoot);
        Assert.False(verdict.Allowed);
        Assert.Equal("Excluded", verdict.Reason);
    }

    [Fact]
    public void Guard_DeniesFileReachedThroughJunction()
    {
        using var sandbox = new TestSandbox();
        if (!IsOnSystemDrive(sandbox))
        {
            return; // %TEMP% is not on the system drive; the guard's drive rule cannot be exercised here.
        }

        sandbox.CreateDirectory("Work");
        sandbox.CreateDirectory("Precious");
        string precious = sandbox.CreateFile("Precious\\keep.txt", 16);
        sandbox.CreateJunction("Work\\link", sandbox.PathOf("Precious"));

        var denyList = new DenyList(new SandboxKnownPaths(sandbox), [], []);
        var guard = new PathSafetyGuard(denyList, new PolicySettings(), [], Serilog.Core.Logger.None);
        string throughLink = Path.Join(sandbox.PathOf("Work\\link"), "keep.txt");

        SafetyVerdict verdict = guard.CheckDelete(throughLink, [sandbox.PathOf("Work")], DeleteIntent.FileUnderRoot);

        Assert.False(verdict.Allowed);
        Assert.Equal("Path goes through a link", verdict.Reason);
        Assert.True(File.Exists(precious)); // the target of the link must survive the check
        sandbox.AssertInside(throughLink);
    }

    [Fact]
    public void ManualRecycle_InsideAppDataAllowedWithWarning()
    {
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(@"C:\Users\dana\AppData\Local\Something\cache.bin", MakeEnvironment(), out string? warning);
        Assert.True(verdict.Allowed, verdict.Reason);
        Assert.Equal(
            "This is app data. The app that owns it may lose its settings or data, or stop working until you reinstall it. You can restore it from the Recycle Bin.",
            warning);
    }

    /// <summary>AppData itself and its three top folders are never recycled as a whole.</summary>
    [Theory]
    [InlineData(@"C:\Users\dana\AppData")]
    [InlineData(@"C:\Users\dana\AppData\Local")]
    [InlineData(@"C:\Users\dana\AppData\Roaming")]
    [InlineData(@"C:\Users\dana\AppData\LocalLow")]
    [InlineData(@"C:\Users\dana\AppData\Local\Temp")]
    public void ManualRecycle_AppDataRootsDenied(string path)
    {
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(path, MakeEnvironment(), out string? warning);
        Assert.False(verdict.Allowed);
        Assert.Equal("Protected location", verdict.Reason);
        Assert.Null(warning);
    }

    /// <summary>Areas Windows manages stay protected inside AppData: Store app and WSL data, and Microsoft\Windows.</summary>
    [Theory]
    [InlineData(@"C:\Users\dana\AppData\Local\Packages\CanonicalGroupLimited.Ubuntu_79rhkp1fndgsc")]
    [InlineData(@"C:\Users\dana\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\x.lnk")]
    [InlineData(@"C:\Users\dana\AppData\Local\Microsoft\Windows\INetCache\x.dat")]
    public void ManualRecycle_AppDataWindowsAndPackagesDenied(string path)
    {
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(path, MakeEnvironment(), out _);
        Assert.False(verdict.Allowed);
        Assert.Equal("Protected location", verdict.Reason);
    }

    /// <summary>The absolute deny entries inside AppData (credentials, keys, Office, OneDrive) are refused first.</summary>
    [Theory]
    [InlineData(@"C:\Users\dana\AppData\Roaming\Microsoft\Credentials\x")]
    [InlineData(@"C:\Users\dana\AppData\Local\Microsoft\Office\x")]
    [InlineData(@"C:\Users\dana\AppData\Local\Microsoft\OneDrive\x")]
    public void ManualRecycle_AppDataCredentialsDenied(string path)
    {
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(path, MakeEnvironment(), out _);
        Assert.False(verdict.Allowed);
        Assert.Equal("Protected system location", verdict.Reason);
    }

    [Fact]
    public void ManualRecycle_ProfileFileAllowed()
    {
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(@"C:\Users\dana\Documents\notes.txt", MakeEnvironment(), out string? warning);
        Assert.True(verdict.Allowed, verdict.Reason);
        Assert.Null(warning);
    }

    [Fact]
    public void ManualRecycle_OneDriveAllowedWithWarning()
    {
        var oneDrive = new OneDriveAccount("key", "Dana", @"C:\Users\dana\OneDrive", IsBusiness: false);
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(@"C:\Users\dana\OneDrive\Docs\a.docx", MakeEnvironment(false, oneDrive), out string? warning);
        Assert.True(verdict.Allowed, verdict.Reason);
        Assert.Equal(
            "This file is in OneDrive. Deleting it removes it from OneDrive on all your devices. To save space without deleting, use 'Free up space' instead.",
            warning);
    }

    [Fact]
    public void ManualRecycle_ProgramFilesDenied()
    {
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(@"C:\Program Files\App\app.exe", MakeEnvironment(), out _);
        Assert.False(verdict.Allowed);
        Assert.Equal("Protected location", verdict.Reason);
    }

    [Fact]
    public void ManualRecycle_RootCustomFolderAllowed()
    {
        PathSafetyGuard guard = CreateGuard();
        SafetyVerdict verdict = guard.CheckManualRecycle(@"C:\Projects\old\archive.zip", MakeEnvironment(), out _);
        Assert.True(verdict.Allowed, verdict.Reason);
    }

    private static bool IsOnSystemDrive(TestSandbox sandbox) =>
        PathUtil.IsStrictlyUnder(PathUtil.Normalize(sandbox.Root), PathUtil.SystemDriveRoot);
}
