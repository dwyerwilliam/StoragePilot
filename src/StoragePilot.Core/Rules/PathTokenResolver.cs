using System.Text;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Rules;

/// <summary>Replaces path tokens in rule targets with real paths (§11.2). Tokens are case-sensitive.</summary>
public sealed class PathTokenResolver
{
    private static readonly string[] UserTokens =
        ["{UserProfile}", "{LocalAppData}", "{RoamingAppData}", "{Downloads}", "{Temp}", "{OneDrive}"];

    private readonly IKnownPaths _paths;
    private readonly IReadOnlyList<OneDriveAccount> _oneDriveAccounts;

    public PathTokenResolver(IKnownPaths paths, IReadOnlyList<OneDriveAccount> oneDriveAccounts)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(oneDriveAccounts);
        _paths = paths;
        _oneDriveAccounts = oneDriveAccounts;
    }

    /// <summary>Replaces tokens. Returns 0..n normalized paths. Throws RuleCatalogException for unknown tokens
    /// or for user tokens with profile == null.</summary>
    public IReadOnlyList<string> Resolve(string template, UserProfileInfo? profile)
    {
        ArgumentException.ThrowIfNullOrEmpty(template);

        var results = new List<string> { string.Empty };
        var literal = new StringBuilder();
        int i = 0;
        while (i < template.Length)
        {
            char c = template[i];
            if (c == '}')
            {
                throw Error(template, "a closing '}' without an opening '{'");
            }

            if (c != '{')
            {
                literal.Append(c);
                i++;
                continue;
            }

            int close = template.IndexOf('}', i + 1);
            if (close < 0)
            {
                throw Error(template, "an opening '{' without a closing '}'");
            }

            string token = template.Substring(i, close - i + 1);
            if (token.IndexOf('{', 1) >= 0)
            {
                throw Error(template, "a literal '{' inside a token");
            }

            AppendLiteral(results, literal);
            IReadOnlyList<string> values = ResolveToken(template, token, profile);
            var next = new List<string>(results.Count * values.Count);
            foreach (string prefix in results)
            {
                foreach (string value in values)
                {
                    next.Add(prefix + value);
                }
            }

            results = next;
            i = close + 1;
        }

        AppendLiteral(results, literal);

        var normalized = new List<string>(results.Count);
        string root = PathUtil.Normalize(_paths.SystemDrive);
        foreach (string raw in results)
        {
            if (!Path.IsPathFullyQualified(raw))
            {
                throw Error(template, $"the result '{raw}' is not a fully qualified path");
            }

            string path = PathUtil.Normalize(raw);
            if (PathUtil.PathEquals(path, root))
            {
                throw Error(template, "the result is the drive root, which no rule may target");
            }

            if (!PathUtil.IsSameOrUnder(path, root))
            {
                throw Error(template, $"the result '{path}' is not on the system drive");
            }

            normalized.Add(path);
        }

        return normalized;
    }

    /// <summary>True if the template contains a token that needs a user profile.</summary>
    public static bool UsesUserToken(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        foreach (string token in UserTokens)
        {
            if (template.Contains(token, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendLiteral(List<string> results, StringBuilder literal)
    {
        if (literal.Length == 0)
        {
            return;
        }

        string text = literal.ToString();
        for (int k = 0; k < results.Count; k++)
        {
            results[k] += text;
        }

        literal.Clear();
    }

    private IReadOnlyList<string> ResolveToken(string template, string token, UserProfileInfo? profile)
    {
        switch (token)
        {
            case "{SystemDrive}":
                return [_paths.SystemDrive.TrimEnd('\\')];
            case "{WinDir}":
                return [_paths.WinDir];
            case "{ProgramData}":
                return [_paths.ProgramData];
            case "{ProgramFiles}":
                return [_paths.ProgramFiles];
            case "{ProgramFilesX86}":
                return [_paths.ProgramFilesX86];
            case "{UsersRoot}":
                return [_paths.UsersRoot];
            case "{UserProfile}":
            case "{LocalAppData}":
            case "{RoamingAppData}":
            case "{Downloads}":
            case "{Temp}":
            case "{OneDrive}":
                break;
            default:
                throw Error(template, $"the unknown token '{token}'");
        }

        if (profile is null)
        {
            throw Error(template, $"the user token '{token}' needs a user profile");
        }

        if (token == "{OneDrive}")
        {
            // The accounts are already limited to the interactive user (§10.6).
            return _oneDriveAccounts.Select(account => account.UserFolder).ToList();
        }

        UserFolders folders = _paths.GetUserFolders(profile);
        return token switch
        {
            "{UserProfile}" => [folders.UserProfile],
            "{LocalAppData}" => [folders.LocalAppData],
            "{RoamingAppData}" => [folders.RoamingAppData],
            "{Downloads}" => [folders.Downloads],
            _ => [folders.Temp],
        };
    }

    private static RuleCatalogException Error(string template, string reason) =>
        new([$"Target template '{template}' is invalid: {reason}."]);
}
