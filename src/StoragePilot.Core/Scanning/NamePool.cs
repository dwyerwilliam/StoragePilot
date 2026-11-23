namespace StoragePilot.Core.Scanning;

/// <summary>
/// One string instance per distinct file or folder name during a scan (many names repeat: index.js, LICENSE, ...).
/// Thread-safe: 64 shards, each a HashSet locked on its own. Created per scan and dropped after it.
/// </summary>
internal sealed class NamePool
{
    private const int ShardCount = 64;
    private readonly HashSet<string>[] _shards = new HashSet<string>[ShardCount];

    public NamePool()
    {
        for (int i = 0; i < ShardCount; i++)
        {
            _shards[i] = new HashSet<string>(StringComparer.Ordinal);
        }
    }

    /// <summary>The pooled string equal to name (ordinal), creating it on first use.</summary>
    public string Get(ReadOnlySpan<char> name)
    {
        HashSet<string> shard = _shards[(int)((uint)string.GetHashCode(name) % ShardCount)];
        lock (shard)
        {
            HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = shard.GetAlternateLookup<ReadOnlySpan<char>>();
            if (lookup.TryGetValue(name, out string? existing))
            {
                return existing;
            }

            string created = new(name);
            shard.Add(created);
            return created;
        }
    }
}
