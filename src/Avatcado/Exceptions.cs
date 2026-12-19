using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Avatcado;

/// <summary>Base failure type with safe diagnostic text and explicit structured details.</summary>
public class AvatcadoException : Exception
{
    /// <summary>Machine-readable API code, or a stable client failure code.</summary>
    public string Code { get; }

    /// <summary>HTTP status, if a response was received.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>Returned tracing ID or the supplied request ID. Keep identifiers out of public logs.</summary>
    public string? RequestId { get; }

    /// <summary>Rate limit and retry information available for this response.</summary>
    public RateLimitInfo RateLimit { get; }

    /// <summary>Official error reference, if provided by the API.</summary>
    public Uri? DocsUrl { get; }

    /// <summary>Associated VAT number when supplied in the error. Sensitive.</summary>
    [JsonIgnore]
    public string? VatNumber { get; }

    /// <summary>Associated requester when supplied in the error. Sensitive.</summary>
    [JsonIgnore]
    public string? RequesterVatNumber { get; }

    /// <summary>Associated customs number when supplied in the error. Sensitive.</summary>
    [JsonIgnore]
    public string? EoriNumber { get; }

    internal AvatcadoException(string message, Failure details) : base(message)
    {
        Code = details.Code;
        StatusCode = details.Status;
        RequestId = details.RequestId;
        RateLimit = details.Limits;
        var docs = $"https://docs.avatcado.com/errors/{Code}";
        if (details.Text("docs_url") == docs) DocsUrl = new(docs);
        VatNumber = details.Text("vat_number");
        RequesterVatNumber = details.Text("requester_vat_number");
        EoriNumber = details.Text("eori_number");
    }

    internal static AvatcadoException Create(Failure details) => (int?)details.Status switch
    {
        401 => new AvatcadoAuthenticationException(details),
        403 => new AvatcadoForbiddenException(details),
        404 => new AvatcadoNotFoundException(details),
        400 or 422 => new AvatcadoValidationException(details),
        429 => new AvatcadoRateLimitException(details),
        >= 500 => new AvatcadoUpstreamException(details),
        _ => new AvatcadoException("The API request failed.", details)
    };
}

internal readonly struct Failure(string code, string? requestId, HttpStatusCode? status = null,
    RateLimitInfo? limits = null, JsonElement error = default)
{
    internal string Code { get; } = code;
    internal HttpStatusCode? Status { get; } = status;
    internal string? RequestId { get; } = requestId;
    internal RateLimitInfo Limits { get; } = limits ?? new();

    internal string? Text(string name) => Wire.Text(error, name);
    internal int? Limit => error.ValueKind == JsonValueKind.Object && error.TryGetProperty("limit", out var value)
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) && n >= 0 ? n : null;
}

/// <summary>The credentials were rejected.</summary>
public sealed class AvatcadoAuthenticationException : AvatcadoException
{
    internal AvatcadoAuthenticationException(Failure details)
        : base("Authentication failed. Check your API key.", details) { }
}

/// <summary>The operation is unavailable on the account or key.</summary>
public sealed class AvatcadoForbiddenException : AvatcadoException
{
    internal AvatcadoForbiddenException(Failure details)
        : base("The account or credential cannot perform this operation.", details) { }
}

/// <summary>A country, webhook or delivery was not found.</summary>
public sealed class AvatcadoNotFoundException : AvatcadoException
{
    internal AvatcadoNotFoundException(Failure details)
        : base("The requested resource was not found.", details) { }
}

/// <summary>The request was malformed or could not be accepted.</summary>
public sealed class AvatcadoValidationException : AvatcadoException
{
    internal AvatcadoValidationException(Failure details)
        : base("Check the submitted parameters.", details) { }
}

/// <summary>A server or upstream registry was unavailable.</summary>
public sealed class AvatcadoUpstreamException : AvatcadoException
{
    internal AvatcadoUpstreamException(Failure details)
        : base("The provider is temporarily unavailable.", details) { }
}

/// <summary>A subscription quota or burst limit rejected this operation.</summary>
public sealed class AvatcadoRateLimitException : AvatcadoException
{
    internal AvatcadoRateLimitException(Failure details)
        : base("The account or burst request limit was reached.", details)
    {
        if (details.Text("plan") is "free" or "pro" or "business") Plan = details.Text("plan");
        Limit = details.Limit;
        ResetsAt = RateLimitInfo.ParseDate(details.Text("resets_at"));
        var url = details.Text("upgrade_url");
        if (url is "https://www.avatcado.com/dashboard/billing" or "https://avatcado.com/dashboard/billing")
            UpgradeUrl = new(url);
    }

    /// <summary>Subscription name for a monthly quota failure.</summary>
    public string? Plan { get; }

    /// <summary>Monthly request threshold reported in the error body.</summary>
    public int? Limit { get; }

    /// <summary>Next monthly reset if supplied.</summary>
    public DateTimeOffset? ResetsAt { get; }

    /// <summary>Official billing link, only when returned by the API.</summary>
    public Uri? UpgradeUrl { get; }
}

/// <summary>Network failure. The server may have received the operation.</summary>
public sealed class AvatcadoNetworkException : AvatcadoException
{
    internal AvatcadoNetworkException(string? id)
        : base("The network request failed.", new("network_error", id)) { }
}

/// <summary>An attempt or the operation exhausted its time budget. User cancellation is separate.</summary>
public sealed class AvatcadoTimeoutException : AvatcadoException
{
    internal AvatcadoTimeoutException(string? id)
        : base("The operation timed out.", new("timeout", id)) { }
}

/// <summary>The server returned inconsistent, malformed or oversized data.</summary>
public sealed class AvatcadoProtocolException : AvatcadoException
{
    internal AvatcadoProtocolException(string? id, HttpStatusCode? status = null, RateLimitInfo? limits = null)
        : base("The API returned an unexpected response.", new("parse_error", id, status, limits)) { }
}

/// <summary>A callback could not be authenticated, was too old or contained an invalid event.</summary>
public sealed class WebhookVerificationException : AvatcadoException
{
    internal WebhookVerificationException(string code = "invalid_webhook_signature")
        : base("The webhook could not be verified.", new(code, null)) { }
}
