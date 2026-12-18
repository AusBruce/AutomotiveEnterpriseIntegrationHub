using System.Security.Cryptography;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Infrastructure.Erp;
using AEIH.Infrastructure.Storage;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AEIH.Azurite.Tests;

public partial class InventoryBlobIntegrationTests
{
    private readonly string _prefix = Guid.NewGuid().ToString("N")[..16] + "-";

    private sealed class IsolatedClient(string prefix, BlobClientOptions options)
        : BlobServiceClient("UseDevelopmentStorage=true", options)
    {
        public override BlobContainerClient GetBlobContainerClient(string name) =>
            base.GetBlobContainerClient(prefix + name);
    }

    private sealed class Faults : HttpPipelineSynchronousPolicy
    {
        public Action<Request>? Before { get; set; }
        public override void OnSendingRequest(HttpMessage message) => Before?.Invoke(message.Request);
    }

    private BlobServiceClient Client(Faults? faults = null)
    {
        var options = new BlobClientOptions(BlobClientOptions.ServiceVersion.V2025_07_05);
        options.Retry.MaxRetries = 0;
        if (faults != null) options.AddPolicy(faults, HttpPipelinePosition.PerCall);
        return new IsolatedClient(_prefix, options);
    }

    private static BlobDeliveryStore Store(BlobServiceClient client, TimeProvider? clock = null) =>
        new(client, clock ?? TimeProvider.System, NullLogger<BlobDeliveryStore>.Instance);

    private static BlobClient RecordBlob(BlobServiceClient client, Guid sync) =>
        client.GetBlobContainerClient("integration-deliveries").GetBlobClient($"mock-erp/oem-a/{sync:D}.json");

    private static async Task<DeliveryRecord> RecordAsync(BlobClient blob) =>
        (await blob.DownloadContentAsync()).Value.Content.ToObjectFromJson<DeliveryRecord>(BlobDeliveryStore.Json)!;

    private sealed class Spy : IErpDestination
    {
        public int Posts { get; private set; }
        public Func<IFrozenErpBatch, CancellationToken, Task> Inspect { get; set; } = (_, _) => Task.CompletedTask;
        public int Status { get; set; } = 200;
        public int DelaySeconds { get; init; } = 60;
        public IFrozenErpBatch Prepare(VerifiedInventorySnapshot snapshot, Guid deliveryId) =>
            new FrozenErpBatch(snapshot, deliveryId);

        public async Task<ErpResult> SubmitAsync(IFrozenErpBatch b, CancellationToken token)
        {
            Posts++;
            await Inspect(b, token);
            return Status switch
            {
                422 => new(ErpOutcome.PermanentRefusal, "validation_failed", Status),
                429 => new(ErpOutcome.TransientRefusal, "rate_limited", Status, DelaySeconds),
                503 => new(ErpOutcome.ConfirmationUnknown, "unconfirmed_response", Status, DelaySeconds),
                _ => new(ErpOutcome.Confirmed, "completed", 200, Receipt: new(b.DeliveryId, b.SyncId,
                    b.CorrelationId, b.PartnerCode, b.PayloadHash, "completed", b.Accepted, b.Accepted, 0, 0, 0,
                    DateTimeOffset.UtcNow))
            };
        }

        public int Lookups { get; private set; }
        public Func<IFrozenErpBatch, CancellationToken, Task<ErpResult>> Lookup { get; set; } =
            (_, _) => Task.FromResult(new ErpResult(ErpOutcome.ConfirmationUnknown, "lookup_unavailable", 503, 60));

        public Task<ErpResult> LookupAsync(IFrozenErpBatch batch, CancellationToken token)
        {
            Lookups++;
            return Lookup(batch, token);
        }
    }

    private static async Task<IntegrationRun> CommitAsync(ServiceProvider provider)
    {
        var request = NewRequest();
        await Sync(provider, request);
        return await DownloadRunAsync(await GetManifestAsync(provider.GetRequiredService<BlobServiceClient>(), request));
    }

    [Fact]
    public async Task TC01_TC03_TC04_BoundedRestartAfterCommitPreservesManifestAndExcludesIneligibleRuns()
    {
        var client = Client();
        var handler = new StubHandler(Feed);
        using var provider = await OpenStorageAsync(handler, client);
        var historic = await CommitAsync(provider);
        var enrolled = await CommitAsync(provider);
        using var empty = await OpenStorageAsync(new StubHandler("""{"manufacturer":"OEM-A","inventory":[]}"""), client);
        var current = await CommitAsync(empty);
        using var invalid = await OpenStorageAsync(new StubHandler(
            """{"manufacturer":"OEM-A","inventory":[{"sku":"BAD","warehouse":"MEL","stock":-1}]}"""), client);
        var failed = await CommitAsync(invalid);
        Assert.NotEqual(200, failed.Result!.StatusCode);
        var provisional = NewIdentity(NewRequest(), provider);
        await using (var claim = (await provider.GetRequiredService<IIntegrationRunStore>()
            .AcquireAsync(new IntegrationRun(provisional, []), default)).Lease) { }

        var manifest = client.GetBlobContainerClient("integration-runs")
            .GetBlobClient($"oem-a/{enrolled.Identity.IdempotencyKeyHash}.json");
        var tag = (await manifest.GetPropertiesAsync()).Value.ETag;
        var selection = new DeliverySelection(current.Identity.AcceptedAtUtc, new HashSet<Guid> { enrolled.Identity.SyncId });
        var faults = new Faults();
        var spy = new Spy();
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        faults.Before = request =>
        {
            if (request.Uri.Path.EndsWith($"{enrolled.Identity.SyncId:D}.json") && request.Method == RequestMethod.Put)
                throw new IOException("create unavailable");
        };
        await Assert.ThrowsAsync<IntegrationStorageException>(() =>
            new DeliveryProcessor(reader, Store(Client(faults)), spy, TimeProvider.System).ProcessAsync(enrolled.Identity, default));
        Assert.Equal(0, spy.Posts);

        var scan = new BlobDeliveryDiscovery(Client(), selection, 2);
        var processor = new DeliveryProcessor(reader, Store(Client()), spy, TimeProvider.System);
        string? cursor = null;
        var ids = new List<Guid>();
        var pages = 0;
        do
        {
            Assert.True(++pages <= 3);
            var page = await scan.ReadPageAsync(cursor, default);
            Assert.InRange(page.Runs.Count, 0, 2);
            cursor = page.Continuation;
            foreach (var run in page.Runs)
            {
                ids.Add(run.SyncId);
                await processor.ProcessAsync(run, default);
            }
        } while (cursor != null);

        Assert.Equal(new[] { enrolled.Identity.SyncId, current.Identity.SyncId }.Order(), ids.Order());
        Assert.False((await RecordBlob(client, historic.Identity.SyncId).ExistsAsync()).Value);
        var noItems = await RecordAsync(RecordBlob(client, current.Identity.SyncId));
        Assert.Equal(DeliveryState.NoItems, noItems.State);
        Assert.Null(noItems.Receipt);
        Assert.Null(noItems.Body);
        Assert.Equal(1, spy.Posts);
        Assert.Equal(enrolled.Identity, (await RecordAsync(RecordBlob(client, enrolled.Identity.SyncId))).Identity);
        Assert.Equal(tag, (await manifest.GetPropertiesAsync()).Value.ETag);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task TC02_TC05_RacingCreatorsReloadWinnerAndRejectStaleETag()
    {
        var client = Client();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var snapshot = await provider.GetRequiredService<IVerifiedSnapshotReader>().ReadAsync(run.Identity, default);
        var faults = new Faults();
        var contenders = new[] { Store(Client(faults)), Store(Client(faults)) };
        var claims = await Task.WhenAll(contenders.Select(x => x.AcquireAsync(DeliveryRecord.Create(snapshot), default)));
        var blob = RecordBlob(client, run.Identity.SyncId);
        var winner = await RecordAsync(blob);
        Assert.NotEqual(Guid.Empty, winner.DeliveryId);
        await using (var lease = Assert.Single(claims.OfType<IDeliveryLease>()))
        {
            Assert.Equal(winner, lease.Record);
            faults.Before = request =>
            {
                if (request.Method != RequestMethod.Put || !request.Headers.Contains("If-Match")) return;
                Assert.True(request.Headers.Contains("x-ms-lease-id"));
                request.Headers.SetValue("If-Match", "\"0xDEAD\"");
            };
            var failure = await Assert.ThrowsAsync<IntegrationStorageException>(() =>
                lease.SaveAsync(winner with { State = DeliveryState.FailedPermanent }, default));
            Assert.Equal(412, Assert.IsType<RequestFailedException>(failure.InnerException).Status);
        }
        await using var next = await Store(Client()).AcquireAsync(DeliveryRecord.Create(snapshot), default);
        Assert.Equal(winner, next!.Record);
        var names = new List<string>();
        await foreach (var item in blob.GetParentBlobContainerClient().GetBlobsAsync()) names.Add(item.Name);
        Assert.Equal(blob.Name, Assert.Single(names));
    }

    [Theory]
    [InlineData(200, DeliveryState.Delivered)]
    [InlineData(422, DeliveryState.FailedPermanent)]
    [InlineData(429, DeliveryState.RetryPending)]
    [InlineData(503, DeliveryState.ConfirmationUnknown)]
    public async Task TC03_TC07_TC09_InspectPrivateCheckpointBeforePostAndPersistOutcome(int status, DeliveryState expected)
    {
        var client = Client();
        var handler = new StubHandler(Feed.Replace("[", """[{"sku":"SECOND","warehouse":"MEL","stock":3},"""));
        using var provider = await OpenStorageAsync(handler, client);
        var run = await CommitAsync(provider);
        var blob = RecordBlob(client, run.Identity.SyncId);
        var spy = new Spy { Status = status };
        spy.Inspect = async (batch, token) =>
        {
            var record = await RecordAsync(blob);
            Assert.Equal(DeliveryState.InProgress, record.State);
            Assert.Equal(run.Snapshot, record.Snapshot);
            Assert.Equal(new InventoryCounts(4, 2, 1, 1), record.Snapshot.Counts);
            Assert.Equal("mock-erp-v1", record.MappingRevision);
            var container = blob.GetParentBlobContainerClient();
            Assert.Equal(PublicAccessType.None, (await container.GetAccessPolicyAsync(cancellationToken: token)).Value.BlobPublicAccess);
            var body = (await container.GetBlobClient(record.Body!.Reference).DownloadContentAsync(token)).Value.Content;
            Assert.Equal(batch.CopyBody(), body.ToArray());
            Assert.Equal(record.Body.Sha256, Convert.ToHexStringLower(SHA256.HashData(body.ToMemory().Span)));
            using var doc = JsonDocument.Parse(body.ToMemory());
            Assert.Equal(record.DeliveryId, doc.RootElement.GetProperty("deliveryId").GetGuid());
            Assert.Equal(record.Snapshot.ObservedAtUtc, doc.RootElement.GetProperty("observedAtUtc").GetDateTimeOffset());
            Assert.Equal(["SECOND", "KEEP"], doc.RootElement.GetProperty("items").EnumerateArray()
                .Select(row => row.GetProperty("sku").GetString()));
        };
        for (var i = 0; i < 2; i++)
            await new DeliveryProcessor(provider.GetRequiredService<IVerifiedSnapshotReader>(), Store(Client()),
                spy, TimeProvider.System).ProcessAsync(run.Identity, default);
        var final = await RecordAsync(blob);
        Assert.Equal(expected, final.State);
        Assert.Equal(status, final.StatusCode);
        Assert.Equal(1, final.Attempt);
        Assert.NotNull(final.StartedAtUtc);
        Assert.Equal(status == 200 ? 2 : (int?)null, final.Receipt?.Inserted);
        Assert.Equal(1, handler.Requests);
        Assert.Equal(1, spy.Posts);
        output.WriteLine($"{final.DeliveryId} {final.State} attempt {final.Attempt} SHA256 {final.Body!.Sha256}");
    }

    [Theory]
    [InlineData("restart")]
    [InlineData("tamper")]
    [InlineData("unavailable")]
    public async Task TC08_BodyUploadedButCheckpointLost(string fault)
    {
        var client = Client();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        var spy = new Spy();
        var blob = RecordBlob(client, run.Identity.SyncId);
        var faults = new Faults();
        faults.Before = request =>
        {
            if (request.Uri.Path.EndsWith(blob.Name) && request.Method == RequestMethod.Put &&
                request.Headers.Contains("x-ms-blob-type") && request.Headers.Contains("If-Match")) throw new IOException("checkpoint interrupted");
        };
        Task ProcessAsync() => new DeliveryProcessor(reader, Store(Client(faults)), spy, TimeProvider.System)
            .ProcessAsync(run.Identity, default);
        await Assert.ThrowsAsync<IntegrationStorageException>(ProcessAsync);
        var pending = await RecordAsync(blob);
        Assert.Null(pending.Body);
        Assert.Equal(0, spy.Posts);
        var body = blob.GetParentBlobContainerClient().GetBlobClient($"bodies/{pending.DeliveryId:D}.json");
        var original = (await body.DownloadContentAsync()).Value;
        if (fault == "tamper") await body.UploadAsync(BinaryData.FromString("changed"), true);
        faults.Before = request =>
        {
            if (fault == "unavailable" && request.Uri.Path.EndsWith(body.Name) && request.Method == RequestMethod.Get)
                throw new IOException("read interrupted");
        };
        if (fault == "restart")
        {
            spy.Inspect = (batch, _) =>
            {
                Assert.Equal(original.Content.ToArray(), batch.CopyBody());
                return Task.CompletedTask;
            };
            await ProcessAsync();
            Assert.Equal(original.Details.ETag, (await body.GetPropertiesAsync()).Value.ETag);
            Assert.Equal(1, spy.Posts);
        }
        else if (fault == "tamper")
        {
            await ProcessAsync();
            Assert.Equal(DeliveryState.FailedPermanent, (await RecordAsync(blob)).State);
            Assert.Equal(0, spy.Posts);
        }
        else
        {
            await Assert.ThrowsAsync<IntegrationStorageException>(ProcessAsync);
            Assert.Equal(pending, await RecordAsync(blob));
            Assert.Equal(0, spy.Posts);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TC06_TC10_StaleCompletionOrFailedStatusSaveCannotReplay(bool breakLease)
    {
        var client = Client();
        var handler = new StubHandler(Feed);
        using var provider = await OpenStorageAsync(handler, client);
        var run = await CommitAsync(provider);
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        var blob = RecordBlob(client, run.Identity.SyncId);
        var faults = new Faults();
        var spy = new Spy();
        var restart = new DeliveryProcessor(reader, Store(Client()), spy, TimeProvider.System);
        spy.Inspect = async (_, _) =>
        {
            if (breakLease)
            {
                await blob.GetBlobLeaseClient().BreakAsync(TimeSpan.Zero);
                await restart.ProcessAsync(run.Identity, default);
            }
            else
            {
                faults.Before = request =>
                {
                    if (request.Headers.Contains("If-Match")) throw new IOException("status unavailable");
                };
            }
        };
        await Assert.ThrowsAsync<IntegrationStorageException>(() =>
            new DeliveryProcessor(reader, Store(Client(faults)), spy, TimeProvider.System).ProcessAsync(run.Identity, default));
        var interrupted = await RecordAsync(blob);
        Assert.Equal(breakLease ? DeliveryState.ConfirmationUnknown : DeliveryState.InProgress, interrupted.State);
        await restart.ProcessAsync(run.Identity, default);
        await restart.ProcessAsync(run.Identity, default);
        var recovered = await RecordAsync(blob);
        Assert.Equal(DeliveryState.ConfirmationUnknown, recovered.State);
        Assert.Equal(interrupted.DeliveryId, recovered.DeliveryId);
        Assert.Null(recovered.Receipt);
        Assert.Equal(1, spy.Posts);
        Assert.Equal(1, handler.Requests);
    }

    [Theory]
    [InlineData("list")]
    [InlineData("read")]
    public async Task TC11_DisabledScanMakesNoRequestsAndEnabledScanDefersFaults(string fault)
    {
        var faults = new Faults();
        var client = Client(faults);
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var calls = 0;
        faults.Before = request =>
        {
            calls++;
            Assert.Equal(RequestMethod.Get, request.Method);
            if (fault == "list" || request.Uri.Path.EndsWith(".json"))
                throw new IOException("synthetic failure");
        };
        var disabled = new BlobDeliveryDiscovery(client, new(null, new HashSet<Guid>()));
        Assert.Empty((await disabled.ReadPageAsync(null, default)).Runs);
        Assert.Equal(0, calls);
        var scan = new BlobDeliveryDiscovery(client, new(null, new HashSet<Guid> { run.Identity.SyncId }));
        await Assert.ThrowsAsync<IntegrationStorageException>(() => scan.ReadPageAsync(null, default));
        Assert.Equal(fault == "list" ? 1 : 2, calls);
    }

    private sealed class RenewalClock : TimeProvider
    {
        private Action? _tick;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (period == TimeSpan.FromSeconds(20)) _tick = () => callback(state);
            return new Timer(callback, state, Timeout.Infinite, Timeout.Infinite);
        }

        public void Tick() => _tick!();
    }

    [Fact]
    public async Task TC06_FailedRenewalCancelsInFlightWorkAndFencesCompletion()
    {
        var client = Client();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        var blob = RecordBlob(client, run.Identity.SyncId);
        var clock = new RenewalClock();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var spy = new Spy
        {
            Inspect = async (_, token) =>
            {
                using var registration = token.Register(() => cancelled.TrySetResult());
                await blob.GetBlobLeaseClient().BreakAsync(TimeSpan.Zero);
                clock.Tick();
                await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        };
        var processor = new DeliveryProcessor(reader, Store(client, clock), spy, clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.ProcessAsync(run.Identity, default));
        Assert.Equal(DeliveryState.InProgress, (await RecordAsync(blob)).State);
        await processor.ProcessAsync(run.Identity, default);
        Assert.Equal(DeliveryState.ConfirmationUnknown, (await RecordAsync(blob)).State);
        Assert.Equal(1, spy.Posts);
    }

    [Fact]
    public async Task TC07_CorruptInProgressEvidenceIsNotOverwritten()
    {
        var client = Client();
        using var provider = await OpenStorageAsync(new StubHandler(Feed), client);
        var run = await CommitAsync(provider);
        var reader = provider.GetRequiredService<IVerifiedSnapshotReader>();
        var blob = RecordBlob(client, run.Identity.SyncId);
        var store = Store(client);
        var pending = DeliveryRecord.Create(await reader.ReadAsync(run.Identity, default));
        await using (var lease = await store.AcquireAsync(pending, default)) Assert.NotNull(lease);
        var corrupt = pending with { State = DeliveryState.InProgress };
        var tag = (await blob.UploadAsync(BinaryData.FromObjectAsJson(corrupt, BlobDeliveryStore.Json), true)).Value.ETag;
        var spy = new Spy();
        await Assert.ThrowsAsync<IntegrationStorageException>(() =>
            new DeliveryProcessor(reader, store, spy, TimeProvider.System).ProcessAsync(run.Identity, default));
        Assert.Equal(tag, (await blob.GetPropertiesAsync()).Value.ETag);
        Assert.Equal(0, spy.Posts);
    }
}
