using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Avatcado.Testing;

/// <summary>A strict FIFO HTTP handler for offline tests. It never opens a network connection.</summary>
public sealed class FakeHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<Func<HttpResponseMessage>> _replies = new();
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();

    /// <summary>Snapshot of calls. Authorization and other private headers are excluded.</summary>
    public IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();

    /// <summary>Queue an exact JSON or malformed response, with optional headers.</summary>
    public FakeHandler Respond(int statusCode, string body, IReadOnlyDictionary<string, string>? headers = null)
    {
        if (statusCode is < 100 or > 599) throw new ArgumentOutOfRangeException(nameof(statusCode));
        ArgumentNullException.ThrowIfNull(body);
        var saved = headers?.ToArray();
        _replies.Enqueue(() =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            foreach (var (key, value) in saved ?? [])
            {
                if (!response.Headers.TryAddWithoutValidation(key, value))
                {
                    response.Content.Headers.Remove(key);
                    response.Content.Headers.TryAddWithoutValidation(key, value);
                }
            }
            return response;
        });
        return this;
    }

    /// <summary>Queue a synthetic completed VAT check with no public company details.</summary>
    public FakeHandler Vat(string vatNumber, bool valid = true, string sourceStatus = "live", bool stale = false)
    {
        if (vatNumber is not { Length: >= 2 })
            throw new ArgumentException("Supply an identifier with a prefix.", nameof(vatNumber));
        var cached = stale || sourceStatus == "cached";
        return Respond(200, JsonSerializer.Serialize(new
        {
            data = new
            {
                vat_number = vatNumber,
                country_code = vatNumber[..2],
                valid,
                company = (object?)null,
                requested_at = "2026-01-15T12:00:00Z"
            },
            meta = new
            {
                request_id = "offline",
                source = "test",
                source_status = sourceStatus,
                mode = "test",
                cached,
                cached_at = cached ? "2026-01-15T12:00:00Z" : null,
                stale
            }
        }, Wire.Options));
    }

    /// <summary>Queue a typed API error.</summary>
    public FakeHandler Error(int statusCode, string code, IReadOnlyDictionary<string, string>? headers = null) =>
        Respond(statusCode, JsonSerializer.Serialize(new
        {
            error = new { code, message = "Offline response" },
            meta = new { request_id = "offline" }
        }), headers);

    /// <summary>Queue one network failure before any response is returned.</summary>
    public FakeHandler Fail()
    {
        _replies.Enqueue(() => throw new HttpRequestException("Simulated connection failure."));
        return this;
    }

    /// <summary>Fail the test if any expected calls were missing or unexpected.</summary>
    public void AssertDone()
    {
        if (!_replies.IsEmpty || _unexpected)
            throw new InvalidOperationException("The number of HTTP requests did not match the queued replies.");
    }

    private volatile bool _unexpected;

    /// <summary>Capture one outgoing request and consume exactly one queued reply.</summary>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = request.Content is null ? null :
            await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        _requests.Enqueue(new(request.Method, request.RequestUri!.PathAndQuery, body,
            request.Headers.TryGetValues("X-Request-Id", out var ids) ? ids.Single() : null));
        if (!_replies.TryDequeue(out var reply))
        {
            _unexpected = true;
            throw new InvalidOperationException("Unexpected HTTP request. Queue a reply first.");
        }
        return reply();
    }
}

/// <summary>Recorded synthetic request. Its path and body can contain submitted identifiers.</summary>
public sealed class RecordedRequest : AvatcadoModel
{
    internal RecordedRequest(HttpMethod method, string path, string? body, string? id) =>
        (Method, PathAndQuery, Body, RequestId) = (method, path, body, id);

    /// <summary>Dispatched HTTP method.</summary>
    public HttpMethod Method { get; }

    /// <summary>Relative path with the exact encoded query string.</summary>
    public string PathAndQuery { get; }

    /// <summary>Submitted JSON, if present.</summary>
    public string? Body { get; }

    /// <summary>Tracing ID sent by the caller.</summary>
    public string? RequestId { get; }
}
