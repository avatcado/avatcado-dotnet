namespace Avatcado;

/// <summary>Reusable asynchronous client. Share one instance for each account.</summary>
/// <remarks>Injected HTTP clients remain owned by the caller. Dispose this client after use.</remarks>
public sealed partial class AvatcadoClient : IDisposable
{
    private readonly string _key;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly AvatcadoOptions _options;
    private readonly Uri _baseUrl;
    private int _disposed;

    /// <summary>VAT and GST validation.</summary>
    public VatResource Vat { get; }

    /// <summary>Customs registration validation.</summary>
    public EoriResource Eori { get; }

    /// <summary>Tax rates by country.</summary>
    public RatesResource Rates { get; }

    /// <summary>Background validation submissions.</summary>
    public AsyncVatResource AsyncVat { get; }

    /// <summary>Webhook configuration and deliveries.</summary>
    public WebhookResource Webhooks { get; }


    /// <summary>Create an isolated client for a single API key.</summary>
    /// <param name="apiKey">A server-side credential. Test credentials simulate validation.</param>
    /// <param name="httpClient">Optional caller-owned client. Disable automatic redirects, logging and retries.</param>
    /// <param name="options">Endpoint, budgets and safe retry policy for all operations.</param>
    public AvatcadoClient(string apiKey, HttpClient? httpClient = null, AvatcadoOptions? options = null)
    {
        ValidateKey(apiKey);
        _key = apiKey;
        Vat = new(this);
        Eori = new(this);
        Rates = new(this);
        AsyncVat = new(this);
        Webhooks = new(this);
        _options = options ?? new AvatcadoOptions();
        _baseUrl = _options.Validate();
        _ownsHttp = httpClient is null;
        _http = httpClient ?? new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    internal static void ValidateKey(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Any(c => c is < '!' or > '~'))
            throw new ArgumentException("Supply a nonempty ASCII API key without whitespace.", "apiKey");
    }

    /// <summary>Create a client from the server's AVATCADO_API_KEY environment variable.</summary>
    public static AvatcadoClient FromEnvironment(HttpClient? httpClient = null, AvatcadoOptions? options = null) =>
        new(Environment.GetEnvironmentVariable("AVATCADO_API_KEY") ?? string.Empty, httpClient, options);

    /// <summary>Close the SDK's own transport. Injected clients stay open.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && _ownsHttp)
            _http.Dispose();
    }
}

/// <summary>Immutable client configuration. Durations bound a single API operation.</summary>
public sealed class AvatcadoOptions
{
    /// <summary>Trusted HTTPS API root without /v1. Numeric loopback HTTP is available for tests.</summary>
    public Uri BaseUrl { get; init; } = new("https://api.avatcado.com");

    /// <summary>Maximum time per attempt, including the response body. Defaults to 30 seconds.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Optional overall budget across attempts and delays. Caller cancellation always applies.</summary>
    public TimeSpan? TotalTimeout { get; init; }

    /// <summary>Additional transient failure retries, from zero to five. Disabled by default.</summary>
    public int MaxRetries { get; init; }

    /// <summary>Refuse a retry if the server asks for a longer delay. Defaults to one minute.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMinutes(1);

    internal Uri Validate()
    {
        if (Timeout <= TimeSpan.Zero || Timeout > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(Timeout));
        if (TotalTimeout is { } total && (total <= TimeSpan.Zero || total > TimeSpan.FromDays(1)))
            throw new ArgumentOutOfRangeException(nameof(TotalTimeout));
        if (MaxRetries is < 0 or > 5)
            throw new ArgumentOutOfRangeException(nameof(MaxRetries));
        if (MaxRetryDelay < TimeSpan.Zero || MaxRetryDelay > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(MaxRetryDelay));
        if (BaseUrl is not { IsAbsoluteUri: true } || BaseUrl.UserInfo != "" || BaseUrl.Port == 0 ||
            BaseUrl.Query != "" || BaseUrl.Fragment != "" || BaseUrl.OriginalString.Contains('\\') ||
            BaseUrl.OriginalString.Any(char.IsWhiteSpace) ||
            !(BaseUrl.Scheme == "https" || (BaseUrl.Scheme == "http" && BaseUrl.Host is "127.0.0.1" or "[::1]")))
            throw new ArgumentException("Supply a trusted HTTPS endpoint or numeric loopback URL.", nameof(BaseUrl));
        return new Uri(BaseUrl.AbsoluteUri.TrimEnd('/') + "/v1/");
    }
}
