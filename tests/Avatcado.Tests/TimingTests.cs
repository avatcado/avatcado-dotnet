using System.Diagnostics;
using System.Net;
using System.Text;
using Avatcado.Testing;

namespace Avatcado.Tests;

public sealed class TimingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly Dictionary<string, string> Immediate = new() { ["Retry-After"] = "0" };

    [Theory]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task SafeGetRetriesReuseTheSuppliedRequestId(int status)
    {
        using var fake = new FakeHandler().Error(status, "upstream_unavailable", Immediate).Vat("DE111111111");
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 1 });
        var result = await client.Vat.ValidateAsync("DE111111111", requestId: "trace", cancellationToken: Token);
        Assert.True(result.Data.Valid);
        Assert.Equal(2, fake.Requests.Count);
        Assert.All(fake.Requests, request => Assert.Equal("trace", request.RequestId));
        fake.AssertDone();
    }

    [Theory]
    [InlineData("submit")]
    [InlineData("batch")]
    [InlineData("test")]
    [InlineData("replay")]
    [InlineData("config")]
    [InlineData("delete")]
    public async Task WritesNeverRetryAnAmbiguousOutcome(string operation)
    {
        using var fake = new FakeHandler().Error(503, "upstream_unavailable", Immediate);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 2 });
        Task Call() => operation switch
        {
            "submit" => client.AsyncVat.SubmitAsync("DE111111111", cancellationToken: Token),
            "batch" => client.Vat.ValidateBatchAsync(["DE111111111"], cancellationToken: Token),
            "test" => client.Webhooks.TestAsync(cancellationToken: Token),
            "replay" => client.Webhooks.ReplayDeliveryAsync(Guid.NewGuid().ToString(), cancellationToken: Token),
            "config" => client.Webhooks.SetConfigAsync("https://example.test/receive", cancellationToken: Token),
            _ => client.Webhooks.DeleteConfigAsync(cancellationToken: Token)
        };
        await Assert.ThrowsAsync<AvatcadoUpstreamException>(Call);
        Assert.Single(fake.Requests);
        fake.AssertDone();
    }

    [Fact]
    public async Task WritesMayRetryAClearBurstRejection()
    {
        using var fake = new FakeHandler().Error(429, "burst_limit_exceeded", Immediate).Respond(202, """
            {"data":{"request_id":"job","vat_number":"DE111111111","status":"pending"},
             "meta":{"request_id":"response"}}
            """);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 1 });
        var result = await client.AsyncVat.SubmitAsync("DE111111111", cancellationToken: Token);
        Assert.Equal("job", result.Data.RequestId);
        Assert.Equal("response", result.Meta.RequestId);
        Assert.Equal(fake.Requests[0].Body, fake.Requests[1].Body);
        fake.AssertDone();
    }

    [Theory]
    [InlineData("bad-delay")]
    [InlineData("-1")]
    [InlineData("2147483648")]
    [InlineData("3600")]
    [InlineData("20")]
    public async Task ADelayCannotBypassTheBudget(string wait)
    {
        using var fake = new FakeHandler().Error(429, "burst_limit_exceeded",
            new Dictionary<string, string> { ["Retry-After"] = wait });
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http, new()
        {
            MaxRetries = 1,
            MaxRetryDelay = TimeSpan.FromMinutes(1),
            TotalTimeout = TimeSpan.FromSeconds(2)
        });
        await Assert.ThrowsAsync<AvatcadoRateLimitException>(() => client.Rates.ListAsync(cancellationToken: Token));
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task CancellationIsDistinctFromDeadlineExpiry()
    {
        using var http = new HttpClient(new DelegateHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(4), token);
            return new(HttpStatusCode.NoContent);
        }));
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { Timeout = TimeSpan.FromMilliseconds(100) });
        await Assert.ThrowsAsync<AvatcadoTimeoutException>(() => client.Rates.ListAsync(cancellationToken: Token));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var operation = client.Rates.ListAsync(cancellationToken: stop.Token);
        stop.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(stop.Token, error.CancellationToken);
    }

    [Fact]
    public async Task CancellationInterruptsRetryBackoff()
    {
        using var fake = new FakeHandler().Error(503, "unavailable",
            new Dictionary<string, string> { ["Retry-After"] = "15" });
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 2 });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var task = client.Rates.ListAsync(cancellationToken: stop.Token);
        stop.CancelAfter(TimeSpan.FromMilliseconds(10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(2), Token));
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task AnIgnoredCancellationStillCannotHoldTheCallerOpen()
    {
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new DelegateHandler((_, _) => gate.Task));
        using var client = new AvatcadoClient("avat_test_fixture", http, new()
        {
            Timeout = TimeSpan.FromSeconds(10),
            TotalTimeout = TimeSpan.FromMilliseconds(60)
        });
        try
        {
            await Assert.ThrowsAsync<AvatcadoTimeoutException>(() =>
                client.Rates.ListAsync(cancellationToken: Token).WaitAsync(TimeSpan.FromSeconds(2), Token));
        }
        finally
        {
            gate.TrySetResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }

    [Fact]
    public async Task TraceAndNetworkFailuresNeverContainCredentialsOrCustomerData()
    {
        using var listener = new ActivityListener();
        string? recorded = null;
        listener.ShouldListenTo = source => source.Name == "Avatcado";
        listener.Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData;
        listener.ActivityStopped = activity => recorded = activity.DisplayName + string.Join(" ", activity.TagObjects);
        ActivitySource.AddActivityListener(listener);
        using var http = new HttpClient(new DelegateHandler((request, _) =>
            throw new HttpRequestException($"{request.Headers.Authorization} {request.RequestUri}")));
        using var client = new AvatcadoClient("avat_test_private", http);
        var error = await Assert.ThrowsAsync<AvatcadoNetworkException>(() =>
            client.Vat.ValidateAsync("DE111111111", cancellationToken: Token));
        Assert.NotNull(recorded);
        Assert.DoesNotContain("private", recorded + error);
        Assert.DoesNotContain("DE111111111", recorded + error);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task EveryResponseIsDisposedEvenOnParseFailure()
    {
        var content = new ProbeContent("not-json");
        using var http = new HttpClient(new DelegateHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        using var client = new AvatcadoClient("avat_test_fixture", http);
        await Assert.ThrowsAsync<AvatcadoProtocolException>(() => client.Rates.ListAsync(cancellationToken: Token));
        Assert.True(content.IsDisposed);
    }

    [Fact]
    public async Task MutatedRedirectTargetsAreRejected()
    {
        using var http = new HttpClient(new DelegateHandler((request, _) =>
        {
            request.RequestUri = new Uri("https://other.invalid/private");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent("""{"data":[],"meta":{"request_id":"redirected"}}""")
            });
        }));
        using var client = new AvatcadoClient("avat_test_fixture", http);
        await Assert.ThrowsAsync<AvatcadoProtocolException>(() => client.Rates.ListAsync(cancellationToken: Token));
    }

    [Fact]
    public async Task OversizedResponsesDoNotReachTheDeserializer()
    {
        var content = new ProbeContent("a");
        content.Headers.ContentLength = 100_000_000;
        using var http = new HttpClient(new DelegateHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        using var client = new AvatcadoClient("avat_test_fixture", http);
        await Assert.ThrowsAsync<AvatcadoProtocolException>(() => client.Rates.ListAsync(cancellationToken: Token));
        Assert.True(content.IsDisposed);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class ProbeContent(string body) : StringContent(body)
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
