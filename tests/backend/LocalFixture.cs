// Test-only, compiled in a disposable copy or the external rehearsal adapter. No production switches or routes.
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

internal static class LocalFixture
{
    private static string Setting(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException(name);

    public static async Task ConfigureAsync(IServiceCollection services)
    {
        // Keep ApiAccess, token validation and role checks. Replace only remote key discovery.
        var metadata = new OpenIdConnectConfiguration();
        metadata.SigningKeys.Add(new SymmetricSecurityKey(Convert.FromBase64String(Setting("FixtureSigningKey"))));
        services.Configure<JwtBearerOptions>("Bearer", options =>
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata));

        var pin = Setting("FixturePin");
        foreach (var name in new[] { "oem-a", "oem-b", "mock-erp" })
        {
            services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler((handler, _) =>
            {
                var sockets = (SocketsHttpHandler)handler;
                sockets.UseProxy = false;
                sockets.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    certificate?.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256) == pin;
            });
        }

        var options = new BlobClientOptions(BlobClientOptions.ServiceVersion.V2025_07_05);
        options.Retry.MaxRetries = 1;
        options.Retry.Delay = TimeSpan.FromMilliseconds(200);
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(5);
        options.AddPolicy(new ArtifactTrace(), HttpPipelinePosition.PerCall);
        var endpoint = new Uri($"http://127.0.0.1:{int.Parse(Setting("FixturePort"))}/acceptance");
        var blobs = new BlobServiceClient(endpoint, new StorageSharedKeyCredential("acceptance", Setting("FixtureBlobKey")), options);
        foreach (var container in new[] { "integration-runs", "raw-payloads", "canonical-snapshots" })
            await blobs.GetBlobContainerClient(container).CreateIfNotExistsAsync();
        services.AddSingleton(blobs);
        services.AddSingleton<TimeProvider>(new ScanClock());
    }

    private sealed class ArtifactTrace : HttpPipelineSynchronousPolicy
    {
        public override void OnReceivedResponse(HttpMessage message)
        {
            var path = message.Request.Uri.ToUri().AbsolutePath;
            if (message.Response.Status == 201 && path.EndsWith(".json", StringComparison.Ordinal))
                File.AppendAllText(Setting("FixtureTrace"), path + Environment.NewLine);
        }
    }

    // Shorten the worker's idle poll only. Preserve UTC, elapsed time and recovery delays.
    private sealed class ScanClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state,
                dueTime == TimeSpan.FromSeconds(30) && period == Timeout.InfiniteTimeSpan
                    ? TimeSpan.FromMilliseconds(400) : dueTime, period);
    }
}
