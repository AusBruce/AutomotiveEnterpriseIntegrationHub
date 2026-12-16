using System.Text.Json;
using AEIH.Core.Integration;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Logging;

namespace AEIH.Infrastructure.Storage;

internal sealed class BlobIntegrationRunStore(
    BlobServiceClient service, TimeProvider clock, ILogger<BlobIntegrationRunStore> logger) : IIntegrationRunStore
{
    private readonly TimeProvider _clock = clock;
    private readonly ILogger<BlobIntegrationRunStore> _logger = logger;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RenewalInterval = TimeSpan.FromSeconds(20);

    public async Task<IntegrationRunClaim> AcquireAsync(IntegrationRun candidate, CancellationToken cancellationToken)
    {
        var identity = candidate.Identity;
        var blob = service.GetBlobContainerClient(InventoryBlobStorage.RunContainer)
            .GetBlobClient($"{identity.PartnerCode}/{identity.IdempotencyKeyHash}.json");

        var current = await ReadRunAsync(blob, identity, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            var created = await InventoryBlobData.TryCreateAsync(blob,
                BinaryData.FromObjectAsJson(candidate, InventoryBlobData.Json), "application/json", null, cancellationToken)
                .ConfigureAwait(false);
            current = created is { } createdTag
                ? new StoredRun(candidate, createdTag)
                : await ReadRequiredRunAsync(blob, identity, cancellationToken).ConfigureAwait(false);
        }

        if (CheckRecordedOutcome(current.Run, candidate) is { } recorded)
        {
            return recorded;
        }

        var lease = blob.GetBlobLeaseClient(Guid.NewGuid().ToString("D"));
        try
        {
            await lease.AcquireAsync(LeaseDuration, new RequestConditions { IfMatch = current.ETag }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode is
            "LeaseAlreadyPresent" or "LeaseIsBreakingAndCannotBeAcquired" or "ConditionNotMet")
        {
            var refreshed = await ReadRequiredRunAsync(blob, identity, cancellationToken).ConfigureAwait(false);
            return CheckRecordedOutcome(refreshed.Run, candidate)
                ?? new IntegrationRunClaim(IntegrationClaimStatus.InProgress, refreshed.Run, null);
        }
        catch (Exception exception) when (InventoryBlobData.IsStorageFailure(exception, cancellationToken))
        {
            throw new IntegrationStorageException("Could not confirm ownership of the integration run.", exception);
        }

        // Read through the lease boundary before handing ownership to the caller.
        try
        {
            var owned = await ReadRequiredRunAsync(blob, identity, cancellationToken).ConfigureAwait(false);
            if (CheckRecordedOutcome(owned.Run, candidate) is { } finished)
            {
                await ReleaseAsync(lease, owned.Run.Identity).ConfigureAwait(false);
                return finished;
            }

            return new IntegrationRunClaim(IntegrationClaimStatus.Acquired, owned.Run,
                new RunLease(this, blob, lease, owned));
        }
        catch
        {
            await ReleaseAsync(lease, current.Run.Identity).ConfigureAwait(false);
            throw;
        }
    }

    private static IntegrationRunClaim? CheckRecordedOutcome(IntegrationRun current, IntegrationRun candidate)
    {
        if (current.Identity.RequestFingerprint != candidate.Identity.RequestFingerprint)
        {
            return new IntegrationRunClaim(IntegrationClaimStatus.Conflict, current, null);
        }

        return current.Result is null ? null : new IntegrationRunClaim(IntegrationClaimStatus.Replay, current, null);
    }

    private static async Task<StoredRun> ReadRequiredRunAsync(BlobClient blob, IntegrationRunIdentity identity,
        CancellationToken cancellationToken) =>
        await ReadRunAsync(blob, identity, cancellationToken).ConfigureAwait(false)
        ?? throw new IntegrationStorageException("The integration run could not be located.");

    private static async Task<StoredRun?> ReadRunAsync(BlobClient blob, IntegrationRunIdentity identity,
        CancellationToken cancellationToken)
    {
        var data = await InventoryBlobData.ReadAsync(blob, cancellationToken).ConfigureAwait(false);
        if (data is null)
        {
            return null;
        }

        try
        {
            var run = data.Content.ToObjectFromJson<IntegrationRun>(InventoryBlobData.Json);
            if (run is not { Identity: not null, Attempts: not null } ||
                run.Identity.PartnerCode != identity.PartnerCode || run.Identity.IdempotencyKeyHash != identity.IdempotencyKeyHash ||
                run.Identity.SyncId == Guid.Empty || string.IsNullOrEmpty(run.Identity.RequestFingerprint) ||
                !HasConsistentReferences(run))
            {
                throw new IntegrationStorageException("The stored integration run could not be verified.");
            }

            return new StoredRun(run, data.Details.ETag);
        }
        catch (JsonException exception)
        {
            throw new IntegrationStorageException("The integration run manifest could not be read.", exception);
        }
    }

    private static bool HasConsistentReferences(IntegrationRun run)
    {
        if (run.Archive is { } archive && !run.Attempts.Contains(archive.AttemptId))
        {
            return false;
        }

        if (run.Snapshot is { } snapshot && (run.Archive is not { } source ||
            !run.Attempts.Contains(snapshot.AttemptId) || snapshot.RawSha256 != source.Sha256 ||
            snapshot.ObservedAtUtc != source.ObservedAtUtc))
        {
            return false;
        }

        if (run.Result is not { } result)
        {
            return run.Snapshot is null;
        }

        if (result.SyncId != run.Identity.SyncId || result.CorrelationId != run.Identity.CorrelationId ||
            result.PartnerCode != run.Identity.PartnerCode)
        {
            return false;
        }

        return result.StatusCode != 200 ? run.Snapshot is null :
            run.Snapshot is { } completed && completed.Counts == result.Counts;
    }

    private async Task ReleaseAsync(BlobLeaseClient lease, IntegrationRunIdentity identity)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await lease.ReleaseAsync(cancellationToken: deadline.Token).ConfigureAwait(false);
        }
        catch (RequestFailedException exception) when (exception.Status is 409 or 412)
        {
            // The lease has expired or another worker owns it.
        }
        catch (Exception exception) when (InventoryBlobData.IsStorageFailure(exception, CancellationToken.None))
        {
            _logger.LogWarning("Could not confirm lease release for {PartnerCode} sync {SyncId}. The lease can expire.",
                identity.PartnerCode, identity.SyncId);
        }
    }

    private sealed record StoredRun(IntegrationRun Run, ETag ETag);

    private sealed class RunLease : IIntegrationRunLease
    {
        private readonly BlobIntegrationRunStore _store;
        private readonly BlobClient _blob;
        private readonly BlobLeaseClient _lease;
        private readonly CancellationTokenSource _stop = new();
        private readonly CancellationTokenSource _lost = new();
        private readonly Task _renewal;
        private StoredRun _current;

        public RunLease(BlobIntegrationRunStore store, BlobClient blob, BlobLeaseClient lease, StoredRun current)
        {
            _store = store;
            _blob = blob;
            _lease = lease;
            _current = current;
            _renewal = RenewAsync();
        }

        public IntegrationRun Run => _current.Run;
        public CancellationToken Lost => _lost.Token;

        public async Task SaveAsync(IntegrationRun run, CancellationToken cancellationToken)
        {
            if (Lost.IsCancellationRequested)
            {
                throw new IntegrationStorageException("The integration run lease was lost.");
            }

            if (run.Identity != Run.Identity || Run.Result is not null ||
                (Run.Archive is not null && Run.Archive != run.Archive) ||
                !run.Attempts.Take(Run.Attempts.Count).SequenceEqual(Run.Attempts) || !HasConsistentReferences(run))
            {
                throw new InvalidOperationException("The integration run update is inconsistent.");
            }

            try
            {
                var updated = await _blob.UploadAsync(BinaryData.FromObjectAsJson(run, InventoryBlobData.Json),
                    new BlobUploadOptions
                    {
                        Conditions = new BlobRequestConditions { IfMatch = _current.ETag, LeaseId = _lease.LeaseId },
                        HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" }
                    }, cancellationToken).ConfigureAwait(false);
                _current = new StoredRun(run, updated.Value.ETag);
            }
            catch (Exception exception) when (InventoryBlobData.IsStorageFailure(exception, cancellationToken))
            {
                throw new IntegrationStorageException("Could not confirm the integration run update.", exception);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try
            {
                await _renewal.ConfigureAwait(false);
            }
            finally
            {
                await _store.ReleaseAsync(_lease, Run.Identity).ConfigureAwait(false);
                _lost.Dispose();
                _stop.Dispose();
            }
        }

        private async Task RenewAsync()
        {
            using var timer = new PeriodicTimer(RenewalInterval, _store._clock);
            try
            {
                while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(10));
                    await _lease.RenewAsync(cancellationToken: deadline.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                // Normal lease disposal.
            }
            catch (Exception exception) when (InventoryBlobData.IsStorageFailure(exception, CancellationToken.None))
            {
                var identity = Run.Identity;
                _store._logger.LogWarning("Could not renew the lease for {PartnerCode} sync {SyncId}. Processing will stop.",
                    identity.PartnerCode, identity.SyncId);
                _lost.Cancel();
            }
        }
    }
}
