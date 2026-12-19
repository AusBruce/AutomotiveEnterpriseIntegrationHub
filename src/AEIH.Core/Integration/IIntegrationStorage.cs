using AEIH.Core.Inventory;

namespace AEIH.Core.Integration;

public interface IRawPayloadArchive
{
    Task<ArchivedOemPayload?> ReadAsync(IntegrationRunIdentity identity, Guid attemptId, CancellationToken cancellationToken);

    Task<ArchivedOemPayload> WriteAsync(IntegrationRunIdentity identity, Guid attemptId, OemInventoryPayload payload,
        CancellationToken cancellationToken);
}

public interface ICanonicalSnapshotStore
{
    Task<CanonicalSnapshotReference?> ReadAsync(IntegrationRunIdentity identity, Guid attemptId, RawPayloadReference raw,
        CancellationToken cancellationToken);

    Task<CanonicalSnapshotReference> WriteAsync(IntegrationRunIdentity identity, Guid attemptId, RawPayloadReference raw,
        CanonicalSnapshotWrite snapshot, CancellationToken cancellationToken);
}

public interface IIntegrationRunStore
{
    Task<IntegrationRunClaim> AcquireAsync(IntegrationRun candidate, CancellationToken cancellationToken);
}

public interface IIntegrationRunLease : IAsyncDisposable
{
    IntegrationRun Run { get; }
    CancellationToken Lost { get; }
    Task SaveAsync(IntegrationRun run, CancellationToken cancellationToken);
}

public sealed record IntegrationRunClaim(
    IntegrationClaimStatus Status,
    IntegrationRun Run,
    IIntegrationRunLease? Lease);

public enum IntegrationClaimStatus
{
    Acquired,
    InProgress,
    Replay,
    Conflict,
    Disabled
}

public sealed class IntegrationStorageException(string message, Exception? innerException = null)
    : Exception(message, innerException);
