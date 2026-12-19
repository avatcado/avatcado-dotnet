using System.Text.Json;
using System.Text.Json.Serialization;

namespace Avatcado;

/// <summary>Source metadata and signed job identity in a completed validation.</summary>
public sealed class ValidationEventMetadata : ValidationSource
{
    /// <summary>Signed background job ID, independent of delivery attempts.</summary>
    public required string RequestId { get; init; }
}

/// <summary>Input of a job that failed before producing a registration answer.</summary>
public sealed class FailedValidation : AvatcadoModel
{
    /// <summary>Submitted VAT or GST number.</summary>
    public required string VatNumber { get; init; }

    /// <summary>Requester identifier, if supplied.</summary>
    public string? RequesterVatNumber { get; init; }
}

/// <summary>Completed items for a previously accepted batch.</summary>
public sealed class CompletedBatch : BatchResult
{
    /// <summary>Signed background batch identity.</summary>
    public required string BatchId { get; init; }
}

/// <summary>Body of a receiver connectivity check.</summary>
public sealed class TestMessage : AvatcadoModel
{
    /// <summary>Confirmation message sent by the endpoint test.</summary>
    public required string Message { get; init; }
}

/// <summary>Authenticated event data. Verify once before routing by concrete event type.</summary>
public abstract class WebhookEvent : AvatcadoModel
{
    internal WebhookEvent(JsonElement raw, string? deliveryId)
    {
        Raw = raw;
        DeliveryId = deliveryId;
        Event = Wire.Read<string>(raw, "event");
        CreatedAt = Wire.Read<DateTimeOffset>(raw, "created_at");
    }

    /// <summary>Event name from the signed body.</summary>
    public string Event { get; }

    /// <summary>Signed creation instant. Replay attempts can be much later.</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>Unsigned delivery header for diagnostics. Deduplicate using signed job or batch IDs.</summary>
    public string? DeliveryId { get; }

    /// <summary>Complete authenticated JSON, including unknown fields. Contains sensitive data.</summary>
    [JsonIgnore]
    public JsonElement Raw { get; }
}

/// <summary>Completed job, including negative registration answers.</summary>
public sealed class ValidationCompletedEvent : WebhookEvent
{
    internal ValidationCompletedEvent(JsonElement raw, string? id) : base(raw, id)
    {
        Data = Wire.Read<VatValidation>(raw, "data");
        Meta = Wire.Read<ValidationEventMetadata>(raw, "meta");
    }

    /// <summary>Registration result.</summary>
    public VatValidation Data { get; }

    /// <summary>Signed job ID and provider freshness.</summary>
    public ValidationEventMetadata Meta { get; }
}

/// <summary>Background job that could not be completed.</summary>
public sealed class ValidationFailedEvent : WebhookEvent
{
    internal ValidationFailedEvent(JsonElement raw, string? id) : base(raw, id)
    {
        Data = Wire.Read<FailedValidation>(raw, "data");
        Meta = Wire.Read<WebhookMetadata>(raw, "meta");
        Error = Wire.Read<ItemError>(raw, "error");
    }

    /// <summary>Input that could not be verified.</summary>
    public FailedValidation Data { get; }

    /// <summary>Signed job ID.</summary>
    public WebhookMetadata Meta { get; }

    /// <summary>Provider failure. Never interpret this as an unregistered identifier.</summary>
    public ItemError Error { get; }
}

/// <summary>Results for the accepted portion of a background batch.</summary>
public sealed class BatchCompletedEvent : WebhookEvent
{
    internal BatchCompletedEvent(JsonElement raw, string? id) : base(raw, id) =>
        Data = Wire.Read<CompletedBatch>(raw, "data");

    /// <summary>Signed batch ID, results and counts.</summary>
    public CompletedBatch Data { get; }
}

/// <summary>Authenticated test sent to check a receiver.</summary>
public sealed class WebhookTestEvent : WebhookEvent
{
    internal WebhookTestEvent(JsonElement raw, string? id) : base(raw, id) =>
        Data = Wire.Read<TestMessage>(raw, "data");

    /// <summary>Connectivity message.</summary>
    public TestMessage Data { get; }
}

/// <summary>Authenticated but unrecognized event. Ignore it unless your application understands its schema.</summary>
public sealed class UnknownWebhookEvent : WebhookEvent
{
    internal UnknownWebhookEvent(JsonElement raw, string? id) : base(raw, id) { }
}
