namespace StoragePilot.Core.Model;

/// <summary>Totals for one extension across the scan.</summary>
public sealed record ExtensionStat(ushort Id, string Extension, long Bytes, long FileCount);
