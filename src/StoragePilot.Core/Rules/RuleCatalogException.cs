namespace StoragePilot.Core.Rules;

/// <summary>Thrown when rules.json is invalid. A broken catalog is a release blocker (§12.3).</summary>
public sealed class RuleCatalogException : Exception
{
    public RuleCatalogException(IReadOnlyList<string> errors)
        : base(string.Join(System.Environment.NewLine, errors))
    {
        Errors = errors;
    }

    public IReadOnlyList<string> Errors { get; }
}
