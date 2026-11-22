using Microsoft.Win32;
using Serilog;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Platform;

/// <summary>Finds the OneDrive accounts of the interactive user (spec 10.6). Read-only. UserEmail is never read.</summary>
public sealed class OneDriveLocator
{
    private readonly ILogger _log;

    public OneDriveLocator(ILogger log)
    {
        _log = log;
    }

    /// <returns>The accounts whose folder exists. Empty when targetUser is null.</returns>
    public IReadOnlyList<OneDriveAccount> GetAccounts(UserProfileInfo? targetUser)
    {
        var accounts = new List<OneDriveAccount>();
        if (targetUser is null)
        {
            return accounts;
        }

        try
        {
            // Works for the signed-in user's own SID without admin; any loaded hive works with admin.
            using RegistryKey? accountsKey = Registry.Users.OpenSubKey(
                $"{targetUser.Sid}\\Software\\Microsoft\\OneDrive\\Accounts", writable: false);
            if (accountsKey is null)
            {
                return accounts;
            }

            foreach (string keyName in accountsKey.GetSubKeyNames())
            {
                OneDriveAccount? account = TryReadAccount(accountsKey, keyName);
                if (account is not null)
                {
                    accounts.Add(account);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "Could not enumerate OneDrive accounts.");
        }

        return accounts;
    }

    private OneDriveAccount? TryReadAccount(RegistryKey accountsKey, string keyName)
    {
        try
        {
            using RegistryKey? key = accountsKey.OpenSubKey(keyName, writable: false);
            string? userFolder = key?.GetValue("UserFolder") as string;
            if (string.IsNullOrWhiteSpace(userFolder) || !Directory.Exists(userFolder))
            {
                return null;
            }

            string displayName = key?.GetValue("DisplayName") as string ?? keyName;
            return new OneDriveAccount(
                keyName,
                displayName,
                PathUtil.Normalize(userFolder),
                keyName.StartsWith("Business", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "Skipped a OneDrive account entry.");
            return null;
        }
    }
}
