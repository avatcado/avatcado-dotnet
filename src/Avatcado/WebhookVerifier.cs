using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Avatcado;

/// <summary>Authenticates signed callbacks using the original request body.</summary>
public static class WebhookVerifier
{
    /// <summary>Check the timestamp, signature, event header and typed payload.</summary>
    /// <param name="body">The exact bytes received. Do not normalize whitespace or reserialize JSON.</param>
    /// <param name="headers">Incoming header pairs, preserving duplicates. Names are case insensitive.</param>
    /// <param name="signingSecret">Private secret from the account webhook configuration.</param>
    /// <param name="tolerance">Permitted clock skew in either direction, five minutes by default.</param>
    /// <param name="now">Verification time override for deterministic offline tests.</param>
    /// <exception cref="WebhookVerificationException">Missing, stale, ambiguous, invalid or malformed callback.</exception>
    public static WebhookEvent Verify(ReadOnlySpan<byte> body, IEnumerable<KeyValuePair<string, string>> headers,
        string signingSecret, TimeSpan? tolerance = null, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentException.ThrowIfNullOrWhiteSpace(signingSecret);
        var skew = tolerance ?? TimeSpan.FromMinutes(5);
        if (skew < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(tolerance));

        var fields = Collect(headers);
        var stamp = fields.GetValueOrDefault("timestamp");
        var signature = fields.GetValueOrDefault("signature");
        if (stamp is not { Length: > 0 and <= 12 } || (stamp.Length > 1 && stamp.StartsWith('0')) ||
            !long.TryParse(stamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            signature is not { Length: 71 } || !signature.StartsWith("sha256=", StringComparison.Ordinal) ||
            signature.Skip(7).Any(c => !char.IsAsciiHexDigitLower(c)))
            throw new WebhookVerificationException();
        if (Math.Abs((now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() - seconds) > skew.TotalSeconds)
            throw new WebhookVerificationException("expired_webhook");

        var key = Encoding.UTF8.GetBytes(signingSecret);
        try
        {
            using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
            mac.AppendData(Encoding.ASCII.GetBytes(stamp + "."));
            mac.AppendData(body);
            if (!CryptographicOperations.FixedTimeEquals(mac.GetHashAndReset(), Convert.FromHexString(signature[7..])))
                throw new WebhookVerificationException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        try
        {
            var raw = Wire.Parse(body);
            var name = Wire.Read<string>(raw, "event");
            if (string.IsNullOrWhiteSpace(name)) throw new JsonException();
            if (name is "validation.completed" or "batch.completed" or "test" && raw.TryGetProperty("error", out _))
                throw new JsonException();
            if (fields.TryGetValue("event", out var label) && label != name)
                throw new WebhookVerificationException();
            var id = fields.GetValueOrDefault("delivery-id");
            return name switch
            {
                "validation.completed" => new ValidationCompletedEvent(raw, id),
                "validation.failed" => new ValidationFailedEvent(raw, id),
                "batch.completed" => new BatchCompletedEvent(raw, id),
                "test" => new WebhookTestEvent(raw, id),
                _ => new UnknownWebhookEvent(raw, id)
            };
        }
        catch (JsonException)
        {
            throw new WebhookVerificationException("invalid_webhook_payload");
        }
    }

    private static Dictionary<string, string> Collect(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var current = new Dictionary<string, string>();
        var legacy = new Dictionary<string, string>();
        foreach (var (key, value) in headers)
        {
            var name = key.ToLowerInvariant();
            var primary = name.StartsWith("x-avatcado-", StringComparison.Ordinal);
            if (!primary && !name.StartsWith("x-vatly-", StringComparison.Ordinal)) continue;
            var field = primary ? name["x-avatcado-".Length..] : name["x-vatly-".Length..];
            if (field is not ("signature" or "timestamp" or "event" or "delivery-id")) continue;
            if (string.IsNullOrEmpty(value) || value.AsSpan().IndexOfAny(',', '\r', '\n') >= 0 ||
                !(primary ? current : legacy).TryAdd(field, value))
                throw new WebhookVerificationException();
        }
        foreach (var (field, value) in current)
            if (legacy.TryGetValue(field, out var alias) && alias != value)
                throw new WebhookVerificationException();
        if (current.Count == 0) return legacy;
        // An event label supplied under either prefix must agree with the signed payload.
        if (legacy.TryGetValue("event", out var label)) current.TryAdd("event", label);
        return current;
    }
}
