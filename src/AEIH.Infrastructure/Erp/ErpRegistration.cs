using AEIH.Core.Integration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;

namespace AEIH.Infrastructure.Erp;

public static class ErpRegistration
{
    internal const string ClientName = "mock-erp";

    public static IHttpClientBuilder AddErpDestination(this IServiceCollection services, IConfigurationSection config)
    {
        var origin = config["Origin"];
        var token = config["Token"];
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsLoopback || uri.UserInfo.Length != 0 || uri.Port == 0 ||
            !string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(origin, uri.GetLeftPart(UriPartial.Authority) + "/", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Configure a local HTTPS ERP origin without a path or credentials.", nameof(config));
        if (token is not { Length: >= 32 and <= 256 } ||
            !token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new ArgumentException("Configure a valid local ERP bearer credential.", nameof(config));

        services.AddSingleton<AEIH.Core.Operations.IErpQueries>(provider =>
            new ErpQueries(provider.GetRequiredService<IHttpClientFactory>(), uri, token));
        services.AddSingleton<IErpDestination>(provider => new ErpDestination(
            provider.GetRequiredService<IHttpClientFactory>(), uri, token,
            provider.GetRequiredService<ILogger<IErpDestination>>(), provider.GetService<TimeProvider>() ?? TimeProvider.System));
        return services.AddHttpClient(ClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) =>
            {
                foreach (var inherited in handlers.OfType<ResilienceHandler>().ToArray())
                {
                    handlers.Remove(inherited);
                    inherited.Dispose();
                }
            })
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseCookies = false, UseProxy = false
            });
    }
}
