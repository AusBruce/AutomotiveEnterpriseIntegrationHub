using AEIH.Core.Inventory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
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
                .Validate(options => options.RequestTimeout >= TimeSpan.FromMilliseconds(10)
                    && options.RequestTimeout <= options.TotalRequestTimeout
                    && options.TotalRequestTimeout <= TimeSpan.FromSeconds(30),
                    "Require 10 ms <= RequestTimeout <= TotalRequestTimeout <= 30 seconds.")
                .Validate(options => options.MaxRetryAttempts is >= 0 and <= 2 &&
                    options.RetryBaseDelay >= TimeSpan.Zero && options.RetryBaseDelay <= options.TotalRequestTimeout,
                    "MaxRetryAttempts must be 0–2, and RetryBaseDelay must fit within the total budget.")
                .Validate(options => options.CircuitMinimumThroughput >= 2 && options.CircuitFailureRatio is > 0 and <= 1 &&
                    options.CircuitSamplingDuration >= TimeSpan.FromMilliseconds(500) &&
                    options.CircuitBreakDuration >= TimeSpan.FromMilliseconds(500),
                    "The circuit requires at least two requests, a failure ratio in (0, 1], and sampling and break durations of at least 500 ms.")
                .Validate(options => options.AllowedLocations.All(location => !string.IsNullOrWhiteSpace(location)),
                    "Location allowlists cannot contain blank entries.")
                .ValidateOnStart();

            var client = services.AddHttpClient(partnerCode, client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigureAdditionalHttpMessageHandlers((handlers, _) =>
                {
                    // Remove inherited resilience handlers before adding the OEM pipeline.
                    for (var index = handlers.Count - 1; index >= 0; index--)
                    {
                        if (handlers[index] is ResilienceHandler inherited)
                        {
                            handlers.RemoveAt(index);
                            inherited.Dispose();
                        }
                    }
                })
                .RemoveAllLoggers()
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false
                })
                .AddHttpMessageHandler(provider => new OemRequestLogHandler(partnerCode,
                    provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<OemRequestLogHandler>>()));

            client.AddResilienceHandler("inventory", (pipeline, context) => OemHttpResilience.Configure(
                pipeline, context.GetOptions<OemInventoryOptions>(partnerCode),
                context.ServiceProvider.GetRequiredService<TimeProvider>()));
            client.AddHttpMessageHandler(provider => new OemHttpAttemptHandler(partnerCode,
                provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<OemHttpAttemptHandler>>()));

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
    public TimeSpan TotalRequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public int MaxRetryAttempts { get; set; } = 2;
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(250);
    public int CircuitMinimumThroughput { get; set; } = 5;
    public double CircuitFailureRatio { get; set; } = 0.5;
    public TimeSpan CircuitSamplingDuration { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan CircuitBreakDuration { get; set; } = TimeSpan.FromSeconds(30);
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
