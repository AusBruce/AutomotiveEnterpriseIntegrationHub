using System.Text.Json;
using System.Text.Json.Serialization;
using AEIH.Core.Integration;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Logging;

namespace AEIH.Infrastructure.Storage;

public sealed class BlobDeliveryStore(BlobServiceClient service, TimeProvider clock, ILogger<BlobDeliveryStore> logger)
    : IDeliveryStore
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter<DeliveryState>(JsonNamingPolicy.SnakeCaseLower, false) }
    };

    public Task<IDeliveryLease?> AcquireAsync(DeliveryRecord candidate, CancellationToken cancellationToken) =>
        AcquireAsync(candidate, true, cancellationToken);

    public Task<IDeliveryLease?> AcquireExistingAsync(DeliveryRecord candidate, CancellationToken cancellationToken) =>
        AcquireAsync(candidate, false, cancellationToken);

    private async Task<IDeliveryLease?> AcquireAsync(DeliveryRecord candidate, bool automatic, CancellationToken cancellationToken)
    {
        var identity = candidate.Identity;
        var container = service.GetBlobContainerClient("integration-deliveries");
        var blob = container.GetBlobClient($"mock-erp/{identity.PartnerCode}/{identity.SyncId:D}.json");
        try
        {
            if (automatic)
                await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
            var policy = await container.GetAccessPolicyAsync(cancellationToken: cancellationToken);
            if (policy.Value.BlobPublicAccess != PublicAccessType.None)
                throw new IntegrationStorageException("Delivery storage must be private.");

            var stored = await InventoryBlobData.ReadAsync(blob, cancellationToken);
            if (stored == null)
            {
                if (!automatic) return null;
                await InventoryBlobData.TryCreateAsync(blob, BinaryData.FromObjectAsJson(candidate, Json),
                    "application/json", null, cancellationToken);
                stored = await InventoryBlobData.ReadAsync(blob, cancellationToken);
            }
            var current = Verify(stored, candidate);
            if (automatic && (current.State is DeliveryState.NoItems or DeliveryState.Delivered or DeliveryState.FailedPermanent ||
                current.Quarantined || current.State != DeliveryState.InProgress &&
                (!current.AutoEnabled || current.NextEligibleAtUtc > clock.GetUtcNow()))) return null;

            var lease = blob.GetBlobLeaseClient(Guid.NewGuid().ToString("D"));
            try
            {
                await lease.AcquireAsync(RenewableBlobLease.Duration,
                    new RequestConditions { IfMatch = stored!.Details.ETag }, cancellationToken);
            }
            catch (RequestFailedException e) when (e.ErrorCode is
                "LeaseAlreadyPresent" or "LeaseIsBreakingAndCannotBeAcquired" or "ConditionNotMet")
            {
                return null;
            }

            var ownership = new RenewableBlobLease(lease, identity, clock, logger);
            try
            {
                var owned = await blob.DownloadContentAsync(new BlobDownloadOptions
                {
                    Conditions = new BlobRequestConditions { LeaseId = lease.LeaseId, IfMatch = stored.Details.ETag }
                }, cancellationToken);
                var reread = Verify(owned.Value, candidate);
                if (!owned.Value.Content.ToMemory().Span.SequenceEqual(stored.Content.ToMemory().Span))
                    throw new IntegrationStorageException("Delivery changed during acquisition.");
                return new DeliveryLease(blob, ownership, reread, owned.Value.Details.ETag, logger);
            }
            catch
            {
                await ownership.DisposeAsync();
                throw;
            }
        }
        catch (Exception e) when (InventoryBlobData.IsStorageFailure(e, cancellationToken) || e is JsonException)
        {
            throw new IntegrationStorageException("Could not acquire delivery.", e);
        }
    }

    internal static DeliveryRecord Verify(BlobDownloadResult? stored, DeliveryRecord candidate)
    {
        var record = stored?.Content.ToObjectFromJson<DeliveryRecord>(Json);
        if (record == null || record.DeliveryId == Guid.Empty || record.Destination != candidate.Destination ||
            record.Identity != candidate.Identity || record.Snapshot != candidate.Snapshot ||
            record.MappingRevision != candidate.MappingRevision)
            throw new IntegrationStorageException("Delivery evidence is inconsistent.");
        if (record.State is not (DeliveryState.InProgress or DeliveryState.ConfirmationUnknown or DeliveryState.RetryPending))
            return record;

        // 009F checkpointed only a single POST and had no cycle counters.
        if (record.AutomaticCycles == 0 && record.Attempt == 1 && record.CycleAttempt == 0 && record.PostAttempts == 0)
        {
            record = record with { AutomaticCycles = 1, CycleAttempt = 1, PostAttempts = 1 };
            // Legacy uncertain responses stored the delay but no response timestamp. Allow the full
            // five-second POST budget before starting the server's requested delay.
            if (record.NextEligibleAtUtc == null && record.RetryAfterSeconds is > 0 && record.StartedAtUtc is { } start)
            {
                var wait = TimeSpan.FromSeconds(record.RetryAfterSeconds.Value + 5d);
                if (start > DateTimeOffset.MaxValue - wait)
                    throw new IntegrationStorageException("Invalid delivery deadline.");
                record = record with { NextEligibleAtUtc = start + wait };
            }
        }
        if (candidate.State != DeliveryState.Pending || record.AutomaticCycles is < 1 or > 3 ||
             record.CycleAttempt is < 1 or > 3 || record.PostAttempts < 1 || record.PostAttempts > record.Attempt ||
             record.Attempt < record.AutomaticCycles || record.Attempt > (record.AutomaticCycles + (record.Grants?.Count ?? 0)) * 3 ||
             record.Grants?.Any(g => g?.Request == null) == true ||
             record.StartedAtUtc is not { } started || started == default || started.Offset != TimeSpan.Zero ||
             record.Body?.Reference != BodyName(record.DeliveryId) ||
             record.Body.Sha256 is not { Length: 64 } digest || !digest.All(char.IsAsciiHexDigitLower) ||
             record.Receipt != null || record.State == DeliveryState.InProgress && (record.StatusCode != null || record.Code != null ||
             record.RetryAfterSeconds != null || record.NextEligibleAtUtc != null))
            throw new IntegrationStorageException("Incomplete delivery attempt evidence.");
        return record;
    }

    private static string BodyName(Guid id) => $"bodies/{id:D}.json";

    private sealed class DeliveryLease(BlobClient blob, RenewableBlobLease ownership, DeliveryRecord record, ETag tag, ILogger logger)
        : IDeliveryLease
    {
        private ETag _etag = tag;
        public DeliveryRecord Record { get; private set; } = record;
        public CancellationToken Lost => ownership.Lost;
        private BlobRequestConditions Conditions => new() { IfMatch = _etag, LeaseId = ownership.LeaseId };

        public async Task ReloadAsync(CancellationToken cancellationToken)
        {
            Lost.ThrowIfCancellationRequested();
            try
            {
                var stored = await blob.DownloadContentAsync(new BlobDownloadOptions { Conditions = Conditions },
                    cancellationToken);
                Record = Verify(stored.Value, Record with { State = DeliveryState.Pending });
            }
            catch (Exception e) when (InventoryBlobData.IsStorageFailure(e, cancellationToken) || e is JsonException)
            {
                throw new IntegrationStorageException("Could not reload delivery under ownership.", e);
            }
        }

        public async Task<DeliveryBody> FreezeAsync(IFrozenErpBatch batch, CancellationToken cancellationToken)
        {
            Lost.ThrowIfCancellationRequested();
            if (batch.DeliveryId != Record.DeliveryId)
                throw new IntegrationStorageException("Cannot freeze this delivery.");
            try
            {
                await blob.GetPropertiesAsync(Conditions, cancellationToken);
                var artifact = blob.GetParentBlobContainerClient().GetBlobClient(BodyName(Record.DeliveryId));
                var bytes = batch.CopyBody();
                if (Record.State == DeliveryState.Pending)
                    await InventoryBlobData.TryCreateAsync(artifact, new BinaryData(bytes), "application/json", null,
                        cancellationToken);
                else if (Record.Body != new DeliveryBody(artifact.Name, batch.PayloadHash))
                    throw new InvalidFrozenBodyException();
                // The adapter accepts only its own descriptor. Reuse it only on byte-for-byte equality.
                var stored = await InventoryBlobData.ReadAsync(artifact, cancellationToken);
                if (stored == null || InventoryBlobData.Sha256(stored.Content.ToMemory().Span) != batch.PayloadHash ||
                    !stored.Content.ToMemory().Span.SequenceEqual(bytes))
                    throw new InvalidFrozenBodyException();
                return new(artifact.Name, batch.PayloadHash);
            }
            catch (Exception e) when (InventoryBlobData.IsStorageFailure(e, cancellationToken))
            {
                throw new IntegrationStorageException("Could not verify delivery ownership.", e);
            }
        }

        public async Task SaveAsync(DeliveryRecord next, CancellationToken cancellationToken)
        {
            Lost.ThrowIfCancellationRequested();
            if (next.DeliveryId != Record.DeliveryId || next.Identity != Record.Identity ||
                next.Snapshot != Record.Snapshot || next.MappingRevision != Record.MappingRevision ||
                next.Destination != Record.Destination || Record.Body != null && next.Body != Record.Body)
                throw new InvalidOperationException("Cannot replace delivery evidence.");
            try
            {
                var result = await blob.UploadAsync(BinaryData.FromObjectAsJson(next, Json), new BlobUploadOptions
                {
                    Conditions = Conditions, HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" }
                }, cancellationToken);
                _etag = result.Value.ETag;
                Record = next;
                logger.LogInformation("ERP partner {PartnerCode} sync {SyncId} delivery {DeliveryId} correlation " +
                    "{CorrelationId} attempt {Attempt} lookup {Lookup} status {StatusCode} state {State}",
                    next.Identity.PartnerCode, next.Identity.SyncId, next.DeliveryId, next.Identity.CorrelationId,
                    next.Attempt, next.IsLookup, next.StatusCode, next.State);
            }
            catch (Exception e) when (InventoryBlobData.IsStorageFailure(e, cancellationToken))
            {
                throw new IntegrationStorageException("Could not confirm delivery update.", e);
            }
        }

        public ValueTask DisposeAsync() => ownership.DisposeAsync();
    }
}
