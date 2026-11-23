namespace StoragePilot.Core.Policy;

/// <summary>Source of raw policy values (TECHNICAL_SPEC 19.2). The registry is the real source; tests use a fake.</summary>
public interface IPolicySource
{
    object? GetValue(string name);              // null when missing
}
