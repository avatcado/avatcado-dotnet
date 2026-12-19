# Avatcado for .NET

[![CI](https://github.com/avatcado/avatcado-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/avatcado/avatcado-dotnet/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-10%20%7C%2011-512bd4)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)

Validate VAT, GST and EORI numbers, look up VAT rates, submit batches and verify signed callbacks from .NET. All HTTP operations are asynchronous and accept cancellation tokens.

**Release status** · The first NuGet package is in preparation. Evaluate the source or a verified local candidate using [the contributor guide](CONTRIBUTING.md). Once the package is published, add it with `dotnet add package Avatcado`.

The library targets `net10.0` and is tested from both .NET 10 and .NET 11 applications. Its runtime package dependency is `Microsoft.Extensions.DependencyInjection.Abstractions`. XML documentation ships with the assembly.

## Run a check without a key

Paste this complete example into a console project that references the package. The queue stays offline.

```csharp
using Avatcado;
using Avatcado.Testing;

using var fake = new FakeHandler()
    .Vat("DE111111111")
    .Vat("DE000000000", valid: false)
    .Error(503, "upstream_unavailable");
using var http = new HttpClient(fake);
using var client = new AvatcadoClient("avat_test_fixture", http);
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));

foreach (var number in new[] { "DE111111111", "DE000000000", "DE999999999" })
{
    try
    {
        var result = await client.Vat.ValidateAsync(number, cancellationToken: stop.Token);
        if (result.Data.VatNumber != number || result.Data.CountryCode != "DE" ||
            result.Meta is not { Mode: "test", Source: "test", SourceStatus: "live", Cached: false, Stale: false })
            Console.WriteLine("Review");
        else
            Console.WriteLine(result.Data.Valid ? "Registered" : "Unregistered");
    }
    catch (AvatcadoUpstreamException)
    {
        Console.WriteLine("Pending");
    }
}
fake.AssertDone();
```

Expect `Registered`, `Unregistered` and `Pending`. The [checkout application](examples/Checkout/Program.cs) also handles unsupported prefixes, malformed input, quota errors and stale responses.

## Use your account

Store your key on the server in `AVATCADO_API_KEY`. Replace the fake setup with `using var client = AvatcadoClient.FromEnvironment()`. You can also pass a credential explicitly with `new AvatcadoClient(apiKey)`. Reuse a client for each account. The example explicitly expects a simulated response. For a live German VAT lookup require a null mode and the source `vies`, and compare the returned number with the normalized input.

Start with a test key and a synthetic single lookup. `DE111111111` simulates a valid result, `DE000000000` a completed negative, `DE123` a format error, `DE999999999` an outage and `DE222222222` a registration without public company details. Test credentials cannot submit background jobs. Webhook administration can still trigger actual receiver traffic. See the [API documentation](https://docs.avatcado.com).

To register a singleton with a .NET service collection, import `Microsoft.Extensions.DependencyInjection` and call `services.AddAvatcado(apiKey)`. The container owns that client. An optional `httpClientFactory` can supply an application-owned HTTP client.

## Operations

Each operation accepts an optional `requestId` and `cancellationToken`. A tracing ID should be non-sensitive. Inspect `response.Meta.RequestId` for the server's trace and `response.RateLimit` for quota headers. Access unknown fields through `response.Raw`, a sensitive `JsonElement`.

| Method on `client` | Purpose |
| --- | --- |
| `Vat.ValidateAsync(number)` | Check one VAT or GST number |
| `Eori.ValidateAsync(number, cache: false)` | Check a customs number |
| `Rates.ListAsync()` | List supported tax rates |
| `Rates.GetAsync("NL")` | Read one country's rates as percentages |
| `Vat.ValidateBatchAsync(numbers)` | Check 1 to 50 identifiers, preserving order and duplicates |
| `AsyncVat.SubmitAsync(number)` | Queue a single job |
| `AsyncVat.SubmitBatchAsync(numbers)` | Submit 1 to 1,000 identifiers |
| `Webhooks.GetConfigAsync()` | Read the receiver and private signing secret |
| `Webhooks.SetConfigAsync(url, enabled: false)` | Configure an HTTPS receiver. Omitting enabled uses true |
| `Webhooks.DeleteConfigAsync()` | Remove the receiver |
| `Webhooks.TestAsync()` | Send a test. Check `Data.Success` for receiver acceptance |
| `Webhooks.ListDeliveriesAsync(limit: 20, status: "failed")` | Page through attempts with `Data.NextCursor` |
| `Webhooks.GetDeliveryAsync(id)` | Read the sensitive delivery details |
| `Webhooks.ReplayDeliveryAsync(id)` | Send another callback for a delivery |

For VAT lookups and submissions use `new VatValidationOptions { RequesterVatNumber = requester }`. A requester normally disables both cache and fallback. Omit `Cache` or `Fallback` to preserve server defaults. Set either to `true` or `false` to override it explicitly. The SDK only returns a consultation number supplied by the registry.

Use `NumberFormats.CheckVat(value)` and `NumberFormats.CheckEori(value)` for free local syntax checks. The result is `Recognized`, `Unsupported` or `Malformed`. A recognized format alone says nothing about registration. Use `NumberFormats.CheckVat(value, out var normalized)` or its EORI equivalent to compare a recognized input with a returned identifier. The HTTP methods send the input to the API even if a local format is unknown.

## Decide what a result means

- `Data.Valid` can be false in a completed lookup. The presence or absence of company information does not determine validity.
- Check `Meta.Source`, `SourceStatus`, `Stale`, `Cached` and `CachedAt` before relying on an answer. National fallback and historical records may require business review.
- For synchronous batches match each item on `BatchSuccess` or `BatchFailure`. The success count includes completed negative answers. The client rejects an incomplete batch even if its summary agrees with the truncated list.
- For asynchronous requests, keep `Data.RequestId` or `Data.BatchId` to match the callback. Inspect `Accepted` and `Rejected` immediately. If every entry is rejected, the batch has no ID and no callback is due. A malformed acceptance response needs reconciliation before resubmission.

## Failure handling

API, transport and webhook verification failures derive from `AvatcadoException`. Use `Code`, `StatusCode`, `RequestId` and `RateLimit` to handle them. Caller cancellation and invalid method arguments use standard .NET exceptions. SDK exception messages omit provider diagnostics and customer values. Explicit field properties and raw JSON may contain sensitive information.

| Exception | Suggested response |
| --- | --- |
| `AvatcadoValidationException` | Inspect the machine code. A malformed number differs from a configuration problem |
| `AvatcadoAuthenticationException` or `AvatcadoForbiddenException` | Review credentials, test mode and plan |
| `AvatcadoNotFoundException` | Check the country or resource identifier |
| `AvatcadoRateLimitException` | Inspect `RateLimit.RetryAfter`, `Plan`, `Limit` and `ResetsAt` |
| `AvatcadoUpstreamException` | Leave registration pending until the provider recovers |
| `AvatcadoTimeoutException` or `AvatcadoNetworkException` | Preserve uncertain operations and reconcile before resubmitting |
| `AvatcadoProtocolException` | Treat malformed or oversized responses as unavailable |
| `WebhookVerificationException` | Reject unauthenticated, stale or invalid events |
| `OperationCanceledException` | Honor the caller's cancellation |

## HTTP behavior

Supply `AvatcadoOptions` to configure `BaseUrl`, `Timeout`, `TotalTimeout`, `MaxRetries` and `MaxRetryDelay`. Defaults are the production HTTPS root, 30 seconds per attempt, no additional total budget, zero retries and a maximum delay of one minute. Budgets cover response reads and retry waits. A caller-supplied HTTP client can enforce an earlier deadline.

Opt-in retries cover GET requests after connection failures, timeouts and HTTP 502, 503 or 504. The explicit pre-dispatch `burst_limit_exceeded` response on HTTP 429 can be retried on any method. A burst rejection must include a message, a response request ID and no success data. Monthly quota failures and uncertain writes are never retried. A request ID does not guarantee idempotency. An invalid or excessive `Retry-After` prevents a retry.

The built-in transport disables redirects, cookies and proxy inheritance. To inject a client, call `new AvatcadoClient(apiKey, httpClient, options)`. The caller retains ownership. Disable automatic redirects, hidden retries and sensitive URL or header logging on injected clients. Use a trusted HTTPS endpoint. Plain HTTP is restricted to numeric loopback for tests. The `Avatcado` activity source reports operation, method, retry count and response status without identifiers.

## Verify signed callbacks

Pass the exact UTF-8 bytes, incoming header pairs and signing secret to `WebhookVerifier.Verify(bytes, headers, secret)`. Preserve duplicate headers. Verify before reading JSON and use a synchronized server clock. The default timestamp tolerance is five minutes in both directions. Keep the optional clock override for deterministic tests.

Match the returned event on `ValidationCompletedEvent`, `ValidationFailedEvent`, `BatchCompletedEvent`, `WebhookTestEvent` or `UnknownWebhookEvent`. Deduplicate by account and the signed job or batch ID. Replays can have a new unsigned delivery header. Persist the unique identity and pending work atomically before acknowledging a production event.

The [receiver example](examples/Receiver/Program.cs) verifies real synthetic signatures and handles duplicate deliveries in memory. The [strict fake](src/Avatcado/Testing/FakeHandler.cs) supports `Respond`, `Vat`, `Error`, `Fail`, request capture and `AssertDone`. Neither example requires network access.

To page through deliveries, pass `page.Data.NextCursor` as `cursor` while it has a value. The SDK derives it from the last delivery ID when `has_more` is true. Keep the same status filter for subsequent pages.

See [contributing and compatibility](CONTRIBUTING.md), [release notes](CHANGELOG.md) and [security reporting](SECURITY.md).
