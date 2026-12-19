using Avatcado.Testing;

namespace Avatcado.Tests;

public sealed class SafetyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InvalidRequestsNeverReachTheTransport()
    {
        using var fake = new FakeHandler();
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.Vat.ValidateBatchAsync([], cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.Vat.ValidateBatchAsync(Enumerable.Repeat("x", 51).ToArray(), cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.AsyncVat.SubmitBatchAsync(Enumerable.Repeat("x", 1001).ToArray(), cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Rates.GetAsync("../x", cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Rates.ListAsync("trace\r\nX-Injected: yes", Token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Webhooks.GetDeliveryAsync("a/b", cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Webhooks.SetConfigAsync("http://x.invalid", cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Webhooks.ListDeliveriesAsync(status: "bad", cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.Webhooks.ListDeliveriesAsync(limit: 51, cancellationToken: Token));
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task InvalidBatchSummaryFailsClosed()
    {
        using var fake = new FakeHandler().Respond(200, """
            {"data":{"results":[],"summary":{"total":1,"succeeded":0,"failed":0}},"meta":{"request_id":"trace"}}
            """);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http);
        await Assert.ThrowsAsync<AvatcadoProtocolException>(() =>
            client.Vat.ValidateBatchAsync(["DE111111111"], cancellationToken: Token));
    }

    [Fact]
    public async Task MalformedAsyncAcceptanceDoesNotInventAJob()
    {
        using var fake = new FakeHandler().Respond(202, """
            {"data":{"status":"pending","accepted":1,"total":1,"rejected":[]},"meta":{"request_id":"trace"}}
            """);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http);
        await Assert.ThrowsAsync<AvatcadoProtocolException>(() =>
            client.AsyncVat.SubmitBatchAsync(["DE111111111"], cancellationToken: Token));
    }

    [Fact]
    public async Task ConcurrentOperationsShareOnlyTheTransport()
    {
        using var fake = new FakeHandler();
        for (var index = 0; index < 64; index++) fake.Vat("DE111111111");
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http);
        var results = await Task.WhenAll(Enumerable.Range(0, 64).Select(id =>
            client.Vat.ValidateAsync("DE111111111", requestId: $"trace-{id}", cancellationToken: Token)));
        Assert.All(results, result => Assert.True(result.Data.Valid));
        Assert.Equal(64, fake.Requests.Select(request => request.RequestId).Distinct().Count());
        fake.AssertDone();
    }

    [Fact]
    public async Task RateLimitMetadataIsReadWithoutAcceptingExternalUpgradeUrls()
    {
        using var fake = new FakeHandler().Respond(429, """
            {"error":{"code":"rate_limit_exceeded","plan":"pro","limit":1000,
              "docs_url":"https://docs.avatcado.com/errors/other","upgrade_url":"https://avatcado.com.evil.invalid/dashboard/billing"}}
            """, new Dictionary<string, string>
        {
            ["X-RateLimit-Limit"] = "1000",
            ["X-RateLimit-Remaining"] = "0",
            ["X-Burst-Remaining"] = "4",
            ["X-Burst-Limit"] = "5",
            ["Retry-After"] = "Fri, 01 Jan 2100 00:00:00 GMT"
        });
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http);
        var ex = await Assert.ThrowsAsync<AvatcadoRateLimitException>(() => client.Rates.ListAsync(cancellationToken: Token));
        Assert.Equal("pro", ex.Plan);
        Assert.Equal(1000, ex.Limit);
        Assert.Equal(1000, ex.RateLimit.Limit);
        Assert.Equal(0, ex.RateLimit.Remaining);
        Assert.Equal(5, ex.RateLimit.BurstLimit);
        Assert.Equal(4, ex.RateLimit.BurstRemaining);
        Assert.True(ex.RateLimit.RetryAfter > TimeSpan.Zero);
        Assert.Null(ex.DocsUrl);
        Assert.Null(ex.UpgradeUrl);
    }

    [Fact]
    public void UnusedFakeResponsesFailExplicitly()
    {
        using var fake = new FakeHandler().Vat("DE111111111");
        Assert.Throws<InvalidOperationException>(fake.AssertDone);
    }
}
