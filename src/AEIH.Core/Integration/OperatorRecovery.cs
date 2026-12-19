namespace AEIH.Core.Integration;

public sealed record RecoveryRequest(Guid DeliveryId, int ExpectedAttempt, Guid ActorId, Guid ActionId);
public sealed record RecoveryGrant(RecoveryRequest Request, DateTimeOffset GrantedAtUtc);

public enum RecoveryDecision { Granted, Replayed, Busy, Stale, Conflict, Ineligible, InvalidEvidence }
public sealed record RecoveryResult(RecoveryDecision Decision, RecoveryGrant? Grant = null)
{
    public static RecoveryResult? Existing(DeliveryRecord record, RecoveryRequest request)
    {
        if (record.DeliveryId != request.DeliveryId) return new(RecoveryDecision.Ineligible);
        var grant = record.Grants?.SingleOrDefault(g => g.Request.ActionId == request.ActionId);
        if (grant == null) return null;
        return grant.Request == request ? new(RecoveryDecision.Replayed, grant) : new(RecoveryDecision.Conflict);
    }
}

/// <summary>The operations backend supplies the authenticated actor and its partner-scoped authorizer.</summary>
public sealed class OperatorRecovery(DeliveryProcessor processor, Func<Guid, string, bool> canRecover)
{
    // Preserve the 009G Boolean contract: true only for a newly consumed grant.
    public async Task<bool> TryRecoverAsync(IntegrationRunIdentity identity, RecoveryRequest request, CancellationToken token) =>
        (await DecideAsync(identity, request, token)).Decision == RecoveryDecision.Granted;

    public Task<RecoveryResult> DecideAsync(IntegrationRunIdentity identity, RecoveryRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.ActorId == Guid.Empty || request.ActionId == Guid.Empty || request.DeliveryId == Guid.Empty ||
            request.ExpectedAttempt < 1 || !canRecover(request.ActorId, identity.PartnerCode))
            return Task.FromResult(new RecoveryResult(RecoveryDecision.Ineligible));
        return processor.RunAsync(identity, request, token);
    }
}

public sealed class InvalidFrozenBodyException() : Exception("Frozen delivery evidence is invalid.");
