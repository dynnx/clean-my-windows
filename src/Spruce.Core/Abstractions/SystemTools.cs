namespace Spruce.Core.Abstractions;

// What the My Tools page reads and the helper changes beyond the catalogue: DNS servers, one power setting, shadow
// copies. Spruce.Windows implements them; Spruce.Core.Tests has fakes. Optional members of SystemAccess / the helper's
// system bundle: null = this build or platform can't do it, and the tool says so instead of pretending.

/// <summary>One network adapter's DNS setup. Automatic = the servers come from the network (DHCP); the server lists
/// are then what the network handed out (read-only facts, never written back). HasV6: IPv6 is bound on the adapter.</summary>
public sealed record DnsConfig(string AdapterId, string Name, bool V4Automatic, IReadOnlyList<string> V4Servers,
    bool V6Automatic, IReadOnlyList<string> V6Servers, bool HasV6 = true);

public interface IDnsSettings
{
    /// <summary>Adapters that are up, physical (not loopback, tunnel or virtual switch), in a stable order.</summary>
    IReadOnlyList<DnsConfig> ActiveAdapters();

    /// <summary>One adapter by its id (Windows: the interface GUID), whether it is up or not; null when it is gone.</summary>
    DnsConfig? Read(string adapterId);

    /// <summary>Makes the adapter's DNS what <paramref name="target"/> says: automatic (DHCP) or exactly its servers, for
    /// IPv4 and (when the adapter has it) IPv6. Throws when Windows refuses.</summary>
    Task SetAsync(DnsConfig target, CancellationToken ct);

    /// <summary>Empties the DNS resolver cache so the change is used at once.</summary>
    Task FlushCacheAsync(CancellationToken ct);
}

/// <summary>A power setting's indexes on one scheme. Min/Max: the range Windows allows (null when not reported).</summary>
public sealed record PowerValue(uint Ac, uint Dc, uint? Min = null, uint? Max = null);

/// <summary>One power scheme on this PC: its GUID (lower case) and its name as powercfg lists it.</summary>
public sealed record PowerScheme(string Guid, string Name);

public interface IPowerSettings
{
    /// <summary>The active power scheme's GUID (lower case), or null when it can't be read.</summary>
    string? ActiveScheme();

    /// <summary>Every power scheme on this PC (powercfg /list); empty when they can't be read.</summary>
    IReadOnlyList<PowerScheme> Schemes() => [];

    /// <summary>A setting's values on <paramref name="scheme"/> (a GUID or SCHEME_CURRENT); null when the scheme has no
    /// such setting. <paramref name="subgroup"/> and <paramref name="setting"/> are GUIDs or powercfg aliases.</summary>
    PowerValue? Query(string scheme, string subgroup, string setting);

    /// <summary>Sets the plugged-in (AC) index, and re-applies the scheme when it is the active one.</summary>
    Task SetAcAsync(string scheme, string subgroup, string setting, uint value, CancellationToken ct);
}

/// <summary>One Volume Shadow Copy. VolumeId: the volume it belongs to (\\?\Volume{guid}\); Drive: its letter ("C:")
/// when it has one.</summary>
public sealed record ShadowCopy(string Id, string VolumeId, string? Drive, DateTimeOffset CreatedUtc);

public interface IShadowCopies
{
    IReadOnlyList<ShadowCopy> List();

    /// <summary>Deletes one shadow copy by its id ({GUID}). False when Windows refused or it is gone.</summary>
    bool Delete(string id);
}
