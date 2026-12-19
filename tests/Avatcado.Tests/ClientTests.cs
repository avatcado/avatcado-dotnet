using Microsoft.Extensions.DependencyInjection;

namespace Avatcado.Tests;

public sealed class ClientTests
{
    [Fact]
    public void MissingCredentialFailsClosed() =>
        Assert.Throws<ArgumentException>(() => new AvatcadoClient(" "));

    [Fact]
    public void ServicesResolveOneReusableClient()
    {
        var services = new ServiceCollection().AddAvatcado("avat_test_fixture");
        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<AvatcadoClient>();
        Assert.Same(client, provider.GetRequiredService<AvatcadoClient>());
        Assert.DoesNotContain("avat_test_fixture", client.ToString());
    }
}
