using System.Net;
using System.Text;
using System.Text.Json;
using Avatcado.Testing;

namespace Avatcado.Tests;

public sealed class BehaviorTests
{
    private const string Key = "avat_test_fixture";
    private const string Number = "DE111111111";
    private const string Valid = """
        {"data":{"valid":true,"vat_number":"DE111111111","country_code":"DE","company":null,
         "requested_at":"2026-01-15T12:00:00Z","future":42},
         "meta":{"request_id":"returned","source":"vies","source_status":"live","stale":false}}
        """;

    [Theory]
    [InlineData("cached", false)]
    [InlineData("unavailable", true)]
    public async Task SyntheticStoredAnswersRetainCacheMetadata(string status, bool stale)
    {
        using var fake = new FakeHandler().Vat(Number, sourceStatus: status, stale: stale);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient(Key, http);
        var reply = await client.Vat.ValidateAsync(Number, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(reply.Meta.Cached);
        Assert.NotNull(reply.Meta.CachedAt);
        Assert.Equal(stale, reply.Meta.Stale);
        fake.AssertDone();
    }

    [Fact]
    public async Task RequesterPreservesMissingFlagsAndResponseData()
    {
        using var fake = new FakeHandler().Respond(200, Valid);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient(Key, http);
        var result = await client.Vat.ValidateAsync(Number, new() { RequesterVatNumber = "NL111111111B01" },
            requestId: "checkout", cancellationToken: TestContext.Current.CancellationToken);
        var request = Assert.Single(fake.Requests);
        Assert.Equal("/v1/validate?vat_number=DE111111111&requester_vat_number=NL111111111B01", request.PathAndQuery);
        Assert.Equal("checkout", request.RequestId);
        Assert.Equal("returned", result.Meta.RequestId);
        Assert.Equal("vies", result.Meta.Source);
        Assert.Null(result.Data.ConsultationNumber);
        Assert.Null(result.Data.Company);
        Assert.True(result.Data.Valid);
        Assert.Equal(42, result.Raw.GetProperty("data").GetProperty("future").GetInt32());
        Assert.DoesNotContain(Number, result.Data.ToString());
        Assert.DoesNotContain(Key, request.ToString());
        Assert.DoesNotContain(Number, request.ToString());
        fake.AssertDone();
    }

    [Fact]
    public async Task CompletedInvalidResultIsIndependentOfAnOutageAndMalformedInput()
    {
        using var fake = new FakeHandler().Vat(Number, false)
            .Error(422, "invalid_vat_format").Error(503, "upstream_unavailable");
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient(Key, http);
        var token = TestContext.Current.CancellationToken;
        Assert.False((await client.Vat.ValidateAsync(Number, cancellationToken: token)).Data.Valid);
        var malformed = await Assert.ThrowsAsync<AvatcadoValidationException>(() =>
            client.Vat.ValidateAsync("DE123", cancellationToken: token));
        Assert.Equal("invalid_vat_format", malformed.Code);
        await Assert.ThrowsAsync<AvatcadoUpstreamException>(() =>
            client.Vat.ValidateAsync(Number, cancellationToken: token));
        fake.AssertDone();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("false")]
    [InlineData("{\"data\":{},\"meta\":{}}")]
    [InlineData("{\"data\":{\"valid\":null}}")]
    [InlineData("<html>private</html>")]
    public async Task RejectsMalformedSuccessEnvelopesWithoutDisclosingBodies(string wire)
    {
        using var fake = new FakeHandler().Respond(200, wire);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient(Key, http);
        var ex = await Assert.ThrowsAsync<AvatcadoProtocolException>(() =>
            client.Vat.ValidateAsync(Number, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(ex.InnerException);
        Assert.DoesNotContain(Number, ex.ToString());
        Assert.DoesNotContain("private", ex.ToString());
    }

    [Theory]
    [InlineData("http://example.test/")]
    [InlineData("https://a@api.example.test")]
    [InlineData("https://api.example.test?q=1")]
    [InlineData("https://api.example.test#fragment")]
    public void RejectsUnsafeEndpoints(string endpoint)
    {
        Assert.Throws<ArgumentException>(() => new AvatcadoClient(Key, options: new() { BaseUrl = new(endpoint) }));
    }

    [Fact]
    public async Task RemoteDiagnosticMessagesCannotLeakIntoExceptions()
    {
        const string wire = """
            {"error":{"code":"avat_live_private","message":"DE111111111","docs_url":"https://evil.invalid"},
             "meta":{"request_id":"trace"}}
            """;
        using var fake = new FakeHandler().Respond(401, wire);
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient(Key, http);
        var ex = await Assert.ThrowsAsync<AvatcadoAuthenticationException>(() =>
            client.Vat.ValidateAsync(Number, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("trace", ex.RequestId);
        Assert.Equal("api_error", ex.Code);
        Assert.Null(ex.DocsUrl);
        Assert.DoesNotContain("private", ex.ToString());
        Assert.DoesNotContain(Number, ex.ToString());
    }

    [Fact]
    public async Task DisposingTheSdkPreservesTheInjectedClientAndItsHeaders()
    {
        using var fake = new FakeHandler().Vat(Number).Vat(Number);
        using var http = new HttpClient(fake);
        using (var first = new AvatcadoClient(Key, http))
            await first.Vat.ValidateAsync(Number, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(http.DefaultRequestHeaders.Authorization);
        using var second = new AvatcadoClient("avat_test_second", http);
        await second.Vat.ValidateAsync(Number, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public async Task PrecancelledRequestDoesNoWork()
    {
        using var fake = new FakeHandler();
        using var http = new HttpClient(fake);
        using var client = new AvatcadoClient(Key, http);
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.Rates.ListAsync(cancellationToken: new CancellationToken(true)));
        Assert.True(ex.CancellationToken.IsCancellationRequested);
        Assert.Empty(fake.Requests);
    }
}
