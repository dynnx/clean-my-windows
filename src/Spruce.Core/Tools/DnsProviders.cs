namespace Spruce.Core.Tools;

/// <summary>A public DNS service's fixed addresses. The helper only ever writes these (or DHCP); the app never sends an
/// address.</summary>
public sealed record DnsProviderServers(string Id, IReadOnlyList<string> V4, IReadOnlyList<string> V6);

public static class DnsProviders
{
    public const string Cloudflare = "cloudflare";
    public const string Google = "google";
    public const string Quad9 = "quad9";

    public static readonly IReadOnlyList<DnsProviderServers> All =
    [
        new(Cloudflare, ["1.1.1.1", "1.0.0.1"], ["2606:4700:4700::1111", "2606:4700:4700::1001"]),
        new(Google, ["8.8.8.8", "8.8.4.4"], ["2001:4860:4860::8888", "2001:4860:4860::8844"]),
        new(Quad9, ["9.9.9.9", "149.112.112.112"], ["2620:fe::fe", "2620:fe::9"]),
    ];

    public static DnsProviderServers? Find(string id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

    /// <summary>Which provider a set of servers belongs to: every server (IPv4 and IPv6) must be one of that provider's
    /// addresses, and at least one IPv4 server must be set. Null for anything else (another service, a router, mixed).</summary>
    public static string? Identify(IReadOnlyList<string> v4, IReadOnlyList<string> v6)
    {
        if (v4.Count == 0) return null;
        foreach (var p in All)
        {
            var known = p.V4.Concat(p.V6).Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (v4.Concat(v6).All(s => known.Contains(Normalize(s)))) return p.Id;
        }
        return null;
    }

    /// <summary>IPv6 servers are written in different short forms ("2620:fe::fe" vs "2620:00fe::00fe"); compare parsed.</summary>
    private static string Normalize(string s) =>
        System.Net.IPAddress.TryParse(s.Trim(), out var ip) ? ip.ToString() : s.Trim();
}

/// <summary>
/// The netsh command lines that set one adapter's DNS for one address family. Fixed verbs, the adapter by its interface
/// index (a number), and only IP literals that pass <see cref="HostsFile.IsValidAddress"/> for the right family: nothing
/// a caller writes reaches the command line as text.
/// </summary>
public static class DnsCommands
{
    public static IReadOnlyList<IReadOnlyList<string>> Build(int interfaceIndex, bool ipv6, bool automatic, IReadOnlyList<string> servers)
    {
        if (interfaceIndex <= 0) throw new ArgumentOutOfRangeException(nameof(interfaceIndex));
        var family = ipv6 ? "ipv6" : "ipv4";
        var name = "name=" + interfaceIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (automatic || servers.Count == 0)
            return [["interface", family, "set", "dnsservers", name, "source=dhcp"]];
        foreach (var s in servers)
            if (!HostsFile.IsValidAddress(s) || HostsFile.IsIPv6(s) != ipv6)
                throw new ArgumentException("Not an " + family + " address.", nameof(servers));
        var list = new List<IReadOnlyList<string>>
        {
            new[] { "interface", family, "set", "dnsservers", name, "source=static", "address=" + servers[0], "register=primary", "validate=no" },
        };
        for (var i = 1; i < servers.Count; i++)
            list.Add(["interface", family, "add", "dnsservers", name, "address=" + servers[i],
                "index=" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "validate=no"]);
        return list;
    }
}
