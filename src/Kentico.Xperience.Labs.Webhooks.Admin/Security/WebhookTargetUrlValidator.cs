using System.Net;
using System.Net.Sockets;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// Checks outgoing target URLs against the outbound URL rules (HTTPS, no private or local addresses, optional host allowlist).
/// Use it when a webhook is saved and again before every send, so a DNS change cannot point a saved URL at a private address.
/// </summary>
public interface IWebhookTargetUrlValidator
{
    /// <summary>
    /// Validates <paramref name="url"/>, resolving its host name.
    /// </summary>
    public Task<WebhookTargetUrlValidationResult> ValidateAsync(string? url, CancellationToken cancellationToken = default);
}

/// <summary>
/// Result of <see cref="IWebhookTargetUrlValidator.ValidateAsync"/>.
/// </summary>
/// <param name="IsValid">Whether the URL may be used.</param>
/// <param name="Error">Why the URL was rejected.</param>
/// <param name="Uri">The parsed URL, when it is absolute.</param>
/// <param name="Addresses">Resolved addresses that passed the checks. Connect only to these to avoid a second DNS lookup.
/// Empty when the address check was skipped (<see cref="KenticoLabsWebhooksOptions.AllowInsecureTargets"/>).</param>
public sealed record WebhookTargetUrlValidationResult(bool IsValid, string? Error, Uri? Uri, IReadOnlyList<IPAddress> Addresses)
{
    internal static WebhookTargetUrlValidationResult Fail(string error, Uri? uri = null) => new(false, error, uri, []);
}

/// <summary>
/// Resolves host names. Replace it in tests.
/// </summary>
public interface IWebhookHostResolver
{
    /// <summary>
    /// Returns the addresses of <paramref name="host"/>.
    /// </summary>
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}

internal sealed class DnsWebhookHostResolver : IWebhookHostResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Dns.GetHostAddressesAsync(host, cancellationToken);
}

/// <summary>
/// Default <see cref="IWebhookTargetUrlValidator"/>.
/// </summary>
internal sealed class WebhookTargetUrlValidator(IOptionsMonitor<KenticoLabsWebhooksOptions> options, IWebhookHostResolver resolver) : IWebhookTargetUrlValidator
{
    public async Task<WebhookTargetUrlValidationResult> ValidateAsync(string? url, CancellationToken cancellationToken = default)
    {
        var settings = options.CurrentValue;

        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return WebhookTargetUrlValidationResult.Fail("The URL must be absolute, for example https://example.com/webhooks.");
        }

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            return WebhookTargetUrlValidationResult.Fail("The URL must use https.", uri);
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !settings.AllowInsecureTargets)
        {
            return WebhookTargetUrlValidationResult.Fail("The URL must use https.", uri);
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return WebhookTargetUrlValidationResult.Fail("The URL must not contain a user name or password. Use target authentication instead.", uri);
        }

        string host = uri.IdnHost;
        var allowlist = settings.AllowedTargetHosts;
        if (allowlist is { Count: > 0 } && !allowlist.Any(entry => HostMatches(host, entry)))
        {
            return WebhookTargetUrlValidationResult.Fail($"The host '{host}' is not in {KenticoLabsWebhooksOptions.SECTION_NAME}:{nameof(KenticoLabsWebhooksOptions.AllowedTargetHosts)}.", uri);
        }

        if (settings.AllowInsecureTargets)
        {
            return new WebhookTargetUrlValidationResult(true, null, uri, []);
        }

        IPAddress[] addresses;
        if (IPAddress.TryParse(uri.HostNameType == UriHostNameType.IPv6 ? host.Trim('[', ']') : host, out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await resolver.ResolveAsync(host, cancellationToken);
            }
            catch (SocketException)
            {
                return WebhookTargetUrlValidationResult.Fail($"The host '{host}' cannot be resolved.", uri);
            }

            if (addresses.Length == 0)
            {
                return WebhookTargetUrlValidationResult.Fail($"The host '{host}' cannot be resolved.", uri);
            }
        }

        foreach (var address in addresses)
        {
            if (IsBlocked(address, out string? reason))
            {
                return WebhookTargetUrlValidationResult.Fail($"The host '{host}' resolves to a {reason} address ({address}), which is not allowed.", uri);
            }
        }

        return new WebhookTargetUrlValidationResult(true, null, uri, addresses);
    }

    internal static bool HostMatches(string host, string entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return false;
        }

        entry = entry.Trim();
        if (entry.StartsWith("*.", StringComparison.Ordinal))
        {
            return host.EndsWith(entry[1..], StringComparison.OrdinalIgnoreCase) && host.Length > entry.Length - 1;
        }

        return string.Equals(host, entry, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether an address is loopback, private, link-local, unspecified, multicast, or otherwise not publicly routable.
    /// IPv4-mapped IPv6 addresses are checked as IPv4.
    /// </summary>
    internal static bool IsBlocked(IPAddress address, out string? reason)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        reason = address.AddressFamily switch
        {
            AddressFamily.InterNetwork => CheckIPv4(address.GetAddressBytes()),
            AddressFamily.InterNetworkV6 => CheckIPv6(address),
            AddressFamily.Unknown => throw new NotImplementedException(),
            AddressFamily.Unspecified => throw new NotImplementedException(),
            AddressFamily.Unix => throw new NotImplementedException(),
            AddressFamily.ImpLink => throw new NotImplementedException(),
            AddressFamily.Pup => throw new NotImplementedException(),
            AddressFamily.Chaos => throw new NotImplementedException(),
            AddressFamily.Ipx => throw new NotImplementedException(),
            AddressFamily.Iso => throw new NotImplementedException(),
            AddressFamily.Ecma => throw new NotImplementedException(),
            AddressFamily.DataKit => throw new NotImplementedException(),
            AddressFamily.Ccitt => throw new NotImplementedException(),
            AddressFamily.Sna => throw new NotImplementedException(),
            AddressFamily.DecNet => throw new NotImplementedException(),
            AddressFamily.DataLink => throw new NotImplementedException(),
            AddressFamily.Lat => throw new NotImplementedException(),
            AddressFamily.HyperChannel => throw new NotImplementedException(),
            AddressFamily.AppleTalk => throw new NotImplementedException(),
            AddressFamily.NetBios => throw new NotImplementedException(),
            AddressFamily.VoiceView => throw new NotImplementedException(),
            AddressFamily.FireFox => throw new NotImplementedException(),
            AddressFamily.Banyan => throw new NotImplementedException(),
            AddressFamily.Atm => throw new NotImplementedException(),
            AddressFamily.Cluster => throw new NotImplementedException(),
            AddressFamily.Ieee12844 => throw new NotImplementedException(),
            AddressFamily.Irda => throw new NotImplementedException(),
            AddressFamily.NetworkDesigners => throw new NotImplementedException(),
            AddressFamily.Max => throw new NotImplementedException(),
            AddressFamily.Packet => throw new NotImplementedException(),
            AddressFamily.ControllerAreaNetwork => throw new NotImplementedException(),
            _ => "non-IP",
        };

        return reason is not null;
    }

    private static string? CheckIPv4(byte[] b) => b switch
    {
        [0, ..] => "unspecified",                                  // 0.0.0.0/8
        [10, ..] => "private",                                     // 10.0.0.0/8
        [100, >= 64 and <= 127, ..] => "shared (carrier-grade NAT)", // 100.64.0.0/10
        [127, ..] => "loopback",                                   // 127.0.0.0/8
        [169, 254, ..] => "link-local",                            // 169.254.0.0/16
        [172, >= 16 and <= 31, ..] => "private",                   // 172.16.0.0/12
        [192, 0, 0, _] => "reserved",                              // 192.0.0.0/24
        [192, 168, ..] => "private",                               // 192.168.0.0/16
        [198, 18 or 19, ..] => "reserved",                         // 198.18.0.0/15 (benchmarking)
        [>= 224 and <= 239, ..] => "multicast",                    // 224.0.0.0/4
        [>= 240, ..] => "reserved",                                // 240.0.0.0/4 and broadcast
        _ => null,
    };

    private static string? CheckIPv6(IPAddress address)
    {
        if (address.Equals(IPAddress.IPv6None) || address.Equals(IPAddress.IPv6Any))
        {
            return "unspecified";
        }
        if (IPAddress.IsLoopback(address))
        {
            return "loopback";
        }
        if (address.IsIPv6Multicast)
        {
            return "multicast";
        }
        if (address.IsIPv6LinkLocal)
        {
            return "link-local";
        }
        if (address.IsIPv6SiteLocal)
        {
            return "site-local";
        }
        if (address.IsIPv6UniqueLocal)
        {
            return "private (unique local)";
        }

        byte[] b = address.GetAddressBytes();

        // IPv4-compatible (::a.b.c.d, deprecated) and NAT64 (64:ff9b::/96) embed an IPv4 address.
        bool ipv4Compatible = b.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0;
        bool nat64 = b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b.AsSpan(4, 8).IndexOfAnyExcept((byte)0) < 0;
        if (ipv4Compatible || nat64)
        {
            return CheckIPv4(b[12..]) ?? (ipv4Compatible ? "IPv4-compatible" : null);
        }

        return null;
    }
}
