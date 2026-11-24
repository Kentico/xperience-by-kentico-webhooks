using System.Net;
using System.Net.Sockets;

using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Security;

public class WebhookTargetUrlValidatorTests
{
    [TestCase("127.0.0.1")]
    [TestCase("127.10.20.30")]
    [TestCase("10.0.0.1")]
    [TestCase("172.16.0.1")]
    [TestCase("172.31.255.255")]
    [TestCase("192.168.1.1")]
    [TestCase("169.254.169.254")]
    [TestCase("0.0.0.0")]
    [TestCase("100.64.0.1")]
    [TestCase("224.0.0.1")]
    [TestCase("239.255.255.250")]
    [TestCase("255.255.255.255")]
    [TestCase("198.18.0.1")]
    [TestCase("::1")]
    [TestCase("::")]
    [TestCase("fe80::1")]
    [TestCase("fc00::1")]
    [TestCase("fd12:3456:789a::1")]
    [TestCase("ff02::1")]
    [TestCase("fec0::1")]
    [TestCase("::ffff:127.0.0.1")]
    [TestCase("::ffff:10.1.2.3")]
    [TestCase("::ffff:169.254.169.254")]
    [TestCase("::127.0.0.1")]
    [TestCase("64:ff9b::a00:1")]
    public void IsBlocked_Blocks_Non_Public_Addresses(string address)
    {
        Assert.That(WebhookTargetUrlValidator.IsBlocked(IPAddress.Parse(address), out string? reason), Is.True);
        Assert.That(reason, Is.Not.Null);
    }

    [TestCase("8.8.8.8")]
    [TestCase("172.15.255.255")]
    [TestCase("172.32.0.1")]
    [TestCase("100.63.255.255")]
    [TestCase("192.169.0.1")]
    [TestCase("2606:4700:4700::1111")]
    [TestCase("::ffff:8.8.8.8")]
    [TestCase("64:ff9b::808:808")]
    public void IsBlocked_Allows_Public_Addresses(string address) => Assert.That(WebhookTargetUrlValidator.IsBlocked(IPAddress.Parse(address), out _), Is.False);

    [Test]
    public async Task Https_Public_Host_Is_Valid_And_Returns_Addresses()
    {
        var validator = Create(new KenticoLabsWebhooksOptions(), ("hooks.example.com", "93.184.216.34"));

        var result = await validator.ValidateAsync("https://hooks.example.com/in");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True, result.Error);
            Assert.That(result.Addresses, Is.EqualTo(new[] { IPAddress.Parse("93.184.216.34") }));
        });
    }

    [TestCase("http://hooks.example.com/in")]
    [TestCase("ftp://hooks.example.com/in")]
    [TestCase("/relative/path")]
    [TestCase("")]
    [TestCase(null)]
    [TestCase("https://user:pass@hooks.example.com/in")]
    public async Task Invalid_Url_Or_Scheme_Is_Rejected(string? url)
    {
        var validator = Create(new KenticoLabsWebhooksOptions(), ("hooks.example.com", "93.184.216.34"));

        var result = await validator.ValidateAsync(url);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Error, Is.Not.Empty);
        });
    }

    [Test]
    public async Task Host_Resolving_To_Private_Address_Is_Rejected()
    {
        var validator = Create(new KenticoLabsWebhooksOptions(), ("internal.example.com", "93.184.216.34", "10.0.0.5"));

        var result = await validator.ValidateAsync("https://internal.example.com/in");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Error, Does.Contain("10.0.0.5"));
        });
    }

    [TestCase("https://127.0.0.1/in")]
    [TestCase("https://[::1]/in")]
    [TestCase("https://[::ffff:192.168.0.1]/in")]
    [TestCase("https://localhost/in")]
    public async Task Ip_Literals_And_Localhost_Are_Rejected(string url)
    {
        var validator = Create(new KenticoLabsWebhooksOptions(), ("localhost", "127.0.0.1"));

        var result = await validator.ValidateAsync(url);

        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public async Task Unresolvable_Host_Is_Rejected()
    {
        var validator = Create(new KenticoLabsWebhooksOptions());

        var result = await validator.ValidateAsync("https://missing.example.com/in");

        Assert.That(result.IsValid, Is.False);
    }

    [TestCase("http://localhost:5000/in")]
    [TestCase("http://127.0.0.1/in")]
    [TestCase("https://192.168.1.10/in")]
    public async Task AllowInsecureTargets_Allows_Http_And_Private(string url)
    {
        var validator = Create(new KenticoLabsWebhooksOptions { AllowInsecureTargets = true });

        var result = await validator.ValidateAsync(url);

        Assert.That(result.IsValid, Is.True, result.Error);
    }

    [TestCase("https://hooks.example.com/in", true)]
    [TestCase("https://a.partner.com/in", true)]
    [TestCase("https://partner.com/in", false)]
    [TestCase("https://evil.com/in", false)]
    [TestCase("https://hooks.example.com.evil.com/in", false)]
    public async Task Allowlist_Is_Applied(string url, bool expected)
    {
        var options = new KenticoLabsWebhooksOptions { AllowedTargetHosts = ["hooks.example.com", "*.partner.com"] };
        var validator = Create(options, ("hooks.example.com", "93.184.216.34"), ("a.partner.com", "93.184.216.35"), ("partner.com", "93.184.216.36"), ("evil.com", "93.184.216.37"), ("hooks.example.com.evil.com", "93.184.216.38"));

        var result = await validator.ValidateAsync(url);

        Assert.That(result.IsValid, Is.EqualTo(expected), result.Error);
    }

    [Test]
    public async Task Allowlist_Applies_Even_With_Insecure_Targets()
    {
        var options = new KenticoLabsWebhooksOptions { AllowInsecureTargets = true, AllowedTargetHosts = ["receiver"] };
        var validator = Create(options);

        var allowed = await validator.ValidateAsync("http://receiver:8080/in");
        var other = await validator.ValidateAsync("http://other:8080/in");

        Assert.Multiple(() =>
        {
            Assert.That(allowed.IsValid, Is.True);
            Assert.That(other.IsValid, Is.False);
        });
    }

    private static WebhookTargetUrlValidator Create(KenticoLabsWebhooksOptions options, params (string Host, string Address)[] entries) =>
        new(new StaticOptionsMonitor(options), new FakeResolver(entries));

    private static WebhookTargetUrlValidator Create(KenticoLabsWebhooksOptions options, (string Host, string A1, string A2) entry) =>
        new(new StaticOptionsMonitor(options), new FakeResolver([(entry.Host, entry.A1), (entry.Host, entry.A2)]));

    private sealed class FakeResolver((string Host, string Address)[] entries) : IWebhookHostResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
        {
            var addresses = entries.Where(e => string.Equals(e.Host, host, StringComparison.OrdinalIgnoreCase)).Select(e => IPAddress.Parse(e.Address)).ToArray();

            return addresses.Length == 0
                ? Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound))
                : Task.FromResult(addresses);
        }
    }

    private sealed class StaticOptionsMonitor(KenticoLabsWebhooksOptions value) : IOptionsMonitor<KenticoLabsWebhooksOptions>
    {
        public KenticoLabsWebhooksOptions CurrentValue => value;

        public KenticoLabsWebhooksOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<KenticoLabsWebhooksOptions, string?> listener) => null;
    }
}
