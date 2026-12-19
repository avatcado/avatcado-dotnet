using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Avatcado;

internal static class Wire
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowDuplicateProperties = false
    };

    internal static JsonElement Parse(ReadOnlySpan<byte> body) =>
        JsonSerializer.Deserialize<JsonElement>(body, Options);

    internal static string? Text(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static T Read<T>(JsonElement node, string key)
    {
        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(key, out var part))
            throw new JsonException();
        var result = part.Deserialize<T>(Options) ?? throw new JsonException();
        switch (result)
        {
            case RequestMetadata metadata when SafeId(metadata.RequestId) is null:
            case ValidationEventMetadata validation when SafeId(validation.RequestId) is null:
            case VatMetadata vat when SafeId(vat.RequestId) is null:
            case EoriMetadata eori when SafeId(eori.RequestId) is null:
            case CompletedBatch completed when SafeId(completed.BatchId) is null:
            case AsyncSubmission job when job.Status != "pending" || SafeId(job.RequestId) is null:
                throw new JsonException();
            case BatchResult batch:
                var count = batch.Results.Count(item => item is BatchSuccess);
                if (batch.Results.Count == 0 || batch.Results.Any(item => item is null) ||
                    batch.Summary.Total != batch.Results.Count ||
                    batch.Summary.Succeeded != count || batch.Summary.Failed != batch.Results.Count - count)
                    throw new JsonException();
                break;
            case AsyncBatchSubmission batch:
                if (batch.Rejected.Any(item => item is null) || batch.Accepted < 0 ||
                    batch.Total != (long)batch.Accepted + batch.Rejected.Count ||
                    batch.Total == 0 || (batch.Accepted == 0
                        ? batch.BatchId is not null || batch.Status != "completed"
                        : SafeId(batch.BatchId) is null || batch.Status != "pending"))
                    throw new JsonException();
                break;
            case IReadOnlyList<VatRate> rates when rates.Any(rate => rate is null || rate.OtherRates.Any(x => x is null)):
            case VatRate rate when rate.OtherRates.Any(x => x is null):
            case DeliveryPage page when page.Deliveries.Any(delivery => delivery is null) ||
                                        (page.HasMore && !Guid.TryParseExact(page.NextCursor, "D", out _)):
            case DeliveryDetail detail when detail.RequestPayload.ValueKind != JsonValueKind.Object ||
                                           detail.RequestHeaders.Values.Any(value => value is null):
                throw new JsonException();
        }
        return result;
    }

    internal static ApiResponse<TData, TMeta> Decode<TData, TMeta>(ReadOnlySpan<byte> bytes,
        HttpStatusCode status, RateLimitInfo limits, string? requestId, int? submittedCount)
    {
        try
        {
            var expected = typeof(TMeta) == typeof(AsyncMetadata) ? HttpStatusCode.Accepted : HttpStatusCode.OK;
            if (status != expected) throw new JsonException();
            var root = Parse(bytes);
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _))
                throw new JsonException();
            var data = Read<TData>(root, "data");
            var metadata = Read<TMeta>(root, "meta");
            if ((data is BatchResult batch && batch.Results.Count != submittedCount) ||
                (data is AsyncBatchSubmission submission && submission.Total != submittedCount) ||
                (data is IReadOnlyList<VatRate> rates && metadata is RatesMetadata { Count: int count } &&
                    rates.Count != count))
                throw new JsonException();
            return new(data, metadata, status, root, limits);
        }
        catch (JsonException)
        {
            throw new AvatcadoProtocolException(requestId, status, limits);
        }
    }

    internal static AvatcadoException Error(ReadOnlySpan<byte> bytes, HttpStatusCode status,
        RateLimitInfo limits, string? requestId)
    {
        var error = default(JsonElement);
        var clearRefusal = false;
        try
        {
            // JsonElement decodes strings lazily. Even ignored fields must be valid
            // Unicode before a 429 can authorize another write.
            if (status == HttpStatusCode.TooManyRequests)
            {
                var reader = new Utf8JsonReader(bytes);
                while (reader.Read())
                    if (reader.TokenType is JsonTokenType.PropertyName or JsonTokenType.String)
                        _ = reader.GetString();
            }
            var root = Parse(bytes);
            if (root.ValueKind == JsonValueKind.Object)
            {
                root.TryGetProperty("error", out error);
                if (root.TryGetProperty("meta", out var meta))
                {
                    var returnedId = SafeId(Text(meta, "request_id"));
                    requestId = returnedId ?? requestId;
                    clearRefusal = returnedId is not null && !root.TryGetProperty("data", out _) &&
                        !string.IsNullOrWhiteSpace(Text(error, "message"));
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Gateways can send HTML or an empty body. The HTTP status is still useful.
        }
        var code = Text(error, "code");
        if (code is not { Length: > 0 and <= 81 } || code[0] is < 'a' or > 'z' ||
            code.Any(c => c != '_' && c is < 'a' or > 'z') ||
            code.StartsWith("avat_", StringComparison.Ordinal) ||
            code.StartsWith("vtly_", StringComparison.Ordinal) ||
            code.StartsWith("whsec_", StringComparison.Ordinal))
            code = "api_error";
        // A contradictory response is not proof that a side effect was refused before dispatch.
        if (status == HttpStatusCode.TooManyRequests && code == "burst_limit_exceeded" && !clearRefusal)
            return new AvatcadoProtocolException(requestId, status, limits);
        return AvatcadoException.Create(new(code, requestId, status, limits, error));
    }

    internal static string? SafeId(string? value) =>
        value is { Length: > 0 and <= 128 } && value.All(c => c is >= '!' and <= '~') ? value : null;
}
