using System.Text.Json;
using System.Text.Json.Serialization;

namespace Avatcado;

/// <summary>Webhook endpoint and secret for the current account.</summary>
public sealed class WebhookConfig : AvatcadoModel
{
    /// <summary>Configured receiver URL.</summary>
    public required string Url { get; init; }

    /// <summary>Signing key. Store securely and never log this value.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public required string SigningSecret { get; init; }

    /// <summary>Whether callback delivery is enabled.</summary>
    public required bool Enabled { get; init; }

    /// <summary>Configuration creation time.</summary>
    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Webhook removal confirmation.</summary>
public sealed class WebhookDeletion : AvatcadoModel
{
    /// <summary>Whether the configuration was removed.</summary>
    public required bool Deleted { get; init; }
}

/// <summary>The receiver outcome of a test or replay, independent of the API response status.</summary>
public sealed class WebhookAttempt : AvatcadoModel
{
    /// <summary>Whether the receiver accepted delivery.</summary>
    public required bool Success { get; init; }

    /// <summary>Receiver response code if available.</summary>
    public int? StatusCode { get; init; }

    /// <summary>Time spent delivering in milliseconds.</summary>
    public required int DurationMs { get; init; }
}

/// <summary>One recorded callback attempt.</summary>
public class Delivery : AvatcadoModel
{
    /// <summary>Delivery identifier.</summary>
    public required string Id { get; init; }

    /// <summary>Type of event delivered.</summary>
    public required string EventType { get; init; }

    /// <summary>Destination at the time of delivery.</summary>
    public required string Url { get; init; }

    /// <summary>Whether the receiver accepted delivery.</summary>
    public required bool Success { get; init; }

    /// <summary>HTTP response code when available.</summary>
    public int? ResponseStatus { get; init; }

    /// <summary>Delivery duration when available.</summary>
    public int? DurationMs { get; init; }

    /// <summary>One-based attempt count.</summary>
    public required int AttemptNumber { get; init; }

    /// <summary>When this attempt was recorded.</summary>
    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Stored callback and receiver details. Treat payloads, headers and bodies as sensitive.</summary>
public sealed class DeliveryDetail : Delivery
{
    /// <summary>Original event payload.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public required JsonElement RequestPayload { get; init; }

    /// <summary>Request headers including signatures.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public required IReadOnlyDictionary<string, string> RequestHeaders { get; init; }

    /// <summary>Receiver response body if retained.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public string? ResponseBody { get; init; }
}

/// <summary>One page of webhook delivery attempts.</summary>
public sealed class DeliveryPage : AvatcadoModel
{
    /// <summary>Attempts in server order.</summary>
    public required IReadOnlyList<Delivery> Deliveries { get; init; }

    /// <summary>Whether another page is available.</summary>
    public required bool HasMore { get; init; }

    /// <summary>The last delivery ID when another page is available. Pass it as the next cursor.</summary>
    [JsonIgnore]
    public string? NextCursor => HasMore && Deliveries.Count > 0 ? Deliveries[^1].Id : null;
}
