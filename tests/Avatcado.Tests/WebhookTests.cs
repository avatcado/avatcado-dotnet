using System.Security.Cryptography;
using System.Text;

namespace Avatcado.Tests;

public sealed class WebhookTests
{
    private const string Secret = "synthetic-webhook-key";
    private const string Timestamp = "1768478400";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1768478400);
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""
        { "event": "test", "data": {"message":"Héllo"}, "created_at":"2026-01-15T12:00:00Z" }
        """);

    private static Dictionary<string, string> Sign(byte[] bytes)
    {
        byte[] signed = [.. Encoding.UTF8.GetBytes(Timestamp + "."), .. bytes];
        var digest = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), signed);
        return new()
        {
            ["X-Avatcado-Timestamp"] = Timestamp,
            ["X-Avatcado-Signature"] = "sha256=" + Convert.ToHexStringLower(digest),
            ["X-Avatcado-Delivery-Id"] = "delivery"
        };
    }

    [Fact]
    public void OriginalBytesAreRequired()
    {
        var headers = Sign(Body);
        var test = Assert.IsType<WebhookTestEvent>(WebhookVerifier.Verify(Body, headers, Secret, now: Now));
        Assert.Equal("Héllo", test.Data.Message);
        Assert.Equal("delivery", test.DeliveryId);
        var error = Assert.Throws<WebhookVerificationException>(() =>
            WebhookVerifier.Verify([.. Body, 32], headers, Secret, now: Now));
        Assert.DoesNotContain(Secret, error.ToString());
        Assert.DoesNotContain("Héllo", error.ToString());
    }

    [Theory]
    [InlineData(301)]
    [InlineData(-301)]
    public void RejectsExpiredOrFutureCallbacks(int seconds)
    {
        var error = Assert.Throws<WebhookVerificationException>(() =>
            WebhookVerifier.Verify(Body, Sign(Body), Secret, now: Now.AddSeconds(seconds)));
        Assert.Equal("expired_webhook", error.Code);
    }

    [Theory]
    [InlineData("x-avatcado-timestamp", "1768478400")]
    [InlineData("X-Avatcado-Event", "validation.completed")]
    [InlineData("X-Vatly-Event", "validation.completed")]
    [InlineData("X-Vatly-Timestamp", "1768478401")]
    [InlineData("X-Vatly-Signature", "sha256=invalid")]
    [InlineData("x-avatcado-signature", "wrong")]
    [InlineData("X-Avatcado-Signature", "sha256=a,sha256=b")]
    public void RejectsAmbiguousHeaders(string key, string value)
    {
        var headers = Sign(Body);
        headers[key] = value;
        Assert.Throws<WebhookVerificationException>(() =>
            WebhookVerifier.Verify(Body, headers, Secret, now: Now));
    }

    [Fact]
    public void LegacyPrefixStillRequiresACompletePair()
    {
        var legacy = Sign(Body).ToDictionary(p => p.Key.Replace("Avatcado", "Vatly"), p => p.Value);
        Assert.IsType<WebhookTestEvent>(WebhookVerifier.Verify(Body, legacy, Secret, now: Now));
        legacy["X-Avatcado-Timestamp"] = Timestamp;
        Assert.Throws<WebhookVerificationException>(() =>
            WebhookVerifier.Verify(Body, legacy, Secret, now: Now));
    }

    [Fact]
    public void UnrecognizedEventsCanBeIgnoredOnlyAfterVerification()
    {
        var bytes = Encoding.UTF8.GetBytes("""
            {"event":"future.event","created_at":"2026-01-15T12:00:00Z","data":{"extra":1}}
            """);
        var unknown = Assert.IsType<UnknownWebhookEvent>(WebhookVerifier.Verify(bytes, Sign(bytes), Secret, now: Now));
        Assert.Equal("future.event", unknown.Event);
        Assert.Equal(1, unknown.Raw.GetProperty("data").GetProperty("extra").GetInt32());
    }

    [Theory]
    [InlineData("""{"event":"validation.completed","created_at":"2026-01-15T12:00:00Z","data":{"valid":true,"vat_number":"DE111111111","country_code":"DE","requested_at":"2026-01-15T12:00:00Z"},"meta":{"request_id":" "}}""")]
    [InlineData("""{"event":"validation.completed","created_at":"2026-01-15T12:00:00Z","data":{"valid":true,"vat_number":"DE111111111","country_code":"DE","requested_at":"2026-01-15T12:00:00Z"},"meta":{"request_id":"job"},"error":{"code":"unavailable"}}""")]
    [InlineData("""{"event":"validation.failed","created_at":"2026-01-15T12:00:00Z","data":{"vat_number":"DE111111111"},"error":{"code":"error","message":"bad"},"meta":{"request_id":""}}""")]
    [InlineData("""{"event":"batch.completed","created_at":"2026-01-15T12:00:00Z","data":{"batch_id":"","results":[],"summary":{"total":0,"succeeded":0,"failed":0}}}""")]
    [InlineData("invalid bytes")]
    [InlineData("{}")]
    [InlineData("{\"event\":\"test\",\"created_at\":\"2026-01-15T12:00:00Z\",\"data\":{}}")]
    [InlineData("{\"event\":\"test\",\"event\":\"other\",\"created_at\":\"2026-01-15T12:00:00Z\"}")]
    public void AuthenticatedButMalformedPayloadsFailClosed(string raw)
    {
        var bytes = Encoding.UTF8.GetBytes(raw);
        var error = Assert.Throws<WebhookVerificationException>(() =>
            WebhookVerifier.Verify(bytes, Sign(bytes), Secret, now: Now));
        Assert.Equal("invalid_webhook_payload", error.Code);
    }
}
