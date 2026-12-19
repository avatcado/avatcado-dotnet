using System.Text.Json;
using System.Text.Json.Serialization;

namespace Avatcado;

/// <summary>Provider-reported error inside a batch or signed event.</summary>
public sealed class ItemError : AvatcadoModel
{
    /// <summary>Machine-readable error code.</summary>
    public required string Code { get; init; }

    /// <summary>Original message. May contain personal data.</summary>
    public required string Message { get; init; }

    /// <summary>Associated VAT or GST identifier when supplied.</summary>
    public string? VatNumber { get; init; }
}

/// <summary>Identity of an item that could not be checked.</summary>
public sealed class FailedItemMetadata : AvatcadoModel
{
    /// <summary>Submitted VAT or GST identifier.</summary>
    public required string VatNumber { get; init; }
}

/// <summary>Completed lookup, including valid false.</summary>
public sealed class BatchSuccess : BatchItem
{
    /// <summary>Completed registration check.</summary>
    public required VatValidation Data { get; init; }

    /// <summary>Provider and freshness metadata specific to this item.</summary>
    public required ValidationSource Meta { get; init; }
}

/// <summary>A failed item is distinct from a negative registration.</summary>
public sealed class BatchFailure : BatchItem
{
    /// <summary>Reason the check failed.</summary>
    public required ItemError Error { get; init; }

    /// <summary>Input associated with the failed lookup.</summary>
    public required FailedItemMetadata Meta { get; init; }
}

/// <summary>Totals count completed checks independently of registration validity.</summary>
public sealed class BatchSummary : AvatcadoModel
{
    /// <summary>Total number of entries.</summary>
    public required int Total { get; init; }

    /// <summary>Number of completed checks.</summary>
    public required int Succeeded { get; init; }

    /// <summary>Number of failed checks.</summary>
    public required int Failed { get; init; }
}

/// <summary>Ordered batch results. Repeated inputs are retained.</summary>
public class BatchResult : AvatcadoModel
{
    /// <summary>Completed checks and failed entries in request order.</summary>
    public required IReadOnlyList<BatchItem> Results { get; init; }

    /// <summary>Totals for this batch.</summary>
    public required BatchSummary Summary { get; init; }
}

/// <summary>An accepted background validation.</summary>
public sealed class AsyncSubmission : AvatcadoModel
{
    /// <summary>Job identifier also included in the signed callback.</summary>
    public required string RequestId { get; init; }

    /// <summary>Submission state, normally pending.</summary>
    public required string Status { get; init; }

    /// <summary>Submitted VAT or GST identifier.</summary>
    public required string VatNumber { get; init; }
}

/// <summary>A number rejected before any background work was queued.</summary>
public sealed class RejectedItem : AvatcadoModel
{
    /// <summary>Rejected identifier.</summary>
    public required string VatNumber { get; init; }

    /// <summary>Reason for rejection.</summary>
    public required ItemError Error { get; init; }
}

/// <summary>Acceptance and rejection details for a background batch.</summary>
public sealed class AsyncBatchSubmission : AvatcadoModel
{
    /// <summary>Identifier of the queued batch. Null when every item was rejected.</summary>
    public string? BatchId { get; init; }

    /// <summary>Batch state, normally pending or completed.</summary>
    public required string Status { get; init; }

    /// <summary>Submitted item count.</summary>
    public required int Total { get; init; }

    /// <summary>Number of accepted items.</summary>
    public required int Accepted { get; init; }

    /// <summary>Items rejected before dispatch.</summary>
    public required IReadOnlyList<RejectedItem> Rejected { get; init; }
}

/// <summary>One batch result. Match on BatchSuccess or BatchFailure.</summary>
[JsonConverter(typeof(BatchItemConverter))]
public abstract class BatchItem : AvatcadoModel
{
    private protected BatchItem() { }
}

internal sealed class BatchItemConverter : JsonConverter<BatchItem>
{
    public override BatchItem Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var item = JsonElement.ParseValue(ref reader);
        if (item.ValueKind != JsonValueKind.Object ||
            item.TryGetProperty("data", out _) == item.TryGetProperty("error", out _))
            throw new JsonException();
        return item.TryGetProperty("error", out _)
            ? item.Deserialize<BatchFailure>(options) ?? throw new JsonException()
            : item.Deserialize<BatchSuccess>(options) ?? throw new JsonException();
    }

    public override void Write(Utf8JsonWriter writer, BatchItem value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, value.GetType(), options);
}
