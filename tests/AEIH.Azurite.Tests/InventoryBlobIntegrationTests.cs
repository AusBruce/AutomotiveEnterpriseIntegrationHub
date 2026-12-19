using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Inventory;
using AEIH.Infrastructure.Oem;
using AEIH.Infrastructure.Storage;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace AEIH.Azurite.Tests;

public partial class InventoryBlobIntegrationTests(ITestOutputHelper output)
{
    private const string Feed = """
        {"manufacturer":"OEM-A","inventory":[
          {"sku":"KEEP","warehouse":"MEL","stock":0},
          {"sku":"FILTER","warehouse":"SYD","stock":9},
          {"sku":"REJECT","warehouse":"MEL","stock":-2}
        ]}
        """;

    [Fact]
    public async Task PersistsAndInspectsRawSnapshotAndRunAndReplaysAcrossProviders()
    {
        var handler = new StubHandler(Feed);
        using var firstProvider = await OpenStorageAsync(handler);
        var request = NewRequest();
        var result = await Sync(firstProvider, request);
        using var secondProvider = await OpenStorageAsync(new StubHandler("{wrong"));
        var replay = await Sync(secondProvider, request with { CorrelationId = Guid.NewGuid() });

        Assert.Equal(result, replay);
        Assert.Equal("partially_succeeded", result.Code);
        Assert.Equal(new InventoryCounts(3, 1, 1, 1), result.Counts);
        Assert.Equal(request.CorrelationId, replay.CorrelationId);
        Assert.Equal(1, handler.Requests);

        var blobs = firstProvider.GetRequiredService<BlobServiceClient>();
        var raw = await GetArtifactAsync(blobs, "raw-payloads", result.SyncId!.Value);
        var canonical = await GetArtifactAsync(blobs, "canonical-snapshots", result.SyncId.Value);
        var manifest = await GetManifestAsync(blobs, request);
        var body = await raw.DownloadContentAsync();
        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Feed)));
        Assert.Equal(Encoding.UTF8.GetBytes(Feed), body.Value.Content.ToArray());
        Assert.Equal(checksum, body.Value.Details.Metadata["sha256"]);
        Assert.Equal("oem-a", body.Value.Details.Metadata["partner_code"]);
        Assert.Equal(result.SyncId.Value.ToString("D"), body.Value.Details.Metadata["sync_id"]);
        Assert.Equal(result.CorrelationId!.Value.ToString("D"), body.Value.Details.Metadata["correlation_id"]);
        Assert.False(string.IsNullOrWhiteSpace(body.Value.Details.Metadata["adapter_revision"]));
        var observedAt = DateTimeOffset.Parse(body.Value.Details.Metadata["observed_at_utc"]);
        Assert.Equal(TimeSpan.Zero, observedAt.Offset);

        var canonicalBytes = (await canonical.DownloadContentAsync()).Value;
        using var snapshot = JsonDocument.Parse(canonicalBytes.Content.ToMemory());
        Assert.Equal(1, snapshot.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(observedAt, snapshot.RootElement.GetProperty("observedAtUtc").GetDateTimeOffset());
        Assert.Equal(checksum, canonicalBytes.Details.Metadata["raw_sha256"]);
        var item = Assert.Single(snapshot.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("KEEP", item.GetProperty("sku").GetString());
        Assert.Equal(0, item.GetProperty("availableQuantity").GetInt32());

        using var runDocument = JsonDocument.Parse((await manifest.DownloadContentAsync()).Value.Content.ToMemory());
        var root = runDocument.RootElement;
        Assert.Equal("partially_succeeded", root.GetProperty("result").GetProperty("code").GetString());
        Assert.Equal(checksum, root.GetProperty("archive").GetProperty("sha256").GetString());
        Assert.Equal(canonicalBytes.Details.Metadata["sha256"], root.GetProperty("snapshot").GetProperty("sha256").GetString());
        Assert.DoesNotContain(request.IdempotencyKey, root.GetRawText(), StringComparison.Ordinal);
        foreach (var name in new[] { "raw-payloads", "canonical-snapshots", "integration-runs" })
        {
            var acl = await blobs.GetBlobContainerClient(name).GetAccessPolicyAsync();
            Assert.Equal(PublicAccessType.None, acl.Value.BlobPublicAccess);
        }
        output.WriteLine($"raw-payloads/{raw.Name} {body.Value.Content.ToMemory().Length} bytes SHA-256 {checksum}");
        output.WriteLine($"canonical-snapshots/{canonical.Name} {canonicalBytes.Content.ToMemory().Length} bytes, 1 accepted");
        output.WriteLine($"integration-runs/{manifest.Name} code={result.Code} counts={result.Counts}");
    }

    [Fact]
    public async Task ArchivesMalformedJsonAndRejectsTamperedRecoveryBytes()
    {
        using var provider = await OpenStorageAsync(new StubHandler("{broken"));
        var request = NewRequest();
        var result = await Sync(provider, request);
        Assert.Equal("invalid_upstream_payload", result.Code);
        var raw = await GetArtifactAsync(provider.GetRequiredService<BlobServiceClient>(), "raw-payloads", result.SyncId!.Value);
        var blob = (await raw.DownloadContentAsync()).Value;
        Assert.Equal("{broken", blob.Content.ToString());

        var identity = NewIdentity(NewRequest(), provider);
        var archive = provider.GetRequiredService<IRawPayloadArchive>();
        var attempt = Guid.NewGuid();
        var stored = await archive.WriteAsync(identity, attempt,
            new OemInventoryPayload(Encoding.UTF8.GetBytes("original"), DateTimeOffset.UtcNow, "application/json"),
            CancellationToken.None);
        var service = provider.GetRequiredService<BlobServiceClient>();
        var target = await GetArtifactAsync(service, "raw-payloads", identity.SyncId);
        var metadata = (await target.GetPropertiesAsync()).Value.Metadata;
        await target.UploadAsync(BinaryData.FromString("tampered"), new BlobUploadOptions { Metadata = metadata });
        var failure = await Assert.ThrowsAsync<IntegrationStorageException>(() =>
            archive.ReadAsync(identity, stored.Reference.AttemptId, CancellationToken.None));
        Assert.Contains("integrity", failure.Message, StringComparison.OrdinalIgnoreCase);
        output.WriteLine($"Malformed capture preserved in {raw.Name}, {blob.Content.ToMemory().Length} bytes. Tamper rejected.");
    }

    [Fact]
    public async Task ConcurrentProvidersObserveTheSameActiveClaim()
    {
        var handler = new StubHandler(Feed, hold: true);
        using var first = await OpenStorageAsync(handler);
        using var second = await OpenStorageAsync(new StubHandler("{wrong"));
        var request = NewRequest();
        var pending = Sync(first, request);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            var duplicate = await Sync(second, request with { CorrelationId = Guid.NewGuid() });
            Assert.Equal("sync_in_progress", duplicate.Code);
            Assert.Equal(request.CorrelationId, duplicate.CorrelationId);
        }
        finally
        {
            handler.Release.TrySetResult();
        }

        var completed = await pending;
        Assert.Equal(completed, await Sync(second, request));
        Assert.Equal(1, handler.Requests);
        output.WriteLine($"Concurrent claim and replay resolved to sync {completed.SyncId}.");
    }

    [Fact]
    public async Task ReusesUnreferencedArchiveAfterLeaseBreakAndFencesTheStaleWorker()
    {
        var handler = new StubHandler("{wrong");
        using var first = await OpenStorageAsync(handler);
        using var second = await OpenStorageAsync(handler);
        var request = NewRequest();
        var identity = NewIdentity(request, first);
        var store = first.GetRequiredService<IIntegrationRunStore>();
        var claim = await store.AcquireAsync(new IntegrationRun(identity, []), CancellationToken.None);
        await using var stale = Assert.IsAssignableFrom<IIntegrationRunLease>(claim.Lease);
        var attempt = Guid.NewGuid();
        await stale.SaveAsync(stale.Run with { Attempts = [attempt] }, CancellationToken.None);
        var interrupted = stale.Run;
        var archive = first.GetRequiredService<IRawPayloadArchive>();
        var original = await archive.WriteAsync(identity, attempt,
            new OemInventoryPayload(Encoding.UTF8.GetBytes(Feed), DateTimeOffset.UtcNow, "application/json"),
            CancellationToken.None);

        var manifest = await GetManifestAsync(first.GetRequiredService<BlobServiceClient>(), request);
        await manifest.GetBlobLeaseClient().BreakAsync(TimeSpan.Zero);
        var recovered = await Sync(second, request with { CorrelationId = Guid.NewGuid() });

        Assert.Equal("partially_succeeded", recovered.Code);
        Assert.Equal(identity.SyncId, recovered.SyncId);
        Assert.Equal(identity.CorrelationId, recovered.CorrelationId);
        Assert.Equal(0, handler.Requests);
        await Assert.ThrowsAsync<IntegrationStorageException>(() =>
            stale.SaveAsync(interrupted with { Archive = original.Reference }, CancellationToken.None));

        var body = (await manifest.DownloadContentAsync()).Value.Content;
        using var document = JsonDocument.Parse(body.ToMemory());
        Assert.Equal(original.Reference.Sha256, document.RootElement.GetProperty("archive").GetProperty("sha256").GetString());
        Assert.Equal(2, document.RootElement.GetProperty("attempts").GetArrayLength());
        var verified = await second.GetRequiredService<IVerifiedSnapshotReader>().ReadAsync(identity, default);
        Assert.NotEqual(verified.Archive.AttemptId, verified.Snapshot.AttemptId);
        Assert.Equal(original.Reference.ObservedAtUtc, verified.Snapshot.ObservedAtUtc);
        Assert.Equal("KEEP", Assert.Single(verified.Items).Sku);
        output.WriteLine($"Recovered {manifest.Name} from archived attempt {attempt}, stale write rejected.");
    }

    [Fact]
    public async Task ReusesCanonicalBlobWrittenBeforeTerminalManifestWasCommitted()
    {
        var handler = new StubHandler("{unexpected");
        using var first = await OpenStorageAsync(handler);
        var request = NewRequest();
        var identity = NewIdentity(request, first);
        var attempt = Guid.NewGuid();
        var claim = await first.GetRequiredService<IIntegrationRunStore>()
            .AcquireAsync(new IntegrationRun(identity, []), CancellationToken.None);
        CanonicalSnapshotReference stored;
        await using (var lease = Assert.IsAssignableFrom<IIntegrationRunLease>(claim.Lease))
        {
            await lease.SaveAsync(lease.Run with { Attempts = [attempt] }, CancellationToken.None);
            var archive = await first.GetRequiredService<IRawPayloadArchive>().WriteAsync(identity, attempt,
                new OemInventoryPayload(Encoding.UTF8.GetBytes(Feed), DateTimeOffset.UtcNow, "application/json"),
                CancellationToken.None);
            await lease.SaveAsync(lease.Run with { Archive = archive.Reference }, CancellationToken.None);
            var adapter = first.GetRequiredService<IOemInventoryAdapterResolver>().Resolve(request.PartnerCode);
            var mapped = adapter.Transform(archive.Payload, CancellationToken.None);
            var item = Assert.Single(mapped.Rows, row => row.Item is not null && !row.IsFiltered).Item!;
            var rejected = Assert.Single(mapped.Rows, row => row.Item is null);
            stored = await first.GetRequiredService<ICanonicalSnapshotStore>().WriteAsync(identity, attempt, archive.Reference,
                new CanonicalSnapshotWrite(archive.Reference.ObservedAtUtc, new InventoryCounts(3, 1, 1, 1),
                    [item], [new InventoryRejection(rejected.Index, rejected.WireErrors, rejected.ValidationErrors)]),
                CancellationToken.None);
        }

        using var second = await OpenStorageAsync(handler);
        var reader = second.GetRequiredService<IVerifiedSnapshotReader>();
        await Assert.ThrowsAsync<InvalidSnapshotException>(() => reader.ReadAsync(identity, default));

        var recovered = await Sync(second, request);
        Assert.Equal("partially_succeeded", recovered.Code);
        Assert.Equal(stored.Counts, recovered.Counts);
        var verified = await reader.ReadAsync(identity, default);
        Assert.Equal(stored, verified.Snapshot);
        Assert.Equal("KEEP", Assert.Single(verified.Items).Sku);
        Assert.Equal(0, handler.Requests);
        var blobs = second.GetRequiredService<BlobServiceClient>();
        var canonical = await GetArtifactAsync(blobs, "canonical-snapshots", identity.SyncId);
        Assert.Equal(stored.Sha256, (await canonical.GetPropertiesAsync()).Value.Metadata["sha256"]);
        output.WriteLine($"Recovered canonical-snapshots/{canonical.Name} without refetching or transforming.");
    }

    private static async Task<ServiceProvider> OpenStorageAsync(StubHandler handler, BlobServiceClient? isolated = null,
        BlobSupplierSettings? settings = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Oem:oem-a:Endpoint"] = "https://oem-a.example.test/inventory",
            ["Oem:oem-a:AllowedLocations:0"] = "MEL",
            ["Oem:oem-b:Endpoint"] = "https://oem-b.example.test/inventory",
            ["Storage:ConnectionString"] = "UseDevelopmentStorage=true"
        }).Build();
        var services = new ServiceCollection();
        services.AddOemInventoryAdapters(configuration.GetSection("Oem"));
        services.AddHttpClient("oem-a").ConfigurePrimaryHttpMessageHandler(() => handler);
        services.AddInventoryBlobStorage(configuration.GetSection("Storage"));
        if (isolated != null) services.AddSingleton(isolated);
        if (settings != null) services.AddSingleton(settings);
        var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<InventoryBlobStorage>().InitializeDevelopmentStorageAsync(CancellationToken.None);
        return provider;
    }

    private static InventorySyncRequest NewRequest() => new("oem-a", Guid.NewGuid().ToString("N"), Guid.NewGuid());

    private static IntegrationRunIdentity NewIdentity(InventorySyncRequest request, ServiceProvider provider)
    {
        var adapter = provider.GetRequiredService<IOemInventoryAdapterResolver>().Resolve(request.PartnerCode);
        return new IntegrationRunIdentity(request.PartnerCode, Hash(request.IdempotencyKey), Hash("{}"),
            Guid.NewGuid(), request.CorrelationId!.Value, DateTimeOffset.UtcNow, adapter.ContractRevision, adapter.RulesRevision);
    }

    private static string Hash(string input) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static Task<InventorySyncResult> Sync(ServiceProvider provider, InventorySyncRequest request) =>
        provider.GetRequiredService<InventorySyncService>().SyncAsync(request, CancellationToken.None);

    private static async Task<BlobClient> GetManifestAsync(BlobServiceClient service, InventorySyncRequest request)
    {
        var blob = service.GetBlobContainerClient("integration-runs").GetBlobClient($"oem-a/{Hash(request.IdempotencyKey)}.json");
        Assert.True((await blob.ExistsAsync()).Value);
        return blob;
    }

    private static async Task<BlobClient> GetArtifactAsync(BlobServiceClient service, string containerName, Guid syncId)
    {
        var container = service.GetBlobContainerClient(containerName);
        var names = new List<string>();
        await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, $"oem-a/{syncId:N}/",
            CancellationToken.None))
        {
            names.Add(blob.Name);
        }
        return container.GetBlobClient(Assert.Single(names));
    }

    private sealed class StubHandler(string body, bool hold = false) : HttpMessageHandler
    {
        private int _requests;
        public int Requests => Volatile.Read(ref _requests);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            Started.TrySetResult();
            if (hold)
            {
                await Release.Task.WaitAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
