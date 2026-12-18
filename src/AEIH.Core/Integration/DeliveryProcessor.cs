namespace AEIH.Core.Integration;

public sealed class DeliveryProcessor(IVerifiedSnapshotReader reader, IDeliveryStore store,
    IErpDestination destination, TimeProvider clock)
{
    public async Task ProcessAsync(IntegrationRunIdentity identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = await reader.ReadAsync(identity, cancellationToken);
        var candidate = DeliveryRecord.Create(snapshot);
        await using var lease = await store.AcquireAsync(candidate, cancellationToken);
        if (lease is null) return;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.Lost);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        var current = lease.Record;
        if (current.State == DeliveryState.InProgress)
        {
            // The previous owner may have transmitted the request. Only 009G may reconcile it.
            await lease.SaveAsync(current with
            {
                State = DeliveryState.ConfirmationUnknown, Code = "interrupted_attempt"
            }, token);
            return;
        }

        if (current.State != DeliveryState.Pending) return;
        if (current.DeliveryId == Guid.Empty || current != (candidate with { DeliveryId = current.DeliveryId }))
            throw new IntegrationStorageException("Delivery does not match the verified input.");

        IFrozenErpBatch batch;
        try
        {
            batch = destination.Prepare(snapshot, current.DeliveryId);
        }
        catch (ErpMappingException)
        {
            await lease.SaveAsync(current with { State = DeliveryState.FailedPermanent, Code = "invalid_mapping" }, token);
            return;
        }

        token.ThrowIfCancellationRequested();
        var body = await lease.FreezeAsync(batch, token);
        var attempt = current with
        {
            State = DeliveryState.InProgress, Body = body, Attempt = 1, StartedAtUtc = clock.GetUtcNow()
        };
        await lease.SaveAsync(attempt, token);
        token.ThrowIfCancellationRequested();
        var result = await destination.SubmitAsync(batch, token);
        token.ThrowIfCancellationRequested();
        await lease.SaveAsync(Complete(attempt, batch, result), token);
    }

    private DeliveryRecord Complete(DeliveryRecord attempt, IFrozenErpBatch batch, ErpResult result)
    {
        var state = result.Outcome switch
        {
            ErpOutcome.Confirmed when result.StatusCode == 200 && result.Receipt?.Matches(batch) == true =>
                DeliveryState.Delivered,
            ErpOutcome.PermanentRefusal => DeliveryState.FailedPermanent,
            ErpOutcome.TransientRefusal => DeliveryState.RetryPending,
            _ => DeliveryState.ConfirmationUnknown
        };
        return attempt with
        {
            State = state,
            Code = result.Outcome == ErpOutcome.Confirmed && state != DeliveryState.Delivered
                ? "invalid_confirmation" : result.Code,
            StatusCode = result.StatusCode,
            RetryAfterSeconds = result.RetryAfterSeconds,
            NextEligibleAtUtc = state == DeliveryState.RetryPending
                ? clock.GetUtcNow().AddSeconds(result.RetryAfterSeconds ?? 0) : null,
            Receipt = state == DeliveryState.Delivered ? result.Receipt : null
        };
    }
}
