using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AEIH.Core.Inventory;

namespace AEIH.Core.Integration;

public sealed class InventorySyncService(
    IOemInventoryAdapterResolver adapters,
    IIntegrationRunStore runs,
    IRawPayloadArchive archives,
    ICanonicalSnapshotStore snapshots,
    TimeProvider clock)
{
    // The v1 request has no body options. Every validated empty JSON object has the same semantics.
    private static readonly string V1Fingerprint = Hash("{}");

    public async Task<InventorySyncResult> SyncAsync(InventorySyncRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var correlationId = request.CorrelationId ?? Guid.NewGuid();
        var partner = request.PartnerCode?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(partner) || !partner.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            || !IsIdempotencyKey(request.IdempotencyKey))
        {
            return new(400, "invalid_request", "The partner code or idempotency key is invalid.", null, null, correlationId);
        }

        IOemInventoryAdapter adapter;
        try
        {
            adapter = adapters.Resolve(partner);
        }
        catch (KeyNotFoundException)
        {
            return new(404, "partner_not_found", "The partner is unknown or disabled.", partner, null, correlationId);
        }

        IntegrationRunIdentity? original = null;
        try
        {
            var candidate = new IntegrationRunIdentity(partner, Hash(request.IdempotencyKey), V1Fingerprint,
                Guid.NewGuid(), correlationId, clock.GetUtcNow(), adapter.ContractRevision, adapter.RulesRevision);
            var claim = await runs.AcquireAsync(new IntegrationRun(candidate, []), cancellationToken).ConfigureAwait(false);
            original = claim.Run.Identity;
            return claim.Status switch
            {
                IntegrationClaimStatus.Replay => claim.Run.Result!,
                IntegrationClaimStatus.Conflict => Outcome(original, 409, "idempotency_conflict",
                    "The idempotency key was already used for a different request."),
                IntegrationClaimStatus.InProgress => Outcome(original, 409, "sync_in_progress",
                    "A sync with this key is in progress.") with { RetryAfterSeconds = 5 },
                IntegrationClaimStatus.Acquired => await ExecuteClaimAsync(adapter, claim.Lease!, cancellationToken)
                    .ConfigureAwait(false),
                _ => throw new InvalidOperationException("Unexpected run claim status.")
            };
        }
        catch (IntegrationStorageException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(503, "storage_unavailable", "The sync outcome could not be confirmed. Retry the original key.",
                partner, original?.SyncId, original?.CorrelationId ?? correlationId);
        }
    }

    private async Task<InventorySyncResult> ExecuteClaimAsync(IOemInventoryAdapter adapter, IIntegrationRunLease lease,
        CancellationToken cancellationToken)
    {
        await using var ownedLease = lease;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.Lost);
        using var activity = new Activity("AEIH.InventorySync")
            .SetTag("aeih.correlation_id", lease.Run.Identity.CorrelationId.ToString("D")).Start();
        try
        {
            return await ProcessAsync(adapter, lease, work.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lease.Lost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new IntegrationStorageException("The integration run lease was lost.");
        }
    }

    private async Task<InventorySyncResult> ProcessAsync(IOemInventoryAdapter adapter, IIntegrationRunLease lease,
        CancellationToken cancellationToken)
    {
        var run = lease.Run;
        var identity = run.Identity;
        if (identity.AdapterRevision != adapter.ContractRevision || identity.RulesRevision != adapter.RulesRevision)
        {
            throw new IntegrationStorageException("The pinned OEM adapter or rules revision is unavailable.");
        }

        var attempt = Guid.NewGuid();
        await lease.SaveAsync(run with { Attempts = [.. run.Attempts, attempt] }, cancellationToken).ConfigureAwait(false);

        try
        {
            var archived = await RecoverArchiveAsync(run, cancellationToken).ConfigureAwait(false);
            if (archived is null)
            {
                var payload = await adapter.FetchAsync(cancellationToken).ConfigureAwait(false);
                archived = await archives.WriteAsync(identity, attempt, payload, cancellationToken).ConfigureAwait(false);
            }

            if (lease.Run.Archive != archived.Reference)
            {
                await lease.SaveAsync(lease.Run with { Archive = archived.Reference }, cancellationToken).ConfigureAwait(false);
            }

            var snapshot = await RecoverSnapshotAsync(run, archived.Reference, cancellationToken).ConfigureAwait(false);
            if (snapshot is null)
            {
                var mapped = adapter.Transform(archived.Payload, cancellationToken);
                var accepted = mapped.Rows.Where(row => row.Item is not null && !row.IsFiltered).Select(row => row.Item!).ToArray();
                var rejected = mapped.Rows.Where(row => row.Item is null)
                    .Select(row => new InventoryRejection(row.Index, row.WireErrors, row.ValidationErrors)).ToArray();
                var counts = new InventoryCounts(mapped.Rows.Count, accepted.Length,
                    mapped.Rows.Count - accepted.Length - rejected.Length, rejected.Length);

                if (counts.Received > 0 && counts.Received == counts.Rejected)
                {
                    var failure = Outcome(identity, 502, "invalid_upstream_payload",
                        "The OEM snapshot contains no valid rows.", counts);
                    return await FinishAsync(lease, lease.Run with { Rejections = rejected }, failure, cancellationToken)
                        .ConfigureAwait(false);
                }

                var canonical = new CanonicalSnapshotWrite(archived.Reference.ObservedAtUtc, counts, accepted, rejected);
                snapshot = await snapshots.WriteAsync(identity, attempt, archived.Reference, canonical, cancellationToken)
                    .ConfigureAwait(false);
            }

            var code = snapshot.Counts.Rejected > 0 ? "partially_succeeded" : "succeeded";
            return await FinishAsync(lease, lease.Run with { Snapshot = snapshot },
                Outcome(identity, 200, code, counts: snapshot.Counts), cancellationToken).ConfigureAwait(false);
        }
        catch (OemInventoryException exception)
        {
            var outcome = exception.Kind switch
            {
                OemFailureKind.Throttled => Outcome(identity, 502, "upstream_throttled", "The OEM throttled the inventory request."),
                OemFailureKind.Timeout => Outcome(identity, 504, "upstream_timeout", "The OEM inventory request timed out."),
                OemFailureKind.InvalidPayload or OemFailureKind.PayloadTooLarge =>
                    Outcome(identity, 502, "invalid_upstream_payload", "The OEM payload is invalid or exceeds the supported limits."),
                _ => Outcome(identity, 502, "upstream_error", "The OEM inventory request failed.")
            };
            return await FinishAsync(lease, lease.Run, outcome, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ArchivedOemPayload?> RecoverArchiveAsync(IntegrationRun run, CancellationToken cancellationToken)
    {
        if (run.Archive is { } checkpoint)
        {
            var archived = await archives.ReadAsync(run.Identity, checkpoint.AttemptId, cancellationToken).ConfigureAwait(false);
            if (archived?.Reference != checkpoint)
            {
                throw new IntegrationStorageException("The run's archived payload could not be verified.");
            }

            return archived;
        }

        foreach (var attempt in run.Attempts.Reverse())
        {
            var archived = await archives.ReadAsync(run.Identity, attempt, cancellationToken).ConfigureAwait(false);
            if (archived is not null)
            {
                return archived;
            }
        }

        return null;
    }

    private async Task<CanonicalSnapshotReference?> RecoverSnapshotAsync(IntegrationRun run, RawPayloadReference raw,
        CancellationToken cancellationToken)
    {
        foreach (var attempt in run.Attempts.Reverse())
        {
            var snapshot = await snapshots.ReadAsync(run.Identity, attempt, raw, cancellationToken).ConfigureAwait(false);
            if (snapshot is not null)
            {
                return snapshot;
            }
        }

        return null;
    }

    private static async Task<InventorySyncResult> FinishAsync(IIntegrationRunLease lease, IntegrationRun run,
        InventorySyncResult result, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await lease.SaveAsync(run with { Result = result }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static InventorySyncResult Outcome(IntegrationRunIdentity identity, int status, string code,
        string? message = null, InventoryCounts? counts = null) =>
        new(status, code, message, identity.PartnerCode, identity.SyncId, identity.CorrelationId, counts);

    private static bool IsIdempotencyKey(string? key) =>
        key is { Length: >= 1 and <= 128 } && key.All(character => char.IsAsciiLetterOrDigit(character)
            || character is '.' or '_' or ':' or '-');

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
