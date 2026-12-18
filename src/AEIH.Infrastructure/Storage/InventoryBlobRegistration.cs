using AEIH.Core.Integration;
using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AEIH.Infrastructure.Storage;

public static class InventoryBlobRegistration
{
    private const string DevelopmentConnection = "UseDevelopmentStorage=true";

    public static IServiceCollection AddInventoryBlobStorage(this IServiceCollection services, IConfigurationSection configuration)
    {
        var connectionString = configuration["ConnectionString"];
        var endpoint = configuration["ServiceUri"];
        var clientId = configuration["ManagedIdentityClientId"];
        var development = string.Equals(connectionString, DevelopmentConnection, StringComparison.OrdinalIgnoreCase);
        var hasEndpoint = !string.IsNullOrWhiteSpace(endpoint);
        if ((connectionString is not null && !development) || development == hasEndpoint)
        {
            throw new ArgumentException("Select either UseDevelopmentStorage=true or an Azure Blob service URI.", nameof(configuration));
        }

        Uri? serviceUri = null;
        if (!development && (!Uri.TryCreate(endpoint, UriKind.Absolute, out serviceUri) ||
            serviceUri.Scheme != Uri.UriSchemeHttps || serviceUri.Query != "" || serviceUri.UserInfo != "" ||
            serviceUri.Fragment != "" || serviceUri.AbsolutePath != "/"))
        {
            throw new ArgumentException("The Azure Blob service URI must be an HTTPS service endpoint without credentials.", nameof(configuration));
        }

        services.AddLogging();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(_ =>
        {
            // Use an API version supported by Azurite without relaxing its version checks.
            var options = development
                ? new BlobClientOptions(BlobClientOptions.ServiceVersion.V2025_07_05)
                : new BlobClientOptions();
            options.Retry.MaxRetries = 1;
            options.Retry.Delay = TimeSpan.FromMilliseconds(200);
            options.Retry.NetworkTimeout = TimeSpan.FromSeconds(5);

            if (development)
            {
                return new BlobServiceClient(DevelopmentConnection, options);
            }

            var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions
            {
                ManagedIdentityClientId = clientId,
                ExcludeEnvironmentCredential = true,
                ExcludeWorkloadIdentityCredential = true,
#pragma warning disable CS0618 // Disable the legacy cache as well as current developer credentials.
                ExcludeSharedTokenCacheCredential = true,
#pragma warning restore CS0618
                ExcludeVisualStudioCredential = true,
                ExcludeVisualStudioCodeCredential = true,
                ExcludeAzureCliCredential = true,
                ExcludeAzurePowerShellCredential = true,
                ExcludeAzureDeveloperCliCredential = true,
                ExcludeInteractiveBrowserCredential = true,
                ExcludeBrokerCredential = true
            });
            return new BlobServiceClient(serviceUri!, credential, options);
        });

        services.AddSingleton(provider => new InventoryBlobStorage(provider.GetRequiredService<BlobServiceClient>(), development));
        services.AddSingleton<IRawPayloadArchive>(provider => provider.GetRequiredService<InventoryBlobStorage>());
        services.AddSingleton<ICanonicalSnapshotStore>(provider => provider.GetRequiredService<InventoryBlobStorage>());
        services.AddSingleton<IVerifiedSnapshotReader, BlobVerifiedSnapshotReader>();
        services.AddSingleton<IIntegrationRunStore, BlobIntegrationRunStore>();
        services.AddSingleton<InventorySyncService>();
        return services;
    }
}
