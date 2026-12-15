using AEIH.Core.Inventory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AEIH.Infrastructure.Oem;

public static class OemInventoryRegistration
{
    public static IServiceCollection AddOemInventoryAdapters(this IServiceCollection services, IConfigurationSection configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        AddPartner("oem-a", "OEM-A", (client, options, clock) => new OemAInventoryAdapter(client, options, clock));
        AddPartner("oem-b", "OEM-B", (client, options, clock) => new OemBInventoryAdapter(client, options, clock));
        services.TryAddSingleton<IOemInventoryAdapterResolver, OemInventoryAdapterResolver>();
        return services;

        void AddPartner(
            string partnerCode,
            string defaultIdentity,
            Func<IHttpClientFactory, OemInventoryOptions, TimeProvider, IOemInventoryAdapter> createAdapter)
        {
            services.AddOptions<OemInventoryOptions>(partnerCode)
                .Configure(options => options.ExpectedIdentity = defaultIdentity)
                .Bind(configuration.GetSection(partnerCode))
                .Validate(options => options.Endpoint is { IsAbsoluteUri: true, Scheme: "https", UserInfo: "", Fragment: "" }
                    && !string.IsNullOrEmpty(options.Endpoint.Host),
                    "An absolute HTTPS endpoint without credentials or a fragment is required.")
                .Validate(options => !string.IsNullOrWhiteSpace(options.ExpectedIdentity),
                    "An expected source identity is required.")
                .Validate(options => options.RequestTimeout > TimeSpan.Zero && options.RequestTimeout <= TimeSpan.FromSeconds(30),
                    "RequestTimeout must be positive and at most 30 seconds.")
                .Validate(options => options.AllowedLocations.All(location => !string.IsNullOrWhiteSpace(location)),
                    "Location allowlists cannot contain blank entries.")
                .ValidateOnStart();

            services.AddHttpClient(partnerCode, client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false
                });

            services.AddSingleton<IOemInventoryAdapter>(provider => createAdapter(
                provider.GetRequiredService<IHttpClientFactory>(),
                provider.GetRequiredService<IOptionsMonitor<OemInventoryOptions>>().Get(partnerCode),
                provider.GetRequiredService<TimeProvider>()));
        }
    }
}

internal sealed class OemInventoryOptions
{
    public Uri? Endpoint { get; set; }
    public string ExpectedIdentity { get; set; } = "";
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(8);
    public string[] AllowedLocations { get; set; } = [];
}

internal sealed class OemInventoryAdapterResolver(IEnumerable<IOemInventoryAdapter> adapters) : IOemInventoryAdapterResolver
{
    private readonly Dictionary<string, IOemInventoryAdapter> _adapters =
        adapters.ToDictionary(adapter => adapter.PartnerCode, StringComparer.Ordinal);

    public IOemInventoryAdapter Resolve(string partnerCode)
    {
        ArgumentNullException.ThrowIfNull(partnerCode);
        var normalizedCode = partnerCode.Trim().ToLowerInvariant();
        return _adapters.TryGetValue(normalizedCode, out var adapter)
            ? adapter
            : throw new KeyNotFoundException("No inventory adapter is registered for the partner code.");
    }
}
