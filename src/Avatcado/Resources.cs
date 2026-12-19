using System.Globalization;
using System.Text.Json;

namespace Avatcado;

/// <summary>Omitted flags preserve the server's requester-dependent defaults.</summary>
public sealed class VatValidationOptions : AvatcadoModel
{
    /// <summary>Requester's VAT identifier, when requesting a consultation reference.</summary>
    public string? RequesterVatNumber { get; init; }

    /// <summary>Allow a cached answer. The server normally disables caching with a requester.</summary>
    public bool? Cache { get; init; }

    /// <summary>Allow a national fallback. With a requester this normally defaults to false.</summary>
    public bool? Fallback { get; init; }
}

internal static class Parameters
{
    internal static string Query(string path, params (string Name, string? Value)[] pairs)
    {
        var query = string.Join("&", pairs.Where(p => p.Value is not null)
            .Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value!)));
        return query.Length == 0 ? path : path + "?" + query;
    }

    internal static string? Flag(bool? value) => value switch { true => "true", false => "false", null => null };

    internal static byte[] VatBody(string? number, IReadOnlyCollection<string>? numbers, VatValidationOptions? options) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            VatNumber = number,
            VatNumbers = numbers,
            options?.RequesterVatNumber,
            options?.Cache,
            options?.Fallback
        }, Wire.Options);

    internal static string[] Batch(IReadOnlyCollection<string> numbers, int maximum)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        if (numbers.Count < 1 || numbers.Count > maximum)
            throw new ArgumentOutOfRangeException(nameof(numbers), $"Supply between one and {maximum} identifiers.");
        var copy = numbers.ToArray();
        if (copy.Length < 1 || copy.Length > maximum || copy.Any(value => value is null))
            throw new ArgumentException("Supply a bounded list of strings.", nameof(numbers));
        return copy;
    }
}

/// <summary>VAT and GST validation operations.</summary>
public sealed class VatResource
{
    private readonly AvatcadoClient _client;
    internal VatResource(AvatcadoClient client) => _client = client;

    /// <summary>Look up one VAT or GST identifier. A negative registration returns a normal response.</summary>
    /// <param name="vatNumber">Identifier with country prefix.</param>
    /// <param name="options">Optional requester, cache and fallback overrides.</param>
    /// <param name="requestId">Non-sensitive tracing ID, independent of job IDs.</param>
    /// <param name="cancellationToken">Cancel network work and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<VatValidation, VatMetadata>> ValidateAsync(string vatNumber,
        VatValidationOptions? options = null, string? requestId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vatNumber);
        var path = Parameters.Query("validate",
            ("vat_number", vatNumber), ("requester_vat_number", options?.RequesterVatNumber),
            ("cache", Parameters.Flag(options?.Cache)), ("fallback", Parameters.Flag(options?.Fallback)));
        return _client.SendAsync<VatValidation, VatMetadata>(HttpMethod.Get, path, null, requestId, cancellationToken);
    }

    /// <summary>Check 1 to 50 identifiers in one request. Inspect every result for failures.</summary>
    /// <param name="vatNumbers">Input identifiers with country prefixes. Repeated inputs are retained.</param>
    /// <param name="options">Optional requester identifier and cache or fallback overrides.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<BatchResult, BatchMetadata>> ValidateBatchAsync(IReadOnlyCollection<string> vatNumbers,
        VatValidationOptions? options = null, string? requestId = null, CancellationToken cancellationToken = default)
    {
        var numbers = Parameters.Batch(vatNumbers, 50);
        return _client.SendAsync<BatchResult, BatchMetadata>(HttpMethod.Post, "validate/batch",
            Parameters.VatBody(null, numbers, options), requestId, cancellationToken, numbers.Length);
    }
}

/// <summary>EORI customs registration operations.</summary>
public sealed class EoriResource
{
    private readonly AvatcadoClient _client;
    internal EoriResource(AvatcadoClient client) => _client = client;

    /// <summary>Look up a customs number. Omit cache to preserve the server default.</summary>
    /// <param name="eoriNumber">Customs identifier including its country prefix.</param>
    /// <param name="cache">Whether to allow a cached answer. Omit to use the API default.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<EoriValidation, EoriMetadata>> ValidateAsync(string eoriNumber, bool? cache = null,
        string? requestId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eoriNumber);
        var path = Parameters.Query("eori/validate", ("eori_number", eoriNumber), ("cache", Parameters.Flag(cache)));
        return _client.SendAsync<EoriValidation, EoriMetadata>(HttpMethod.Get, path, null, requestId, cancellationToken);
    }
}

/// <summary>VAT rate lookup operations.</summary>
public sealed class RatesResource
{
    private readonly AvatcadoClient _client;
    internal RatesResource(AvatcadoClient client) => _client = client;

    /// <summary>List rates for supported countries.</summary>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<IReadOnlyList<VatRate>, RatesMetadata>> ListAsync(
        string? requestId = null, CancellationToken cancellationToken = default) =>
        _client.SendAsync<IReadOnlyList<VatRate>, RatesMetadata>(HttpMethod.Get, "rates", null, requestId, cancellationToken);

    /// <summary>Retrieve tax rates for a two-letter country code.</summary>
    /// <param name="countryCode">Two-letter country code such as NL.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<VatRate, RatesMetadata>> GetAsync(string countryCode,
        string? requestId = null, CancellationToken cancellationToken = default)
    {
        if (countryCode is not { Length: 2 } || !countryCode.All(char.IsAsciiLetter))
            throw new ArgumentException("Supply a two-letter country code.", nameof(countryCode));
        return _client.SendAsync<VatRate, RatesMetadata>(HttpMethod.Get,
            "rates/" + countryCode.ToUpperInvariant(), null, requestId, cancellationToken);
    }
}

/// <summary>Background submissions require an eligible live account with an enabled receiver.</summary>
public sealed class AsyncVatResource
{
    private readonly AvatcadoClient _client;
    internal AsyncVatResource(AvatcadoClient client) => _client = client;

    /// <summary>Queue one identifier. The returned job ID matches the signed result event.</summary>
    /// <param name="vatNumber">VAT or GST identifier including its country prefix.</param>
    /// <param name="options">Optional requester identifier and cache or fallback overrides.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<AsyncSubmission, AsyncMetadata>> SubmitAsync(string vatNumber,
        VatValidationOptions? options = null, string? requestId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vatNumber);
        return _client.SendAsync<AsyncSubmission, AsyncMetadata>(HttpMethod.Post, "validate/async",
            Parameters.VatBody(vatNumber, null, options), requestId, cancellationToken);
    }

    /// <summary>Submit 1 to 1,000 identifiers. If none were accepted, no callback is due.</summary>
    /// <param name="vatNumbers">Input identifiers with country prefixes. Repeated inputs are retained.</param>
    /// <param name="options">Optional requester identifier and cache or fallback overrides.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<AsyncBatchSubmission, AsyncMetadata>> SubmitBatchAsync(IReadOnlyCollection<string> vatNumbers,
        VatValidationOptions? options = null, string? requestId = null, CancellationToken cancellationToken = default)
    {
        var numbers = Parameters.Batch(vatNumbers, 1000);
        return _client.SendAsync<AsyncBatchSubmission, AsyncMetadata>(HttpMethod.Post, "validate/async/batch",
            Parameters.VatBody(null, numbers, options), requestId, cancellationToken, numbers.Length);
    }
}

/// <summary>Webhook endpoint and delivery controls. These can trigger actual receiver traffic.</summary>
public sealed class WebhookResource
{
    private readonly AvatcadoClient _client;
    internal WebhookResource(AvatcadoClient client) => _client = client;

    /// <summary>Read the configuration, including its private signing secret.</summary>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<WebhookConfig, WebhookMetadata>> GetConfigAsync(string? requestId = null,
        CancellationToken cancellationToken = default) =>
        Send<WebhookConfig>(HttpMethod.Get, "config", null, requestId, cancellationToken);

    /// <summary>Set an HTTPS receiver. Omitting enabled uses the API default of true.</summary>
    /// <param name="url">Public HTTPS endpoint that accepts signed events.</param>
    /// <param name="enabled">Optional receiver state. The API enables delivery when omitted.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<WebhookConfig, WebhookMetadata>> SetConfigAsync(string url, bool? enabled = null,
        string? requestId = null, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo != "" || uri.Fragment != "" || url.Any(char.IsWhiteSpace))
            throw new ArgumentException("Supply an HTTPS receiver URL without credentials or fragments.", nameof(url));
        return Send<WebhookConfig>(HttpMethod.Put, "config",
            JsonSerializer.SerializeToUtf8Bytes(new { url, enabled }, Wire.Options), requestId, cancellationToken);
    }

    /// <summary>Remove the account's webhook configuration.</summary>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<WebhookDeletion, WebhookMetadata>> DeleteConfigAsync(string? requestId = null,
        CancellationToken cancellationToken = default) =>
        Send<WebhookDeletion>(HttpMethod.Delete, "config", null, requestId, cancellationToken);

    /// <summary>Send a test event. Inspect Data.Success to see whether the receiver accepted it.</summary>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<WebhookAttempt, WebhookMetadata>> TestAsync(string? requestId = null,
        CancellationToken cancellationToken = default) =>
        Send<WebhookAttempt>(HttpMethod.Post, "test", null, requestId, cancellationToken);

    /// <summary>List 1 to 50 attempts. Filter by success or failed, or omit status for both.</summary>
    /// <param name="limit">Maximum attempts in the page, between 1 and 50.</param>
    /// <param name="cursor">Delivery UUID from the previous page, if any.</param>
    /// <param name="status">Filter by success or failed, or omit to include both.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<DeliveryPage, WebhookMetadata>> ListDeliveriesAsync(int? limit = null,
        string? cursor = null, string? status = null, string? requestId = null, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(limit));
        if (status is not (null or "success" or "failed"))
            throw new ArgumentException("Use success or failed.", nameof(status));
        if (cursor is not null) ValidateId(cursor);
        return Send<DeliveryPage>(HttpMethod.Get, Parameters.Query("deliveries",
            ("limit", limit?.ToString(CultureInfo.InvariantCulture)), ("cursor", cursor), ("status", status)),
            null, requestId, cancellationToken);
    }

    /// <summary>Read one delivery, including sensitive request headers, payload and receiver output.</summary>
    /// <param name="deliveryId">Delivery UUID from a recorded webhook attempt.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<DeliveryDetail, WebhookMetadata>> GetDeliveryAsync(string deliveryId,
        string? requestId = null, CancellationToken cancellationToken = default) =>
        Send<DeliveryDetail>(HttpMethod.Get, "deliveries/" + ValidateId(deliveryId), null, requestId, cancellationToken);

    /// <summary>Send another callback for a delivery. Replays can have new delivery IDs.</summary>
    /// <param name="deliveryId">Delivery UUID from a recorded webhook attempt.</param>
    /// <param name="requestId">Optional non-sensitive HTTP trace identifier, unrelated to the job ID.</param>
    /// <param name="cancellationToken">Token that cancels both the HTTP operation and retry delays.</param>
    /// <exception cref="AvatcadoException">The provider or transport rejected the operation.</exception>
    /// <exception cref="OperationCanceledException">The caller requested cancellation.</exception>
    public Task<ApiResponse<WebhookAttempt, WebhookMetadata>> ReplayDeliveryAsync(string deliveryId,
        string? requestId = null, CancellationToken cancellationToken = default) =>
        Send<WebhookAttempt>(HttpMethod.Post, "deliveries/" + ValidateId(deliveryId) + "/replay",
            null, requestId, cancellationToken);

    private Task<ApiResponse<T, WebhookMetadata>> Send<T>(HttpMethod method, string path,
        byte[]? body, string? requestId, CancellationToken token) =>
        _client.SendAsync<T, WebhookMetadata>(method, "webhooks/" + path, body, requestId, token);

    private static string ValidateId(string id) =>
        id?.Length == 36 && Guid.TryParseExact(id, "D", out _) ? id :
            throw new ArgumentException("Supply a delivery UUID.", nameof(id));
}
