using Avatcado;
using Avatcado.Testing;

using var fake = new FakeHandler()
    .Vat("DE111111111")
    .Vat("DE000000000", valid: false)
    .Error(503, "upstream_unavailable")
    .Vat("DE555555555", valid: false, sourceStatus: "unavailable", stale: true);
using var http = new HttpClient(fake);
using var client = new AvatcadoClient("avat_test_fixture", http, new()
{
    Timeout = TimeSpan.FromSeconds(2),
    TotalTimeout = TimeSpan.FromSeconds(3)
});
var checkout = new CheckoutService(client);
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
foreach (var number in new[] { "DE111111111", "DE000000000", "DE123", "ZZ123", "DE999999999", "DE555555555" })
    Console.WriteLine(await checkout.CheckAsync(number, stop.Token));
fake.AssertDone();

internal enum Registration
{
    Registered,
    Unregistered,
    Malformed,
    Unsupported,
    Pending,
    Review
}

internal sealed class CheckoutService(AvatcadoClient client)
{
    internal async Task<Registration> CheckAsync(string vatNumber, CancellationToken cancellationToken)
    {
        switch (NumberFormats.CheckVat(vatNumber, out var normalized))
        {
            case FormatStatus.Malformed: return Registration.Malformed;
            case FormatStatus.Unsupported: return Registration.Unsupported;
        }
        try
        {
            var result = await client.Vat.ValidateAsync(vatNumber,
                requestId: Guid.NewGuid().ToString("N"), cancellationToken: cancellationToken);
            if (result.Data.VatNumber != normalized || result.Data.CountryCode != normalized[..2] ||
                result.Meta is not { Mode: "test", Source: "test", SourceStatus: "live", Cached: false, Stale: false })
                return Registration.Review;
            return result.Data.Valid ? Registration.Registered : Registration.Unregistered;
        }
        catch (AvatcadoValidationException ex) when (ex.Code == "invalid_vat_format")
        {
            return Registration.Malformed;
        }
        catch (AvatcadoException ex) when (ex is AvatcadoNetworkException or AvatcadoTimeoutException or
            AvatcadoRateLimitException or AvatcadoUpstreamException or AvatcadoProtocolException)
        {
            return Registration.Pending;
        }
    }
}
