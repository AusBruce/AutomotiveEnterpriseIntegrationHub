using AEIH.Core.Inventory;

namespace AEIH.Core.Integration;

public interface IVerifiedSnapshotReader
{
    Task<VerifiedInventorySnapshot> ReadAsync(IntegrationRunIdentity expected, CancellationToken cancellationToken);
}

public sealed record VerifiedInventorySnapshot(IntegrationRunIdentity Identity, RawPayloadReference Archive,
    CanonicalSnapshotReference Snapshot, IReadOnlyList<InventoryItem> Items);

public sealed class InvalidSnapshotException() : Exception("Committed inventory evidence could not be verified.");
