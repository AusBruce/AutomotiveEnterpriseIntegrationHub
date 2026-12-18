namespace AEIH.Core.Integration;

public sealed record RecoveryRequest(Guid DeliveryId, int ExpectedAttempt, Guid ActorId, Guid ActionId);
public sealed record RecoveryGrant(RecoveryRequest Request, DateTimeOffset GrantedAtUtc);

/// <summary>The operations backend supplies the authenticated actor and its partner-scoped authorizer.</summary>
public sealed class OperatorRecovery(DeliveryProcessor processor, Func<Guid, string, bool> canRecover)
{
    public Task<bool> TryRecoverAsync(IntegrationRunIdentity identity, RecoveryRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.ActorId == Guid.Empty || request.ActionId == Guid.Empty || request.DeliveryId == Guid.Empty ||
            request.ExpectedAttempt < 1 || !canRecover(request.ActorId, identity.PartnerCode))
            return Task.FromResult(false);
        return processor.RunAsync(identity, request, token);
    }
}

public sealed class InvalidFrozenBodyException() : Exception("Frozen delivery evidence is invalid.");
