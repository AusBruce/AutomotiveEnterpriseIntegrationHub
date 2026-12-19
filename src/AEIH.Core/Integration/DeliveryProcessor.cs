namespace AEIH.Core.Integration;

public sealed class DeliveryProcessor(IVerifiedSnapshotReader reader, IDeliveryStore store,
    IErpDestination destination, TimeProvider clock, ErpRecoveryPolicy? policy = null)
{
    private readonly ErpRecoveryPolicy _policy = policy ?? new(clock);

    public Task ProcessAsync(IntegrationRunIdentity identity, CancellationToken cancellationToken) =>
        RunAsync(identity, null, cancellationToken);

    internal async Task<RecoveryResult> RunAsync(IntegrationRunIdentity identity, RecoveryRequest? request, CancellationToken caller)
    {
        caller.ThrowIfCancellationRequested();
        var snapshot = await reader.ReadAsync(identity, caller);
        var candidate = DeliveryRecord.Create(snapshot);
        await using var lease = request == null
            ? await store.AcquireAsync(candidate, caller)
            : await store.AcquireExistingAsync(candidate, caller);
        if (lease is null) return new(RecoveryDecision.Busy);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller, lease.Lost);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        var current = lease.Record;
        if (request != null)
        {
            if (RecoveryResult.Existing(current, request) is { } prior) return prior;
            if (current.State == DeliveryState.InProgress) return new(RecoveryDecision.Busy);
            if (current.Quarantined || current.State is not (DeliveryState.RetryPending or DeliveryState.ConfirmationUnknown))
                return new(RecoveryDecision.Ineligible);
            if (request.ExpectedAttempt != current.Attempt) return new(RecoveryDecision.Stale);
        }
        if (current.State == DeliveryState.InProgress)
        {
            // The old owner's checkpoint counts even if the response or its status save was lost.
            current = current with
            {
                State = DeliveryState.ConfirmationUnknown, Code = "interrupted_attempt",
                AutoEnabled = current.AutoEnabled && current.AutomaticCycles < ErpRecoveryPolicy.MaxCycles
            };
            await lease.SaveAsync(current, token);
        }

        if (!Eligible(current, request) || _policy.Open) return new(RecoveryDecision.Ineligible);
        if (current.State == DeliveryState.Pending && (current.DeliveryId == Guid.Empty ||
            current != (candidate with { DeliveryId = current.DeliveryId })))
            throw new IntegrationStorageException("Delivery does not match the verified input.");

        var started = clock.GetTimestamp();
        using var budget = new CancellationTokenSource(ErpRecoveryPolicy.CycleBudget, clock);
        using var cycle = CancellationTokenSource.CreateLinkedTokenSource(token, budget.Token);
        try
        {
            var batch = destination.Prepare(snapshot, current.DeliveryId);
            var claimed = await RunCycleAsync(lease, batch, request, started, cycle.Token, token);
            return claimed ? new(RecoveryDecision.Granted, lease.Record.Grants?.LastOrDefault())
                : new(RecoveryDecision.Ineligible);
        }
        catch (Exception e) when (e is ErpMappingException or InvalidFrozenBodyException)
        {
            token.ThrowIfCancellationRequested();
            // FreezeAsync compares the saved reference, digest and bytes under the existing lease
            // before the grant checkpoint. Only automatic work may classify invalid evidence.
            if (request != null)
            {
                var saved = lease.Record.Grants?.LastOrDefault();
                return saved?.Request == request ? new(RecoveryDecision.Granted, saved)
                    : new(RecoveryDecision.InvalidEvidence);
            }
            await lease.SaveAsync(lease.Record with
            {
                State = DeliveryState.FailedPermanent, AutoEnabled = false, NextEligibleAtUtc = null,
                Code = e is ErpMappingException ? "invalid_mapping" : "invalid_frozen_body"
            }, token);
            return new(RecoveryDecision.Ineligible);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !token.IsCancellationRequested)
        {
            // If a checkpoint was committed, takeover treats it as possibly sent.
            var saved = lease.Record.Grants?.LastOrDefault();
            return request != null && saved?.Request == request ? new(RecoveryDecision.Granted, saved)
                : new(RecoveryDecision.Ineligible);
        }
    }

    private bool Eligible(DeliveryRecord record, RecoveryRequest? request)
    {
        if (record.State is not (DeliveryState.Pending or DeliveryState.ConfirmationUnknown or DeliveryState.RetryPending)
            || record.Quarantined || record.NextEligibleAtUtc > clock.GetUtcNow()) return false;

        if (request == null)
            return record.AutoEnabled && record.AutomaticCycles < ErpRecoveryPolicy.MaxCycles;
        return record.State != DeliveryState.Pending && !record.AutoEnabled &&
            record.AutomaticCycles == ErpRecoveryPolicy.MaxCycles && request.DeliveryId == record.DeliveryId &&
            request.ExpectedAttempt == record.Attempt && record.Grants?.Any(g => g.Request.ActionId == request.ActionId) != true;
    }

    private async Task<bool> RunCycleAsync(IDeliveryLease lease, IFrozenErpBatch batch, RecoveryRequest? request,
        long started, CancellationToken cycle, CancellationToken owner)
    {
        TimeSpan Remaining() => ErpRecoveryPolicy.CycleBudget - clock.GetElapsedTime(started);
        var automaticCycles = lease.Record.AutomaticCycles + (request == null ? 1 : 0);
        var lookup = lease.Record.State == DeliveryState.ConfirmationUnknown;
        var claimed = false;
        for (var number = 1; number <= ErpRecoveryPolicy.MaxAttempts; number++)
        {
            cycle.ThrowIfCancellationRequested();
            if (_policy.Open || Remaining() <= TimeSpan.Zero) break;
            if (number > 1 || lookup) await lease.ReloadAsync(cycle);
            var current = lease.Record;
            var wait = current.NextEligibleAtUtc - clock.GetUtcNow();
            if (wait >= Remaining()) break;
            if (wait > TimeSpan.Zero)
                await _policy.WaitAsync(TimeSpan.FromMilliseconds(Math.Ceiling(wait.Value.TotalMilliseconds)), cycle);
            cycle.ThrowIfCancellationRequested();
            if (Remaining() <= TimeSpan.Zero || current.NextEligibleAtUtc > clock.GetUtcNow() || _policy.Open) break;

            var body = await lease.FreezeAsync(batch, cycle);
            cycle.ThrowIfCancellationRequested();
            if (Remaining() <= TimeSpan.Zero) break;
            var attempt = current with
            {
                State = DeliveryState.InProgress, Body = body, Attempt = current.Attempt + 1,
                StartedAtUtc = clock.GetUtcNow(), AutomaticCycles = automaticCycles, CycleAttempt = number,
                PostAttempts = current.PostAttempts + (lookup ? 0 : 1), IsLookup = lookup,
                AutoEnabled = automaticCycles < ErpRecoveryPolicy.MaxCycles,
                Code = null, StatusCode = null, NextEligibleAtUtc = null, RetryAfterSeconds = null,
                Grants = request != null && number == 1
                    ? [.. current.Grants ?? [], new(request, clock.GetUtcNow())] : current.Grants
            };
            // Consume the attempt and any operator grant atomically before calling the adapter.
            await lease.SaveAsync(attempt, cycle);
            claimed = true;
            owner.ThrowIfCancellationRequested();
            var result = await SendAsync(batch, lookup, Remaining(), cycle, owner);
            owner.ThrowIfCancellationRequested();
            _policy.Observe(result);
            var completed = Complete(attempt, batch, result, current.State == DeliveryState.ConfirmationUnknown);
            await lease.SaveAsync(completed, owner);
            if (completed.State is not (DeliveryState.RetryPending or DeliveryState.ConfirmationUnknown) ||
                completed.Quarantined || cycle.IsCancellationRequested) break;

            // 404 permits one replay in this cycle only. Restart always reconciles uncertainty first.
            if (lookup && result.StatusCode != 404) break;
            lookup = !lookup && completed.State == DeliveryState.ConfirmationUnknown;
        }
        return claimed;
    }

    private async Task<ErpResult> SendAsync(IFrozenErpBatch batch, bool lookup, TimeSpan remaining,
        CancellationToken cycle, CancellationToken owner)
    {
        var limit = remaining < ErpRecoveryPolicy.AttemptBudget ? remaining : ErpRecoveryPolicy.AttemptBudget;
        var timeout = new ErpResult(ErpOutcome.ConfirmationUnknown, "timeout");
        if (limit <= TimeSpan.Zero || cycle.IsCancellationRequested) return timeout;
        var start = clock.GetTimestamp();
        using var deadline = new CancellationTokenSource(limit, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cycle);
        try
        {
            var result = lookup
                ? await destination.LookupAsync(batch, linked.Token)
                : await destination.SubmitAsync(batch, linked.Token);
            return linked.IsCancellationRequested || clock.GetElapsedTime(start) >= limit ? timeout : result;
        }
        catch (OperationCanceledException) when (!owner.IsCancellationRequested)
        {
            return timeout;
        }
    }

    private DeliveryRecord Complete(DeliveryRecord attempt, IFrozenErpBatch batch, ErpResult result, bool uncertain)
    {
        var confirmed = result.Outcome == ErpOutcome.Confirmed && result.StatusCode == 200 &&
            result.Receipt?.Matches(batch) == true;
        // A transport failure after 200 headers is not evidence of a conflicting receipt.
        var invalidReceipt = attempt.IsLookup && result.StatusCode == 200 && !confirmed &&
            (result.Outcome == ErpOutcome.Confirmed || result.Code == "invalid_confirmation");
        // GET 404 can race the original commit. A definitive refusal settles only the replay.
        var refusedReplay = uncertain && !attempt.IsLookup && result.Outcome == ErpOutcome.PermanentRefusal;
        var quarantine = invalidReceipt || refusedReplay;
        var state = result.Outcome switch
        {
            _ when confirmed => DeliveryState.Delivered,
            ErpOutcome.PermanentRefusal when !attempt.IsLookup && !uncertain => DeliveryState.FailedPermanent,
            ErpOutcome.TransientRefusal when !attempt.IsLookup && !uncertain => DeliveryState.RetryPending,
            _ => DeliveryState.ConfirmationUnknown
        };
        var recoverable = !quarantine && state is DeliveryState.RetryPending or DeliveryState.ConfirmationUnknown;
        return attempt with
        {
            State = state, Quarantined = quarantine, AutoEnabled = recoverable && attempt.AutoEnabled,
            Code = invalidReceipt ? "receipt_mismatch" : !confirmed && result.Outcome == ErpOutcome.Confirmed
                ? "invalid_confirmation" : result.Code,
            StatusCode = result.StatusCode, RetryAfterSeconds = result.RetryAfterSeconds,
            NextEligibleAtUtc = recoverable ? _policy.Next(attempt.Attempt, result.RetryAfterSeconds) : null,
            Receipt = confirmed ? result.Receipt : null
        };
    }
}
