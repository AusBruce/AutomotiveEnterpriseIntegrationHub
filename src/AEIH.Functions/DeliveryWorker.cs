using System.Globalization;
using AEIH.Core.Integration;
using AEIH.Infrastructure.Erp;
using AEIH.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AEIH.Functions;

public static class DeliveryRegistration
{
    public static void AddLocalDelivery(this IServiceCollection services, IConfiguration configuration, bool development)
    {
        if (!configuration.GetValue<bool>("ErpDelivery:Enabled")) return;
        if (!development || !string.IsNullOrEmpty(configuration["WEBSITE_SITE_NAME"]) ||
            !string.IsNullOrEmpty(configuration["WEBSITE_INSTANCE_ID"]) ||
            configuration["Storage:ConnectionString"] != "UseDevelopmentStorage=true")
            throw new ArgumentException("ERP delivery is limited to local development with Azurite.");

        DateTimeOffset? cutover = null;
        if (configuration["ErpDelivery:CutoverUtc"] is { } text)
        {
            if (!DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
                throw new ArgumentException("Use a UTC acceptance cutover ending in Z.");
            cutover = instant;
        }

        var enrolled = new HashSet<Guid>();
        if (configuration["ErpDelivery:SyncIds"] is { } ids)
        {
            foreach (var value in ids.Split(',', StringSplitOptions.TrimEntries))
            {
                if (!Guid.TryParseExact(value, "D", out var syncId) || syncId == Guid.Empty)
                    throw new ArgumentException("Use comma-separated nonzero sync UUIDs.");
                enrolled.Add(syncId);
            }
        }
        if (cutover == null && enrolled.Count == 0)
            throw new ArgumentException("Explicitly enroll sync IDs or set an acceptance cutover.");

        services.AddErpDestination(configuration.GetSection("ErpDestination"));
        services.AddSingleton(new DeliverySelection(cutover, enrolled));
        services.AddSingleton<IDeliveryDiscovery, BlobDeliveryDiscovery>();
        services.AddScoped<IDeliveryStore, BlobDeliveryStore>();
        services.AddSingleton<ErpRecoveryPolicy>();
        services.AddScoped<DeliveryProcessor>();
        services.AddHostedService<DeliveryWorker>();
    }
}

public sealed class DeliveryWorker(IDeliveryDiscovery discovery, IServiceScopeFactory scopes,
    TimeProvider clock, ILogger<DeliveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? continuation = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            continuation = await ScanAsync(continuation, stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(30), clock, stoppingToken);
        }
    }

    public async Task<string?> ScanAsync(string? continuation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        DeliveryPage page;
        try
        {
            page = await discovery.ReadPageAsync(continuation, token);
        }
        catch (IntegrationStorageException)
        {
            token.ThrowIfCancellationRequested();
            logger.LogWarning("ERP discovery deferred due to storage failure.");
            return continuation;
        }

        foreach (var run in page.Runs)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<DeliveryProcessor>();
                await processor.ProcessAsync(run, token);
            }
            catch (Exception e) when (e is InvalidSnapshotException or IntegrationStorageException or OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                logger.LogWarning("ERP delivery deferred for partner {PartnerCode} sync {SyncId} correlation " +
                    "{CorrelationId} reason {Reason}", run.PartnerCode, run.SyncId, run.CorrelationId, e.GetType().Name);
            }
        }
        return page.Continuation;
    }
}
