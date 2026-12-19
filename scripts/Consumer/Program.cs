using Avatcado;
using Avatcado.Contract;
using Microsoft.Extensions.DependencyInjection;

var fixtures = ContractSuite.Read("contract-v1.json");
if (args is ["--gateway"])
{
    try
    {
        var origin = ContractSuite.Loopback(Environment.GetEnvironmentVariable("AVATCADO_BASE_URL"));
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var client = new AvatcadoClient(ContractSuite.Key, options: new()
        {
            BaseUrl = origin,
            Timeout = TimeSpan.FromMinutes(5),
            MaxRetries = 0
        });
        await ContractSuite.GatewayAsync(fixtures, client, origin, stop.Token);
        Console.WriteLine("Verified 53 gateway operations and five signed callbacks.");
        return 0;
    }
    catch (Exception)
    {
        Console.Error.WriteLine("Gateway checks failed. Check the loopback broker and revision.");
        return 1;
    }
}

if (args.Length != 0) return 2;
var services = new ServiceCollection().AddAvatcado(ContractSuite.Key);
if (services.Count != 1 || services[0].ServiceType != typeof(AvatcadoClient) ||
    NumberFormats.CheckVat("DE111111111") != FormatStatus.Recognized ||
    NumberFormats.CheckEori("GB123") != FormatStatus.Malformed)
    throw new InvalidOperationException("Dependency injection or local validation failed.");

foreach (var entry in fixtures.GetProperty("cases").EnumerateArray())
    await ContractSuite.OfflineAsync(entry, CancellationToken.None);
ContractSuite.CheckCallbacks(fixtures);
Console.WriteLine("Verified 53 offline operations and five signed callbacks.");
return 0;
