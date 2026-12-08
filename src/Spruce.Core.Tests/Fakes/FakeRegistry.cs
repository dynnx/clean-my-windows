using System.Text;
using Spruce.Core.Abstractions;
using Spruce.Core.Journal;

namespace Spruce.Core.Tests.Fakes;

/// <summary>In-memory registry. Keys and value names are case-insensitive like the real one. Thread-safe.</summary>
public sealed class FakeRegistry : IRegistry
{
    private sealed class Key(string path)
    {
        public string Path = path;
        public readonly Dictionary<string, RegValue> Values = new(StringComparer.OrdinalIgnoreCase);
        public string? Security;
    }

    /// <summary>Keys (hive\path) whose security can't be put back, to simulate Windows refusing the owner.</summary>
    public HashSet<string> DenySecurity { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The security a newly created key gets (Windows: its inherited entries). Null by default.</summary>
    public string? DefaultSecurity { get; set; }

    public string? GetKeySecurity(RegHive hive, string path)
    {
        lock (_gate) return _keys.TryGetValue(K(hive, path), out var k) ? k.Security : null;
    }

    public void SetKeySecurity(RegHive hive, string path, string sddl)
    {
        lock (_gate)
        {
            if (DenySecurity.Contains(K(hive, path))) throw new UnauthorizedAccessException($"Access denied: {K(hive, path)}");
            if (!_keys.TryGetValue(K(hive, path), out var k)) throw new InvalidOperationException($"No key {K(hive, path)}");
            k.Security = sddl;
            WriteCount++;
        }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Key> _keys = new(StringComparer.OrdinalIgnoreCase);
    public int WriteCount { get; private set; }
    /// <summary>Paths (hive\path) whose writes throw, to simulate access denied.</summary>
    public HashSet<string> DenyWrites { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static string K(RegHive hive, string path) => hive + "\\" + path.Trim('\\');

    private void CheckWrite(RegHive hive, string path)
    {
        if (DenyWrites.Any(d => K(hive, path).StartsWith(d, StringComparison.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException($"Access denied: {K(hive, path)}");
    }

    private Key Ensure(RegHive hive, string path)
    {
        var parts = path.Trim('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        Key? last = null;
        for (var i = 1; i <= parts.Length; i++)
        {
            var p = string.Join('\\', parts.Take(i));
            var k = K(hive, p);
            if (!_keys.TryGetValue(k, out last)) _keys[k] = last = new Key(p) { Security = DefaultSecurity };
        }
        return last ?? throw new ArgumentException("Empty key path");
    }

    public RegValue? GetValue(RegHive hive, string path, string name)
    {
        lock (_gate) return _keys.TryGetValue(K(hive, path), out var k) && k.Values.TryGetValue(name, out var v) ? v : null;
    }

    public void SetValue(RegHive hive, string path, string name, RegValue value)
    {
        lock (_gate)
        {
            CheckWrite(hive, path);
            Ensure(hive, path).Values[name] = Clone(value);
            WriteCount++;
        }
    }

    public void DeleteValue(RegHive hive, string path, string name)
    {
        lock (_gate)
        {
            CheckWrite(hive, path);
            if (_keys.TryGetValue(K(hive, path), out var k)) k.Values.Remove(name);
            WriteCount++;
        }
    }

    public bool KeyExists(RegHive hive, string path)
    {
        lock (_gate) return _keys.ContainsKey(K(hive, path));
    }

    public void CreateKey(RegHive hive, string path)
    {
        lock (_gate) { CheckWrite(hive, path); Ensure(hive, path); WriteCount++; }
    }

    public void DeleteKey(RegHive hive, string path)
    {
        lock (_gate)
        {
            CheckWrite(hive, path);
            var k = K(hive, path);
            foreach (var key in _keys.Keys.Where(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase)
                                                     || x.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
                _keys.Remove(key);
            WriteCount++;
        }
    }

    public IReadOnlyList<string> GetValueNames(RegHive hive, string path)
    {
        lock (_gate) return _keys.TryGetValue(K(hive, path), out var k) ? k.Values.Keys.ToList() : [];
    }

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string path)
    {
        lock (_gate)
        {
            var prefix = K(hive, path) + "\\";
            return _keys.Keys.Where(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && x.IndexOf('\\', prefix.Length) < 0)
                .Select(x => _keys[x].Path[(_keys[x].Path.LastIndexOf('\\') + 1)..]).ToList();
        }
    }

    private static RegValue Clone(RegValue v) => v.Data switch
    {
        byte[] b => v with { Data = b.ToArray() },
        string[] s => v with { Data = s.ToArray() },
        _ => v,
    };

    /// <summary>Canonical dump of every key and value, sorted, for byte-for-byte comparisons.</summary>
    public string Snapshot()
    {
        lock (_gate)
        {
            var sb = new StringBuilder();
            foreach (var (name, key) in _keys.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                sb.Append('[').Append(name).Append(']');
                if (key.Security is not null) sb.Append(" sd=").Append(key.Security);
                sb.Append('\n');
                foreach (var (vn, v) in key.Values.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var d = RegValueData.From(v);
                    sb.Append(vn).Append('=').Append(d.Kind).Append(':').Append(d.Number).Append(d.Text).Append(d.Base64)
                      .Append(string.Join('|', d.Lines ?? [])).Append('\n');
                }
            }
            return sb.ToString();
        }
    }
}
