using Avatcado.Testing;

namespace Avatcado.Tests;

public sealed class WireTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Number = "DE111111111";
    private const string Id = "00000000-0000-4000-8000-000000000001";
    private const string Delivery = """
        {"id":"00000000-0000-4000-8000-000000000001","event_type":"test","url":"https://example.test/receive",
         "success":true,"response_status":200,"duration_ms":0,"attempt_number":1,"created_at":"2026-01-15T12:00:00Z"}
        """;

    [Fact]
    public async Task MoreDeliveriesUseTheLastReturnedIdAsCursor()
    {
        using var fake = new FakeHandler().Respond(200, $$$"""
            {"data":{"deliveries":[{{{Delivery}}}],"has_more":true},"meta":{"request_id":"one"}}
            """).Respond(200, """
            {"data":{"deliveries":[],"has_more":false},"meta":{"request_id":"two"}}
            """);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http);
        var page = await client.Webhooks.ListDeliveriesAsync(limit: 1, cancellationToken: Token);
        Assert.Equal(Id, page.Data.NextCursor);
        var last = await client.Webhooks.ListDeliveriesAsync(cursor: page.Data.NextCursor, cancellationToken: Token);
        Assert.Equal("/v1/webhooks/deliveries?cursor=" + Id, fake.Requests[1].PathAndQuery);
        Assert.Null(last.Data.NextCursor);
        fake.AssertDone();
    }

    [Theory]
    [InlineData("page", 200, """{"deliveries":[],"has_more":true}""")]
    [InlineData("rate", 200, "[]")]
    [InlineData("batch", 200, """{"results":[],"summary":{"total":0,"succeeded":0,"failed":0}}""")]
    [InlineData("batch", 200, """{"results":[{"error":{"code":"invalid_vat_format","message":"bad"},"meta":{"vat_number":"DE123"}}],"summary":{"total":1,"succeeded":0,"failed":1}}""")]
    [InlineData("async", 200, """{"request_id":"job","vat_number":"DE111111111","status":"pending"}""")]
    [InlineData("async", 202, """{"request_id":" ","vat_number":"DE111111111","status":"pending"}""")]
    [InlineData("async", 202, """{"request_id":"job","vat_number":"DE111111111","status":"completed"}""")]
    [InlineData("async-batch", 202, """{"batch_id":"job","total":1,"status":"pending","accepted":1,"rejected":[]}""")]
    [InlineData("async-batch", 202, """{"batch_id":"job","total":2,"status":"completed","accepted":2,"rejected":[]}""")]
    [InlineData("async-batch", 202, """{"batch_id":"","total":2,"status":"pending","accepted":2,"rejected":[]}""")]
    [InlineData("async-batch", 202, """{"batch_id":null,"total":2,"status":"pending","accepted":0,"rejected":[{"vat_number":"a","error":{"code":"invalid","message":"bad"}},{"vat_number":"b","error":{"code":"invalid","message":"bad"}}]}""")]
    public async Task InconsistentResponsesFailWithoutRepeatingWork(string operation, int status, string data)
    {
        var meta = operation is "rate" ? """{"request_id":"trace","count":1}""" : """{"request_id":"trace"}""";
        using var fake = new FakeHandler().Respond(status, "{\"data\":" + data + ",\"meta\":" + meta + "}");
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 1 });
        Task Call() => operation switch
        {
            "page" => client.Webhooks.ListDeliveriesAsync(cancellationToken: Token),
            "rate" => client.Rates.ListAsync(cancellationToken: Token),
            "batch" => client.Vat.ValidateBatchAsync(["DE123", Number], cancellationToken: Token),
            "async" => client.AsyncVat.SubmitAsync(Number, cancellationToken: Token),
            _ => client.AsyncVat.SubmitBatchAsync([Number, Number], cancellationToken: Token)
        };
        var error = await Assert.ThrowsAsync<AvatcadoProtocolException>(Call);
        Assert.Equal(status, (int?)error.StatusCode);
        Assert.DoesNotContain(Number, error.ToString());
        fake.AssertDone();
    }

    [Theory]
    [InlineData("""{"error":{"code":"burst_limit_exceeded"}}""")]
    [InlineData("""{"data":{"request_id":"pending"},"error":{"code":"burst_limit_exceeded","message":"refused"},"meta":{"request_id":"trace"}}""")]
    [InlineData("""{"error":{"code":"burst_limit_exceeded","message":"refused"},"meta":{"request_id":""}}""")]
    [InlineData("""{"error":{"code":"burst_limit_exceeded","message":null},"meta":{"request_id":"trace"}}""")]
    public async Task Ambiguous429DoesNotReplaySideEffects(string body)
    {
        using var fake = new FakeHandler().Respond(429, body, new Dictionary<string, string> { ["Retry-After"] = "0" });
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 1 });
        var error = await Assert.ThrowsAnyAsync<AvatcadoException>(() =>
            client.Webhooks.TestAsync(requestId: "outgoing", cancellationToken: Token));
        Assert.Single(fake.Requests);
        Assert.Equal(429, (int?)error.StatusCode);
        fake.AssertDone();
    }
}
