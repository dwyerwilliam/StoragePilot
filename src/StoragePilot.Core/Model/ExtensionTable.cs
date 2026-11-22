namespace StoragePilot.Core.Model;

/// <summary>Maps lower-case extensions (".dll") to small ids. Thread-safe for concurrent GetOrAdd during scans.</summary>
public sealed class ExtensionTable
{
    public const ushort NoExtensionId = 0;
    private const int MaxExtensionLength = 16;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ushort> _ids =
        new(StringComparer.Ordinal);
    private readonly List<string> _names = new() { string.Empty };
    private readonly object _gate = new();

    public int Count { get { lock (_gate) { return _names.Count; } } }

    public string GetName(ushort id) { lock (_gate) { return id < _names.Count ? _names[id] : string.Empty; } }

    /// <summary>Returns the id for a file name's extension. Never throws.</summary>
    public ushort GetOrAddForFileName(string fileName)
    {
        string key = GetExtensionKey(fileName);
        if (key.Length == 0) return NoExtensionId;
        if (_ids.TryGetValue(key, out ushort existing)) return existing;

        lock (_gate)
        {
            if (_ids.TryGetValue(key, out existing)) return existing;
            if (_names.Count >= ushort.MaxValue) return NoExtensionId; // overflow: treat as no extension
            ushort id = (ushort)_names.Count;
            _names.Add(key);
            _ids[key] = id;
            return id;
        }
    }

    /// <summary>".DLL" → ".dll". No dot, leading dot only ("." files), trailing dot, or length over 16 → "".</summary>
    public static string GetExtensionKey(string fileName)
    {
        int dot = fileName.LastIndexOf('.');
        if (dot <= 0 || dot == fileName.Length - 1) return string.Empty;
        int length = fileName.Length - dot;
        if (length > MaxExtensionLength) return string.Empty;
        return fileName.Substring(dot).ToLowerInvariant();
    }
}
