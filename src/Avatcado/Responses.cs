using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Avatcado;

/// <summary>Base for response models. Diagnostic text omits all customer fields.</summary>
public abstract class AvatcadoModel
{
    /// <summary>Keep sensitive field values out of ordinary formatted logs.</summary>
    public sealed override string ToString() => $"{GetType().Name} [redacted]";
}

/// <summary>Response metadata available independently of a specific resource type.</summary>
public abstract class ApiResponse : AvatcadoModel
{
    internal ApiResponse(HttpStatusCode status, JsonElement raw, RateLimitInfo rateLimit)
    {
        StatusCode = status;
        Raw = raw;
        RateLimit = rateLimit;
    }

    /// <summary>HTTP status code, including 202 for accepted work.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>Complete original response with unknown fields. Treat its contents as sensitive.</summary>
    [JsonIgnore]
    public JsonElement Raw { get; }

    /// <summary>Account and burst limits parsed from response headers.</summary>
    public RateLimitInfo RateLimit { get; }
}

/// <summary>Typed API response, with operation-specific data and metadata.</summary>
public sealed class ApiResponse<TData, TMeta> : ApiResponse
{
    internal ApiResponse(TData data, TMeta meta, HttpStatusCode status, JsonElement raw, RateLimitInfo rateLimit)
        : base(status, raw, rateLimit) => (Data, Meta) = (data, meta);

    /// <summary>Resource-specific payload.</summary>
    public TData Data { get; }

    /// <summary>Metadata for this operation. Use its request ID when contacting support.</summary>
    public TMeta Meta { get; }
}

/// <summary>Tracing metadata shared by API responses.</summary>
public class RequestMetadata : AvatcadoModel
{
    /// <summary>Identifier returned by the API for support and tracing.</summary>
    public required string RequestId { get; init; }
}

/// <summary>Source and freshness of one validation.</summary>
public class ValidationSource : AvatcadoModel
{
    /// <summary>Registry or national provider that supplied the result.</summary>
    public string? Source { get; init; }

    /// <summary>Provider state such as live, cached, fallback or unavailable.</summary>
    public string? SourceStatus { get; init; }

    /// <summary>Whether a stored answer was returned.</summary>
    public bool? Cached { get; init; }

    /// <summary>Whether the answer is older than normal freshness limits.</summary>
    public bool? Stale { get; init; }

    /// <summary>When the answer was cached, if known.</summary>
    public DateTimeOffset? CachedAt { get; init; }
}

/// <summary>VAT or GST request metadata.</summary>
public sealed class VatMetadata : ValidationSource
{
    /// <summary>Identifier returned by the API for support and tracing.</summary>
    public required string RequestId { get; init; }

    /// <summary>The value test identifies a simulated response.</summary>
    public string? Mode { get; init; }

    /// <summary>Server processing time in milliseconds, if supplied.</summary>
    public int? RequestDurationMs { get; init; }
}

/// <summary>Customs registration request metadata.</summary>
public sealed class EoriMetadata : ValidationSource
{
    /// <summary>Identifier returned by the API for support and tracing.</summary>
    public required string RequestId { get; init; }

    /// <summary>The value test identifies a simulated response.</summary>
    public string? Mode { get; init; }

    /// <summary>Server processing time in milliseconds, if supplied.</summary>
    public int? RequestDurationMs { get; init; }
}

/// <summary>Metadata for a synchronous batch operation.</summary>
public sealed class BatchMetadata : RequestMetadata
{
    /// <summary>The value test identifies a simulated response.</summary>
    public string? Mode { get; init; }

    /// <summary>Server processing time in milliseconds, if supplied.</summary>
    public int? RequestDurationMs { get; init; }
}

/// <summary>Submission metadata. Job identifiers are returned in the data object.</summary>
public sealed class AsyncMetadata : RequestMetadata
{
    /// <summary>The value test identifies a simulated response.</summary>
    public string? Mode { get; init; }

    /// <summary>Server processing time in milliseconds, if supplied.</summary>
    public int? RequestDurationMs { get; init; }
}

/// <summary>Metadata for tax rate lookup operations.</summary>
public sealed class RatesMetadata : RequestMetadata
{
    /// <summary>Number of countries returned when listing all rates.</summary>
    public int? Count { get; init; }

}

/// <summary>Metadata for webhook administration operations.</summary>
public sealed class WebhookMetadata : RequestMetadata
{

}

/// <summary>Optional details made public by the registry.</summary>
public sealed class Company : AvatcadoModel
{
    /// <summary>Registered name when disclosed.</summary>
    public string? Name { get; init; }

    /// <summary>Freeform address when disclosed.</summary>
    public string? Address { get; init; }
}

/// <summary>One completed VAT or GST lookup.</summary>
public sealed class VatValidation : AvatcadoModel
{
    /// <summary>Registration answer. A completed negative is a normal response.</summary>
    public required bool Valid { get; init; }

    /// <summary>Normalized identifier returned by the provider.</summary>
    public required string VatNumber { get; init; }

    /// <summary>Country code assigned to the identifier.</summary>
    public required string CountryCode { get; init; }

    /// <summary>Public details, which may be absent on a valid registration.</summary>
    public Company? Company { get; init; }

    /// <summary>Original validation time at the provider.</summary>
    public required DateTimeOffset RequestedAt { get; init; }

    /// <summary>VIES consultation reference only when explicitly returned.</summary>
    public string? ConsultationNumber { get; init; }
}

/// <summary>One completed EORI lookup.</summary>
public sealed class EoriValidation : AvatcadoModel
{
    /// <summary>Registration answer. A completed negative is a normal response.</summary>
    public required bool Valid { get; init; }

    /// <summary>Normalized identifier returned by the provider.</summary>
    public required string EoriNumber { get; init; }

    /// <summary>Country code assigned to the identifier.</summary>
    public required string CountryCode { get; init; }

    /// <summary>Public details, which may be absent on a valid registration.</summary>
    public Company? Company { get; init; }

    /// <summary>Original validation time at the provider.</summary>
    public required DateTimeOffset RequestedAt { get; init; }
}

/// <summary>A reduced or special VAT rate.</summary>
public sealed class AdditionalRate : AvatcadoModel
{
    /// <summary>Percentage applied to this category.</summary>
    public required decimal Rate { get; init; }

    /// <summary>Category name supplied by the rates service.</summary>
    public required string Type { get; init; }
}

/// <summary>A country's tax rates, expressed as percentages.</summary>
public sealed class VatRate : AvatcadoModel
{
    /// <summary>Country code.</summary>
    public required string CountryCode { get; init; }

    /// <summary>Display name of the country.</summary>
    public required string CountryName { get; init; }

    /// <summary>Currency code.</summary>
    public required string Currency { get; init; }

    /// <summary>Standard percentage.</summary>
    public required decimal StandardRate { get; init; }

    /// <summary>Reduced and other special rates.</summary>
    public required IReadOnlyList<AdditionalRate> OtherRates { get; init; }

    /// <summary>When this rate record was updated.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}
