using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Avatcado;

public sealed partial class AvatcadoClient
{
    private const int BodyLimit = 8 * 1024 * 1024;
    private static readonly ActivitySource Tracing = new("Avatcado");

    // WaitAsync can time out while the body stream ignores cancellation.
    // Share only the safe header fallback for this attempt with the waiting caller.
    private sealed class ResponseState
    {
        internal volatile AvatcadoException? Error;
    }

    internal async Task<ApiResponse<TData, TMeta>> SendAsync<TData, TMeta>(
        HttpMethod method, string path, byte[]? body, string? requestId, CancellationToken cancellationToken,
        int? submittedCount = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (requestId is not null && Wire.SafeId(requestId) is null)
            throw new ArgumentException("Supply 1 to 128 visible ASCII characters.", nameof(requestId));

        using var activity = Tracing.StartActivity($"Avatcado.{typeof(TData).Name}", ActivityKind.Client);
        activity?.SetTag("http.request.method", method.Method);
        var started = Stopwatch.GetTimestamp();
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_options.TotalTimeout is { } total) operation.CancelAfter(total);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                operation.Token.ThrowIfCancellationRequested();
                activity?.SetTag("http.request.resend_count", attempt);
                var state = new ResponseState();
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(operation.Token);
                    timeout.CancelAfter(_options.Timeout);
                    var call = AttemptAsync<TData, TMeta>(method, path, body, requestId, timeout.Token, submittedCount, state);
                    var result = await call.WaitAsync(timeout.Token).ConfigureAwait(false);
                    activity?.SetTag("http.response.status_code", (int)result.StatusCode);
                    return result;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (operation.IsCancellationRequested)
                        throw state.Error ?? new AvatcadoTimeoutException(requestId);
                    var failure = ex switch
                    {
                        AvatcadoException api => api,
                        _ when state.Error is { } known => known,
                        OperationCanceledException or TimeoutException => new AvatcadoTimeoutException(requestId),
                        _ => (AvatcadoException)new AvatcadoNetworkException(requestId)
                    };
                    if (attempt >= _options.MaxRetries || !Retryable(method, failure))
                        throw failure;
                    var delay = failure.RateLimit.RetryAfter ??
                        TimeSpan.FromMilliseconds((1 << attempt) * Random.Shared.Next(125, 251));
                    if (delay > _options.MaxRetryDelay ||
                        (_options.TotalTimeout is { } budget && delay >= budget - Stopwatch.GetElapsedTime(started)))
                        throw failure;
                    await Task.Delay(delay, operation.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            cancellationToken.ThrowIfCancellationRequested();
            throw new AvatcadoTimeoutException(requestId);
        }
        catch (AvatcadoException error)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            if (error.StatusCode is { } status) activity?.SetTag("http.response.status_code", (int)status);
            throw;
        }
    }

    private static bool Retryable(HttpMethod method, AvatcadoException error)
    {
        if (error.RateLimit.InvalidDelay) return false;
        if (error is AvatcadoRateLimitException { Code: "burst_limit_exceeded" }) return true;
        if (method != HttpMethod.Get) return false;
        return error is AvatcadoNetworkException or AvatcadoTimeoutException ||
            error is AvatcadoUpstreamException
            {
                StatusCode: HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
            };
    }

    private async Task<ApiResponse<TData, TMeta>> AttemptAsync<TData, TMeta>(
        HttpMethod method, string path, byte[]? body, string? requestId, CancellationToken token,
        int? submittedCount, ResponseState state)
    {
        var destination = new Uri(_baseUrl, path);
        using var request = new HttpRequestMessage(method, destination);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("avatcado-dotnet/0.1.0");
        if (requestId is not null) request.Headers.Add("X-Request-Id", requestId);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        var limits = new RateLimitInfo(response.Headers);
        var returnedId = Wire.SafeId(RateLimitInfo.SingleHeader(response.Headers, "X-Request-Id")) ?? requestId;
        if (request.RequestUri != destination ||
            (response.RequestMessage?.RequestUri is { } actual && actual != destination) ||
            response.Content.Headers.ContentLength > BodyLimit)
            throw new AvatcadoProtocolException(returnedId, response.StatusCode, limits);

        if (!response.IsSuccessStatusCode)
            state.Error = AvatcadoException.Create(new("api_error", returnedId, response.StatusCode, limits));

        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        while (true)
        {
            var count = await stream.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false);
            if (count == 0) break;
            if (buffer.Length + count > BodyLimit)
                throw new AvatcadoProtocolException(returnedId, response.StatusCode, limits);
            buffer.Write(chunk, 0, count);
        }
        token.ThrowIfCancellationRequested();
        if (response.Content.Headers.ContentLength is long length && buffer.Length != length)
            throw new AvatcadoProtocolException(returnedId, response.StatusCode, limits);
        var payload = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        if (!response.IsSuccessStatusCode)
            throw Wire.Error(payload, response.StatusCode, limits, returnedId);
        return Wire.Decode<TData, TMeta>(payload, response.StatusCode, limits, returnedId, submittedCount);
    }
}
