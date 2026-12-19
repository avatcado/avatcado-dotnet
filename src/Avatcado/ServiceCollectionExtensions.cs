using Avatcado;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Register the Avatcado SDK in a .NET dependency injection container.</summary>
public static class AvatcadoServiceCollectionExtensions
{
    /// <summary>Register one reusable client with an optional application-owned HTTP transport.</summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="apiKey">Server credential for this account.</param>
    /// <param name="options">Immutable HTTP endpoint and retry settings.</param>
    /// <param name="httpClientFactory">Optional provider of an application-owned HTTP client.</param>
    public static IServiceCollection AddAvatcado(this IServiceCollection services, string apiKey,
        AvatcadoOptions? options = null, Func<IServiceProvider, HttpClient>? httpClientFactory = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        AvatcadoClient.ValidateKey(apiKey);
        options?.Validate();
        return services.AddSingleton(provider =>
        {
            HttpClient? http = httpClientFactory is null ? null :
                httpClientFactory(provider) ?? throw new InvalidOperationException("The HTTP client factory returned null.");
            return new AvatcadoClient(apiKey, http, options);
        });
    }
}
