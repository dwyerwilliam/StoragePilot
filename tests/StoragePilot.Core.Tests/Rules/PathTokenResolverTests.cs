using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Rules;

public sealed class PathTokenResolverTests
{
    private static readonly UserProfileInfo Dana = new(
        "S-1-5-21-1000", "dana", Path.Join(PathUtil.SystemDriveRoot, "Users", "dana"), IsInteractiveUser: true, IsProcessUser: true);

    private static PathTokenResolver CreateResolver(IReadOnlyList<OneDriveAccount>? accounts = null) =>
        new(new FakeKnownPaths(), accounts ?? []);

    [Fact]
    public void PathTokenResolver_ResolvesSystemTokens()
    {
        PathTokenResolver resolver = CreateResolver();
        string systemDrive = PathUtil.SystemDriveRoot;

        IReadOnlyList<string> windows = resolver.Resolve("{WinDir}\\SoftwareDistribution\\Download", null);
        IReadOnlyList<string> oldInstall = resolver.Resolve("{SystemDrive}\\Windows.old", null);
        IReadOnlyList<string> programData = resolver.Resolve("{ProgramData}\\PatchMyPC\\Logs", null);

        Assert.Equal([Path.Join(systemDrive, "Windows", "SoftwareDistribution", "Download")], windows);
        Assert.Equal([Path.Join(systemDrive, "Windows.old")], oldInstall);
        Assert.Equal([Path.Join(systemDrive, "ProgramData", "PatchMyPC", "Logs")], programData);
    }

    [Fact]
    public void PathTokenResolver_ResolvesUserTokensForProfile()
    {
        PathTokenResolver resolver = CreateResolver();

        IReadOnlyList<string> temp = resolver.Resolve("{LocalAppData}\\Temp", Dana);
        IReadOnlyList<string> downloads = resolver.Resolve("{Downloads}\\*.msi", Dana);

        Assert.Single(temp);
        Assert.Equal(Path.Join(Dana.ProfilePath, "AppData", "Local", "Temp"), temp[0]);
        Assert.Equal(Path.Join(Dana.ProfilePath, "Downloads", "*.msi"), downloads[0]);
    }

    [Fact]
    public void PathTokenResolver_ResolvesOneDriveToSeveralPaths()
    {
        string personal = Path.Join(Dana.ProfilePath, "OneDrive");
        string business = Path.Join(Dana.ProfilePath, "OneDrive - Contoso");
        PathTokenResolver resolver = CreateResolver(
        [
            new OneDriveAccount("Personal", "Personal", personal, IsBusiness: false),
            new OneDriveAccount("Business1", "Contoso", business, IsBusiness: true),
        ]);

        IReadOnlyList<string> paths = resolver.Resolve("{OneDrive}\\Pictures", Dana);

        Assert.Equal([Path.Join(personal, "Pictures"), Path.Join(business, "Pictures")], paths);
    }

    [Fact]
    public void PathTokenResolver_RejectsUnknownToken()
    {
        PathTokenResolver resolver = CreateResolver();

        Assert.Throws<RuleCatalogException>(() => resolver.Resolve("{Nonsense}\\x", Dana));
        Assert.Throws<RuleCatalogException>(() => resolver.Resolve("{localappdata}\\x", Dana));
    }

    [Fact]
    public void PathTokenResolver_RejectsUserTokenWithoutProfile()
    {
        PathTokenResolver resolver = CreateResolver();

        Assert.Throws<RuleCatalogException>(() => resolver.Resolve("{LocalAppData}\\Temp", null));
    }

    [Fact]
    public void PathTokenResolver_RejectsDriveRoot()
    {
        PathTokenResolver resolver = CreateResolver();

        Assert.Throws<RuleCatalogException>(() => resolver.Resolve("{SystemDrive}\\", null));
    }

    [Fact]
    public void PathTokenResolver_RejectsLiteralBrace()
    {
        PathTokenResolver resolver = CreateResolver();

        Assert.Throws<RuleCatalogException>(() => resolver.Resolve("{WinDir}\\a{b", null));
        Assert.Throws<RuleCatalogException>(() => resolver.Resolve("{WinDir}\\a}b", null));
    }

    [Fact]
    public void PathTokenResolver_UsesUserToken_DetectsOnlyUserTokens()
    {
        Assert.True(PathTokenResolver.UsesUserToken("{LocalAppData}\\Temp"));
        Assert.True(PathTokenResolver.UsesUserToken("{OneDrive}\\x"));
        Assert.False(PathTokenResolver.UsesUserToken("{WinDir}\\Installer"));
    }
}
