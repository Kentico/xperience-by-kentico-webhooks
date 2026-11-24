using Kentico.Xperience.Labs.Webhooks.Admin.Security;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Security;

public class ApiKeyHasherTests
{
    [Test]
    public void GenerateKey_Is_Prefixed_Url_Safe_And_Unique()
    {
        string key = ApiKeyHasher.GenerateKey();

        Assert.Multiple(() =>
        {
            Assert.That(key, Does.StartWith("whk_"));
            Assert.That(key, Does.Match("^whk_[A-Za-z0-9_-]{43}$"));
            Assert.That(ApiKeyHasher.GenerateKey(), Is.Not.EqualTo(key));
        });
    }

    [Test]
    public void Hash_Is_Sha256_Hex_With_Prefix() =>
        // SHA-256("abc") from FIPS 180-2.
        Assert.That(ApiKeyHasher.Hash("abc"), Is.EqualTo("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));

    [Test]
    public void Verify_Matches_Only_The_Same_Key()
    {
        string key = ApiKeyHasher.GenerateKey();
        string hash = ApiKeyHasher.Hash(key);

        Assert.Multiple(() =>
        {
            Assert.That(ApiKeyHasher.Verify(key, hash), Is.True);
            Assert.That(ApiKeyHasher.Verify(key + "x", hash), Is.False);
            Assert.That(ApiKeyHasher.Verify(ApiKeyHasher.GenerateKey(), hash), Is.False);
        });
    }

    [TestCase(null, "sha256:00")]
    [TestCase("key", null)]
    [TestCase("key", "")]
    [TestCase("key", "md5:00")]
    [TestCase("key", "sha256:zz")]
    public void Verify_Rejects_Missing_Or_Malformed(string? key, string? hash) => Assert.That(ApiKeyHasher.Verify(key, hash), Is.False);

    [Test]
    public void VerifyAny_Checks_Current_And_Previous()
    {
        string previous = ApiKeyHasher.GenerateKey();
        string current = ApiKeyHasher.GenerateKey();
        string?[] hashes = [ApiKeyHasher.Hash(current), ApiKeyHasher.Hash(previous), null];

        Assert.Multiple(() =>
        {
            Assert.That(ApiKeyHasher.VerifyAny(previous, hashes), Is.True);
            Assert.That(ApiKeyHasher.VerifyAny(current, hashes), Is.True);
            Assert.That(ApiKeyHasher.VerifyAny("other", hashes), Is.False);
        });
    }
}
