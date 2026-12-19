using System.Globalization;
using System.Net.Http.Headers;

namespace Avatcado;

/// <summary>Optional quota and burst headers. Missing values are never inferred.</summary>
public sealed class RateLimitInfo : AvatcadoModel
{
    /// <summary>Current subscription limit.</summary>
    public int? Limit { get; }

    /// <summary>Remaining subscription allowance.</summary>
    public int? Remaining { get; }

    /// <summary>Reset instant supplied in X-RateLimit-Reset.</summary>
    public DateTimeOffset? Reset { get; }

    /// <summary>Allowed requests in the short burst interval.</summary>
    public int? BurstLimit { get; }

    /// <summary>Burst allowance remaining.</summary>
    public int? BurstRemaining { get; }

    /// <summary>Requested wait from Retry-After, in seconds or as an HTTP date.</summary>
    public TimeSpan? RetryAfter { get; }

    internal bool InvalidDelay { get; }

    internal RateLimitInfo(HttpResponseHeaders? headers = null)
    {
        if (headers is null) return;
        Limit = Count("X-RateLimit-Limit");
        Remaining = Count("X-RateLimit-Remaining");
        BurstLimit = Count("X-Burst-Limit");
        BurstRemaining = Count("X-Burst-Remaining");
        Reset = ParseDate(SingleHeader(headers, "X-RateLimit-Reset"));
        if (headers.Contains("Retry-After"))
        {
            var wait = SingleHeader(headers, "Retry-After");
            if (int.TryParse(wait, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
                RetryAfter = TimeSpan.FromSeconds(seconds);
            else if (DateTimeOffset.TryParseExact(wait, "r", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var when))
                RetryAfter = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling((when - DateTimeOffset.UtcNow).TotalSeconds)));
            else
                InvalidDelay = true;
        }

        int? Count(string key) =>
            int.TryParse(SingleHeader(headers, key), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    internal static DateTimeOffset? ParseDate(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
            out var parsed) ? parsed : null;

    internal static string? SingleHeader(HttpResponseHeaders headers, string key)
    {
        if (!headers.NonValidated.TryGetValues(key, out var values) || values.Count != 1) return null;
        return values.First();
    }
}
