using System.Net;
using System.Text;

namespace Avatcado.Tests;

public sealed class InterruptedResponseTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Burst = """{"error":{"code":"burst_limit_exceeded","message":"refused"},"meta":{"request_id":"trace"}}""";

    [Theory]
    [InlineData("duplicate-code")]
    [InlineData("escaped-code")]
    [InlineData("escaped-error")]
    [InlineData("duplicate-id")]
    [InlineData("unknown-duplicate")]
    [InlineData("invalid-utf8")]
    [InlineData("invalid-surrogate")]
    [InlineData("invalid-utf8-key")]
    [InlineData("invalid-message")]
    [InlineData("truncated-json")]
    [InlineData("extra-json")]
    [InlineData("interrupted")]
    [InlineData("short-body")]
    [InlineData("long-body")]
    public async Task Ambiguous429NeverAuthorizesASecondWrite(string fault)
    {
        var text = fault switch
        {
            "duplicate-code" => Burst.Replace("\"code\"", "\"code\":\"quota\",\"code\""),
            "escaped-code" => Burst.Replace("\"code\"", "\"code\":\"quota\",\"c\\u006fde\""),
            "escaped-error" => Burst.Replace("\"error\"", "\"error\":{},\"\\u0065rror\""),
            "duplicate-id" => Burst.Replace("\"request_id\"", "\"request_id\":\"a\",\"request_id\""),
            "unknown-duplicate" => Burst.Insert(1, "\"extra\":[{\"x\":1,\"\\u0078\":2}],"),
            "invalid-utf8" => Burst.Insert(1, "\"extra\":\"~\","),
            "invalid-surrogate" => Burst.Insert(1, "\"extra\":\"\\uD800\","),
            "invalid-utf8-key" => Burst.Insert(1, "\"~\":true,"),
            "invalid-message" => Burst.Replace("refused", "~"),
            "truncated-json" => Burst[..^1],
            "extra-json" => Burst + "{}",
            "interrupted" or "short-body" or "long-body" => Burst,
            _ => throw new ArgumentException(nameof(fault))
        };
        var bytes = Encoding.UTF8.GetBytes(text);
        var position = Array.IndexOf(bytes, (byte)'~');
        if (position >= 0) bytes[position] = 0xff;
        using var handler = new Handler(429, () =>
        {
            if (fault == "interrupted")
                return new StreamContent(new BlockedStream(Task.FromException<int>(new IOException()), bytes));
            var content = new ByteArrayContent(bytes);
            if (fault == "short-body") content.Headers.ContentLength = bytes.Length + 1;
            if (fault == "long-body") content.Headers.ContentLength = bytes.Length - 1;
            return content;
        });
        using var http = new HttpClient(handler);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 1 });
        var error = await Assert.ThrowsAnyAsync<AvatcadoException>(() =>
            client.AsyncVat.SubmitAsync("DE111111111", cancellationToken: Token));
        Assert.Equal(1, handler.Count);
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.NotEqual("burst_limit_exceeded", error.Code);
    }

    [Fact]
    public async Task ValidEscapedUnicodeDoesNotBlockAnExplicitBurstRetry()
    {
        var text = Burst.Insert(1, "\"extra\":[\"é\",\"\\uD83D\\uDE00\"],");
        using var handler = new Handler(429, () => new StringContent(text));
        using var http = new HttpClient(handler);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 1 });
        var error = await Assert.ThrowsAsync<AvatcadoRateLimitException>(() =>
            client.AsyncVat.SubmitAsync("DE111111111", cancellationToken: Token));
        Assert.Equal(2, handler.Count);
        Assert.Equal("burst_limit_exceeded", error.Code);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task ReadTimeoutPreservesStatusAndRetryAfter(int status)
    {
        using var handler = new Handler(status, () =>
            new StreamContent(new BlockedStream(Task.FromException<int>(new TimeoutException("sensitive-read-detail")))), "60");
        using var http = new HttpClient(handler);
        using var client = new AvatcadoClient("avat_test_fixture", http,
            new() { MaxRetries = 1, MaxRetryDelay = TimeSpan.FromSeconds(1) });
        var error = await Assert.ThrowsAnyAsync<AvatcadoException>(() =>
            client.Rates.ListAsync(cancellationToken: Token));
        Assert.Equal(1, handler.Count);
        Assert.Equal((HttpStatusCode)status, error.StatusCode);
        Assert.Equal("header-id", error.RequestId);
        Assert.Equal(TimeSpan.FromSeconds(60), error.RateLimit.RetryAfter);
        Assert.DoesNotContain("sensitive-read-detail", error.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IgnoredReadCancellationKeepsTheKnownResponse(bool total)
    {
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new Handler(429, () => new StreamContent(new BlockedStream(gate.Task)), "60");
        using var http = new HttpClient(handler);
        using var client = new AvatcadoClient("avat_test_fixture", http, new()
        {
            MaxRetries = 1,
            Timeout = total ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(100),
            TotalTimeout = total ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromSeconds(5)
        });
        try
        {
            var error = await Assert.ThrowsAsync<AvatcadoRateLimitException>(() =>
                client.Rates.ListAsync(cancellationToken: Token).WaitAsync(TimeSpan.FromSeconds(2), Token));
            Assert.Equal(1, handler.Count);
            Assert.Equal("header-id", error.RequestId);
            Assert.Equal(TimeSpan.FromSeconds(60), error.RateLimit.RetryAfter);
        }
        finally
        {
            gate.TrySetResult(0);
        }
    }

    [Fact]
    public async Task CallerCancellationStillWinsAfterErrorHeaders()
    {
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var handler = new Handler(429, () => new StreamContent(new BlockedStream(gate.Task)));
        using var http = new HttpClient(handler);
        using var client = new AvatcadoClient("avat_test_fixture", http, new() { MaxRetries = 1 });
        try
        {
            var task = client.Rates.ListAsync(cancellationToken: stop.Token);
            stop.Cancel();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                task.WaitAsync(TimeSpan.FromSeconds(2), Token));
            Assert.Equal(stop.Token, error.CancellationToken);
            Assert.Equal(1, handler.Count);
        }
        finally
        {
            gate.TrySetResult(0);
        }
    }

    private sealed class BlockedStream(Task<int> read, byte[]? prefix = null) : MemoryStream
    {
        public override bool CanSeek => false;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (prefix is null) return new(read);
            prefix.CopyTo(buffer.Span);
            var count = prefix.Length;
            prefix = null;
            return new(count);
        }
    }

    private sealed class Handler(int status, Func<HttpContent> body, string delay = "0") : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = body() };
            response.Headers.Add("Retry-After", delay);
            response.Headers.Add("X-Request-Id", "header-id");
            return Task.FromResult(response);
        }
    }
}
