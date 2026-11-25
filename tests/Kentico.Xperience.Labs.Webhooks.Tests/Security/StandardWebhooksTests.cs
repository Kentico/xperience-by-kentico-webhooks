using System.Text;

using Kentico.Xperience.Labs.Webhooks.Admin.Security;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Security;

public class StandardWebhooksTests
{
    // Test vector from the Standard Webhooks reference libraries:
    // https://github.com/standard-webhooks/standard-webhooks/blob/main/libraries/python/tests/test_webhooks.py (test_sign_function)
    // https://github.com/standard-webhooks/standard-webhooks/blob/main/libraries/go/webhook_test.go (TestWebhookSign)
    private const string SPEC_SECRET = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    private const string SPEC_MSG_ID = "msg_p5jXN8AQM9LWM0D4loKWxJek";
    private const long SPEC_TIMESTAMP = 1614265330;
    private const string SPEC_PAYLOAD = "{\"test\": 2432232314}";
    private const string SPEC_SIGNATURE = "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=";

    private static readonly DateTimeOffset specTime = DateTimeOffset.FromUnixTimeSeconds(SPEC_TIMESTAMP);
    private static readonly byte[] specBody = Encoding.UTF8.GetBytes(SPEC_PAYLOAD);

    [Test]
    public void Sign_Matches_Spec_Test_Vector()
    {
        string signature = StandardWebhooks.Sign(SPEC_MSG_ID, specTime, specBody, SPEC_SECRET);

        Assert.That(signature, Is.EqualTo(SPEC_SIGNATURE));
    }

    [Test]
    public void Sign_Accepts_Secret_Without_Prefix()
    {
        string signature = StandardWebhooks.Sign(SPEC_MSG_ID, specTime, specBody, SPEC_SECRET["whsec_".Length..]);

        Assert.That(signature, Is.EqualTo(SPEC_SIGNATURE));
    }

    [Test]
    public void Sign_Uses_Instant_Not_Offset()
    {
        var otherOffset = specTime.ToOffset(TimeSpan.FromHours(7));

        Assert.That(StandardWebhooks.Sign(SPEC_MSG_ID, otherOffset, specBody, SPEC_SECRET), Is.EqualTo(SPEC_SIGNATURE));
    }

    [Test]
    public void Sign_With_Two_Secrets_Returns_Two_Space_Separated_Signatures()
    {
        string other = StandardWebhooks.GenerateSecret();

        string header = StandardWebhooks.Sign(SPEC_MSG_ID, specTime, specBody, [SPEC_SECRET, other]);

        string[] parts = header.Split(' ');
        Assert.Multiple(() =>
        {
            Assert.That(parts, Has.Length.EqualTo(2));
            Assert.That(parts[0], Is.EqualTo(SPEC_SIGNATURE));
            Assert.That(parts[1], Does.StartWith("v1,"));
        });
    }

    [Test]
    public void GenerateSecret_Has_Prefix_And_32_Bytes()
    {
        string secret = StandardWebhooks.GenerateSecret();

        Assert.Multiple(() =>
        {
            Assert.That(secret, Does.StartWith("whsec_"));
            Assert.That(StandardWebhooks.DecodeSecret(secret), Has.Length.EqualTo(32));
            Assert.That(StandardWebhooks.GenerateSecret(), Is.Not.EqualTo(secret));
        });
    }

    [TestCase("MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaS")]
    [TestCase("MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSwBr")]
    public void DecodeSecret_Allows_Missing_Padding(string secret) => Assert.That(StandardWebhooks.DecodeSecret(secret), Is.Not.Empty);

    [Test]
    public void Verify_Spec_Vector_Within_Tolerance_Is_Valid()
    {
        var result = Verify(SPEC_SIGNATURE, SPEC_TIMESTAMP.ToString(), now: specTime.AddMinutes(4));

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.Valid));
    }

    [Test]
    public void Verify_Accepts_Any_Matching_Signature_And_Any_Secret()
    {
        string header = $"v1,Ceo5qEr07ixe2NLpvHk3FH9bwy/WavXrAFQ/9tdO6mc= {SPEC_SIGNATURE} v2,ignored";

        var result = StandardWebhooks.Verify(SPEC_MSG_ID, SPEC_TIMESTAMP.ToString(), header, specBody, [StandardWebhooks.GenerateSecret(), SPEC_SECRET], specTime);

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.Valid));
    }

    [Test]
    public void Verify_Wrong_Secret_Is_Invalid()
    {
        var result = StandardWebhooks.Verify(SPEC_MSG_ID, SPEC_TIMESTAMP.ToString(), SPEC_SIGNATURE, specBody, [StandardWebhooks.GenerateSecret()], specTime);

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.InvalidSignature));
    }

    [Test]
    public void Verify_Changed_Body_Is_Invalid()
    {
        var result = StandardWebhooks.Verify(SPEC_MSG_ID, SPEC_TIMESTAMP.ToString(), SPEC_SIGNATURE, Encoding.UTF8.GetBytes("{\"test\": 2432232315}"), [SPEC_SECRET], specTime);

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.InvalidSignature));
    }

    [Test]
    public void Verify_One_Character_Off_Signature_Is_Invalid()
    {
        // From the reference tests: last character changed.
        var result = Verify("v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OA=", SPEC_TIMESTAMP.ToString());

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.InvalidSignature));
    }

    [Test]
    public void Verify_Expired_Timestamp_Is_Too_Old()
    {
        var result = Verify(SPEC_SIGNATURE, SPEC_TIMESTAMP.ToString(), now: specTime.AddMinutes(5).AddSeconds(1));

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.TimestampTooOld));
    }

    [Test]
    public void Verify_Future_Timestamp_Is_Too_New()
    {
        var result = Verify(SPEC_SIGNATURE, SPEC_TIMESTAMP.ToString(), now: specTime.AddMinutes(-5).AddSeconds(-1));

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.TimestampTooNew));
    }

    [Test]
    public void Verify_Custom_Tolerance_Is_Used()
    {
        var result = StandardWebhooks.Verify(SPEC_MSG_ID, SPEC_TIMESTAMP.ToString(), SPEC_SIGNATURE, specBody, [SPEC_SECRET], specTime.AddSeconds(61), TimeSpan.FromMinutes(1));

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.TimestampTooOld));
    }

    [TestCase(null, "1614265330", SPEC_SIGNATURE)]
    [TestCase(SPEC_MSG_ID, null, SPEC_SIGNATURE)]
    [TestCase(SPEC_MSG_ID, "1614265330", null)]
    [TestCase(SPEC_MSG_ID, "1614265330", " ")]
    public void Verify_Missing_Header_Is_Reported(string? id, string? timestamp, string? signature)
    {
        var result = StandardWebhooks.Verify(id, timestamp, signature, specBody, [SPEC_SECRET], specTime);

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.MissingHeaders));
    }

    [TestCase("not-a-number")]
    [TestCase("-1614265330")]
    [TestCase("1614265330.5")]
    public void Verify_Malformed_Timestamp_Is_Invalid(string timestamp)
    {
        var result = Verify(SPEC_SIGNATURE, timestamp);

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.InvalidTimestamp));
    }

    [TestCase("g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=")]
    [TestCase("v1,not-base64!")]
    [TestCase("v1,a,b")]
    [TestCase("v2,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=")]
    [TestCase(",g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=")]
    public void Verify_Malformed_Signature_Is_Invalid(string signature)
    {
        var result = Verify(signature, SPEC_TIMESTAMP.ToString());

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.InvalidSignature));
    }

    [Test]
    public void Verify_Skips_Undecodable_Secrets()
    {
        var result = StandardWebhooks.Verify(SPEC_MSG_ID, SPEC_TIMESTAMP.ToString(), SPEC_SIGNATURE, specBody, ["whsec_!!!", SPEC_SECRET], specTime);

        Assert.That(result, Is.EqualTo(StandardWebhooksVerificationResult.Valid));
    }

    [Test]
    public void Verify_From_Headers_Round_Trips_Sign()
    {
        string secret = StandardWebhooks.GenerateSecret();
        var now = DateTimeOffset.UtcNow;
        byte[] body = Encoding.UTF8.GetBytes("{\"type\":\"ping\"}");
        var headers = new Dictionary<string, string>
        {
            [StandardWebhooks.HEADER_ID] = "msg_1",
            [StandardWebhooks.HEADER_TIMESTAMP] = StandardWebhooks.FormatTimestamp(now),
            [StandardWebhooks.HEADER_SIGNATURE] = StandardWebhooks.Sign("msg_1", now, body, secret),
        };

        Assert.That(StandardWebhooks.Verify(headers, body, [secret], now), Is.EqualTo(StandardWebhooksVerificationResult.Valid));
    }

    private static StandardWebhooksVerificationResult Verify(string signature, string timestamp, DateTimeOffset? now = null) =>
        StandardWebhooks.Verify(SPEC_MSG_ID, timestamp, signature, specBody, [SPEC_SECRET], now ?? specTime);
}
