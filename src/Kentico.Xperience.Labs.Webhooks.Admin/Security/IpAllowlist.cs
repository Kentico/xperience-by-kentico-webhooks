using System.Net;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// IP allowlist of an incoming webhook: IP addresses or CIDR ranges, one per line (commas also separate).
/// </summary>
public sealed class IpAllowlist
{
    private IpAllowlist(IReadOnlyList<IPNetwork> networks) => Networks = networks;

    /// <summary>
    /// Parsed ranges. A single address is a /32 (IPv4) or /128 (IPv6) range.
    /// </summary>
    public IReadOnlyList<IPNetwork> Networks { get; }

    /// <summary>
    /// Whether the list is empty (all addresses allowed).
    /// </summary>
    public bool IsEmpty => Networks.Count == 0;

    /// <summary>
    /// Whether <paramref name="address"/> is allowed. An empty list allows every address. IPv4-mapped IPv6 addresses
    /// are compared as IPv4.
    /// </summary>
    public bool Allows(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (IsEmpty)
        {
            return true;
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return Networks.Any(n => n.Contains(normalized));
    }

    /// <summary>
    /// Parses the stored text. Returns <see langword="false"/> with the first invalid entry in <paramref name="error"/>.
    /// </summary>
    public static bool TryParse(string? text, out IpAllowlist allowlist, out string? error)
    {
        var parsed = new List<IPNetwork>();
        error = null;

        foreach (string entry in Split(text))
        {
            if (entry.Contains('/', StringComparison.Ordinal))
            {
                if (!IPNetwork.TryParse(entry, out var network))
                {
                    error = $"'{entry}' is not a valid CIDR range (for example 203.0.113.0/24).";
                    allowlist = new IpAllowlist([]);
                    return false;
                }
                parsed.Add(network);
            }
            else if (IPAddress.TryParse(entry, out var address))
            {
                var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
                parsed.Add(new IPNetwork(normalized, normalized.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128));
            }
            else
            {
                error = $"'{entry}' is not a valid IP address or CIDR range.";
                allowlist = new IpAllowlist([]);
                return false;
            }
        }

        allowlist = new IpAllowlist(parsed);
        return true;
    }

    private static IEnumerable<string> Split(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
