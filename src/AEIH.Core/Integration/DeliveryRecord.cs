namespace AEIH.Core.Integration;

public enum DeliveryState
{
    Pending, InProgress, NoItems, Delivered, RetryPending, ConfirmationUnknown, FailedPermanent
}

public sealed record DeliveryBody(string Reference, string Sha256);

public sealed record DeliveryRecord(Guid DeliveryId, string Destination, IntegrationRunIdentity Identity,
    CanonicalSnapshotReference Snapshot, string MappingRevision, DeliveryState State, DeliveryBody? Body,
    int Attempt, DateTimeOffset? StartedAtUtc, string? Code, int? StatusCode, int? RetryAfterSeconds,
    DateTimeOffset? NextEligibleAtUtc, ErpReceipt? Receipt,
    int AutomaticCycles = 0, int CycleAttempt = 0, int PostAttempts = 0, bool IsLookup = false,
    bool AutoEnabled = true, bool Quarantined = false, IReadOnlyList<RecoveryGrant>? Grants = null)
{
    public static DeliveryRecord Create(VerifiedInventorySnapshot snapshot) =>
        new(Guid.NewGuid(), "mock-erp", snapshot.Identity, snapshot.Snapshot, "mock-erp-v1",
            snapshot.Snapshot.Counts.Accepted == 0 ? DeliveryState.NoItems : DeliveryState.Pending,
            null, 0, null, null, null, null, null, null, AutoEnabled: snapshot.Snapshot.Counts.Accepted > 0);
}

public interface IDeliveryStore
{
    // Operator actions cannot enroll a new delivery.
    Task<IDeliveryLease?> AcquireExistingAsync(DeliveryRecord candidate, CancellationToken cancellationToken);
    // Create if absent and return only the current owner's reread. Contention or settled work returns null.
    Task<IDeliveryLease?> AcquireAsync(DeliveryRecord candidate, CancellationToken cancellationToken);
}

public interface IDeliveryLease : IAsyncDisposable
{
    DeliveryRecord Record { get; }
    CancellationToken Lost { get; }
    Task ReloadAsync(CancellationToken cancellationToken);
    Task<DeliveryBody> FreezeAsync(IFrozenErpBatch batch, CancellationToken cancellationToken);
    Task SaveAsync(DeliveryRecord record, CancellationToken cancellationToken);
}
