using System.Text;
using AEIH.Core.Integration;
using AEIH.Core.Inventory;

namespace AEIH.Tests.Integration;

public class InventorySyncServiceTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid OriginalCorrelation = Guid.Parse("45480320-3797-455f-81c5-5d16f8f266ae");
    private static readonly InventorySyncRequest Request = new("OEM-A", "test:sync-01", OriginalCorrelation);

    [Fact]
    public async Task Sync_PersistsPartialResultAndReplaysItWithOriginalCorrelation()
    {
        var storage = new TestStorage();
        var adapter = new TestAdapter(storage);
        var service = NewService(storage, adapter);

        var first = await service.SyncAsync(Request, CancellationToken.None);
        var replay = await service.SyncAsync(Request with { CorrelationId = Guid.NewGuid() }, CancellationToken.None);

        Assert.Equal(200, first.StatusCode);
        Assert.Equal("partially_succeeded", first.Code);
        Assert.Equal(new InventoryCounts(3, 1, 1, 1), first.Counts);
        Assert.Equal(OriginalCorrelation, first.CorrelationId);
        Assert.Equal(first, replay);
        Assert.Equal(1, adapter.Fetches);
        Assert.Equal(1, adapter.Transforms);
        Assert.Equal("KEEP", Assert.Single(storage.WrittenSnapshot!.Items).Sku);
        Assert.Equal(ObservedAt, storage.WrittenSnapshot.ObservedAtUtc);
        Assert.Single(storage.WrittenSnapshot.Rejections);
        Assert.Equal(new[] { "claim", "archive", "transform", "snapshot", "terminal" }, storage.Events);
    }

    [Fact]
    public async Task Sync_ArchivesTheOriginalMalformedBodyBeforePersistingTerminalFailure()
    {
        var storage = new TestStorage();
        var adapter = new TestAdapter(storage) { Malformed = true };
        var service = NewService(storage, adapter);

        var first = await service.SyncAsync(Request, CancellationToken.None);
        var replay = await service.SyncAsync(Request with { CorrelationId = Guid.NewGuid() }, CancellationToken.None);

        Assert.Equal(502, first.StatusCode);
        Assert.Equal("invalid_upstream_payload", first.Code);
        Assert.Equal(first, replay);
        Assert.Equal("{broken", Encoding.UTF8.GetString(Assert.Single(storage.Raw).Value.Payload.Body.Span));
        Assert.Empty(storage.Canonical);
        Assert.Equal(1, adapter.Fetches);
        Assert.Equal(new[] { "claim", "archive", "transform", "terminal" }, storage.Events);
    }

    [Theory]
    [InlineData("archive", 1, 1)]
    [InlineData("snapshot", 1, 1)]
    [InlineData("terminal", 1, 1)]
    public async Task Sync_RecoversAfterAWriteWasCommittedButItsAcknowledgementWasLost(
        string lostAcknowledgement, int fetches, int transforms)
    {
        var storage = new TestStorage { AmbiguousWrite = lostAcknowledgement };
        var adapter = new TestAdapter(storage);
        var service = NewService(storage, adapter);

        var uncertainty = await service.SyncAsync(Request, CancellationToken.None);
        var recovery = await service.SyncAsync(Request with { CorrelationId = Guid.NewGuid() }, CancellationToken.None);

        Assert.Equal(503, uncertainty.StatusCode);
        Assert.Equal("storage_unavailable", uncertainty.Code);
        Assert.Equal(200, recovery.StatusCode);
        Assert.Equal(OriginalCorrelation, recovery.CorrelationId);
        Assert.Equal(uncertainty.SyncId, recovery.SyncId);
        Assert.Equal(fetches, adapter.Fetches);
        Assert.Equal(transforms, adapter.Transforms);
        Assert.Single(storage.Raw);
        Assert.Single(storage.Canonical);
    }

    [Fact]
    public async Task Sync_FailsClosedWhenCanonicalStorageFailsBeforeWriting()
    {
        var storage = new TestStorage { FailSnapshot = true };
        var adapter = new TestAdapter(storage);
        var service = NewService(storage, adapter);

        var failure = await service.SyncAsync(Request, CancellationToken.None);

        Assert.Equal(503, failure.StatusCode);
        Assert.Null(storage.Run!.Result);
        Assert.Single(storage.Raw);
        Assert.Empty(storage.Canonical);

        storage.FailSnapshot = false;
        var recovery = await service.SyncAsync(Request, CancellationToken.None);

        Assert.Equal(200, recovery.StatusCode);
        Assert.Equal(1, adapter.Fetches);
        Assert.Equal(2, adapter.Transforms);
    }

    [Fact]
    public async Task Sync_ReportsConcurrentDuplicateThenReplaysCompletedRun()
    {
        var storage = new TestStorage();
        var adapter = new TestAdapter(storage) { HoldFetch = true };
        var service = NewService(storage, adapter);

        var pending = service.SyncAsync(Request, CancellationToken.None);
        await adapter.FetchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var duplicate = await service.SyncAsync(Request with { CorrelationId = Guid.NewGuid() }, CancellationToken.None);
            Assert.Equal(409, duplicate.StatusCode);
            Assert.Equal("sync_in_progress", duplicate.Code);
            Assert.Equal(OriginalCorrelation, duplicate.CorrelationId);
            Assert.True(duplicate.RetryAfterSeconds > 0);
        }
        finally
        {
            adapter.ReleaseFetch.TrySetResult();
        }

        var completed = await pending;
        Assert.Equal(completed, await service.SyncAsync(Request, CancellationToken.None));
        Assert.Equal(1, adapter.Fetches);
    }

    [Fact]
    public async Task Sync_RejectsInvalidRequestsAndUnknownPartnersWithoutClaimingRuns()
    {
        var storage = new TestStorage();
        var service = NewService(storage, new TestAdapter(storage));
        Assert.Equal("invalid_request",
            (await service.SyncAsync(Request with { IdempotencyKey = "contains spaces" }, CancellationToken.None)).Code);
        Assert.Equal("partner_not_found",
            (await service.SyncAsync(Request with { PartnerCode = "oem-z" }, CancellationToken.None)).Code);
        Assert.Null(storage.Run);
    }

    [Fact]
    public async Task Sync_ReportsFingerprintConflictWithoutReplacingTheOriginalOutcome()
    {
        var storage = new TestStorage();
        var adapter = new TestAdapter(storage);
        var service = NewService(storage, adapter);
        var original = await service.SyncAsync(Request, CancellationToken.None);
        storage.Run = storage.Run! with { Identity = storage.Run.Identity with { RequestFingerprint = "previous-semantics" } };

        var conflict = await service.SyncAsync(Request with { CorrelationId = Guid.NewGuid() }, CancellationToken.None);

        Assert.Equal(409, conflict.StatusCode);
        Assert.Equal("idempotency_conflict", conflict.Code);
        Assert.Equal(OriginalCorrelation, conflict.CorrelationId);
        Assert.Equal(original, storage.Run.Result);
        Assert.Equal(1, adapter.Fetches);
    }

    [Fact]
    public async Task Sync_PersistsAllRejectedCountsAsTerminalInvalidPayload()
    {
        var storage = new TestStorage();
        var adapter = new TestAdapter(storage) { AllRejected = true };
        var service = NewService(storage, adapter);

        var failure = await service.SyncAsync(Request, CancellationToken.None);

        Assert.Equal("invalid_upstream_payload", failure.Code);
        Assert.Equal(new InventoryCounts(1, 0, 0, 1), failure.Counts);
        Assert.Single(storage.Run!.Rejections!);
        Assert.Empty(storage.Canonical);
    }

    private static InventorySyncService NewService(TestStorage storage, TestAdapter adapter) =>
        new(adapter, storage, storage, storage, TimeProvider.System);

    private sealed class TestAdapter(TestStorage storage) : IOemInventoryAdapter, IOemInventoryAdapterResolver
    {
        public string PartnerCode => "oem-a";
        public string ContractRevision => "test-v1";
        public string RulesRevision => "test-rules";
        public bool Malformed { get; init; }
        public bool HoldFetch { get; init; }
        public bool AllRejected { get; init; }
        public int Fetches { get; private set; }
        public int Transforms { get; private set; }
        public TaskCompletionSource FetchStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFetch { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IOemInventoryAdapter Resolve(string partnerCode) =>
            partnerCode == PartnerCode ? this : throw new KeyNotFoundException();

        public async Task<OemInventoryPayload> FetchAsync(CancellationToken cancellationToken)
        {
            Fetches++;
            FetchStarted.TrySetResult();
            if (HoldFetch)
            {
                await ReleaseFetch.Task.WaitAsync(cancellationToken);
            }

            return new OemInventoryPayload(Encoding.UTF8.GetBytes(Malformed ? "{broken" : "{}"), ObservedAt, "application/json");
        }

        public OemInventorySnapshot Transform(OemInventoryPayload payload, CancellationToken cancellationToken)
        {
            Assert.Single(storage.Raw);
            Assert.NotNull(storage.Run!.Archive);
            Assert.Equal(ObservedAt, payload.ObservedAtUtc);
            Transforms++;
            storage.Events.Add("transform");
            if (Malformed)
            {
                throw new OemInventoryException(OemFailureKind.InvalidPayload, "Malformed JSON.");
            }

            var rejected = new OemInventoryRowResult(AllRejected ? 0 : 2, null,
                [new OemWireError("stock", OemWireErrorCode.MissingRequiredValue)], [], false);
            return new OemInventorySnapshot(payload.ObservedAtUtc, AllRejected ? [rejected] :
            [
                new(0, Item("KEEP"), [], [], false),
                new(1, Item("FILTER"), [], [], true),
                rejected
            ]);
        }

        private static InventoryItem Item(string sku) => InventoryValidator.ValidateRow(
            new InventoryItemInput("oem-a", sku, "MEL", 2, null, null, null, null)).Item!;
    }

    private sealed class TestStorage : IIntegrationRunStore, IRawPayloadArchive, ICanonicalSnapshotStore
    {
        private bool _leased;
        public IntegrationRun? Run { get; set; }
        public Dictionary<Guid, ArchivedOemPayload> Raw { get; } = new();
        public Dictionary<Guid, CanonicalSnapshotReference> Canonical { get; } = new();
        public List<string> Events { get; } = [];
        public CanonicalSnapshotWrite? WrittenSnapshot { get; private set; }
        public string? AmbiguousWrite { get; set; }
        public bool FailSnapshot { get; set; }

        public Task<IntegrationRunClaim> AcquireAsync(IntegrationRun candidate, CancellationToken cancellationToken)
        {
            Run ??= candidate;
            if (Run.Identity.RequestFingerprint != candidate.Identity.RequestFingerprint)
            {
                return Task.FromResult(new IntegrationRunClaim(IntegrationClaimStatus.Conflict, Run, null));
            }
            if (Run.Result is not null)
            {
                return Task.FromResult(new IntegrationRunClaim(IntegrationClaimStatus.Replay, Run, null));
            }
            if (_leased)
            {
                return Task.FromResult(new IntegrationRunClaim(IntegrationClaimStatus.InProgress, Run, null));
            }

            _leased = true;
            Events.Add("claim");
            return Task.FromResult(new IntegrationRunClaim(IntegrationClaimStatus.Acquired, Run, new Lease(this)));
        }

        public Task<ArchivedOemPayload?> ReadAsync(IntegrationRunIdentity identity, Guid attemptId, CancellationToken cancellationToken) =>
            Task.FromResult(Raw.GetValueOrDefault(attemptId));

        public Task<ArchivedOemPayload> WriteAsync(IntegrationRunIdentity identity, Guid attemptId, OemInventoryPayload payload,
            CancellationToken cancellationToken)
        {
            var archived = new ArchivedOemPayload(new RawPayloadReference(attemptId, "raw-hash", payload.ObservedAtUtc), payload);
            Raw.Add(attemptId, archived);
            Events.Add("archive");
            MaybeLoseAcknowledgement("archive");
            return Task.FromResult(archived);
        }

        public Task<CanonicalSnapshotReference?> ReadAsync(IntegrationRunIdentity identity, Guid attemptId,
            RawPayloadReference raw, CancellationToken cancellationToken) => Task.FromResult(Canonical.GetValueOrDefault(attemptId));

        public Task<CanonicalSnapshotReference> WriteAsync(IntegrationRunIdentity identity, Guid attemptId,
            RawPayloadReference raw, CanonicalSnapshotWrite snapshot, CancellationToken cancellationToken)
        {
            Assert.NotNull(Run!.Archive);
            if (FailSnapshot)
            {
                throw new IntegrationStorageException("Could not persist snapshot.");
            }

            var reference = new CanonicalSnapshotReference(attemptId, "canonical-hash", raw.Sha256, snapshot.ObservedAtUtc, snapshot.Counts);
            Canonical.Add(attemptId, reference);
            WrittenSnapshot = snapshot;
            Events.Add("snapshot");
            MaybeLoseAcknowledgement("snapshot");
            return Task.FromResult(reference);
        }

        private void MaybeLoseAcknowledgement(string operation)
        {
            if (AmbiguousWrite == operation)
            {
                AmbiguousWrite = null;
                throw new IntegrationStorageException("Storage acknowledgement was lost.");
            }
        }

        private sealed class Lease(TestStorage storage) : IIntegrationRunLease
        {
            public IntegrationRun Run => storage.Run!;
            public CancellationToken Lost => CancellationToken.None;

            public Task SaveAsync(IntegrationRun run, CancellationToken cancellationToken)
            {
                storage.Run = run;
                if (run.Result is not null)
                {
                    storage.Events.Add("terminal");
                    storage.MaybeLoseAcknowledgement("terminal");
                }
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync()
            {
                storage._leased = false;
                return ValueTask.CompletedTask;
            }
        }
    }
}
