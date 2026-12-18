using AEIH.Core.Integration;
using Azure.Storage.Blobs;

namespace AEIH.Infrastructure.Storage;

internal sealed class BlobVerifiedSnapshotReader(BlobServiceClient service, InventoryBlobStorage storage)
    : IVerifiedSnapshotReader
{
    public async Task<VerifiedInventorySnapshot> ReadAsync(IntegrationRunIdentity expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SnapshotVerifier.CheckIdentity(expected);
        var manifest = service.GetBlobContainerClient(InventoryBlobStorage.RunContainer)
            .GetBlobClient($"{expected.PartnerCode}/{expected.IdempotencyKeyHash}.json");
        var stored = await InventoryBlobData.ReadAsync(manifest, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidSnapshotException();
        var run = SnapshotVerifier.Decode<IntegrationRun>(stored.Content);
        SnapshotVerifier.CheckManifest(run, expected);

        var body = await storage.ReadCommittedArtifactsAsync(expected, run.Archive!, run.Snapshot!, cancellationToken)
            .ConfigureAwait(false);
        return SnapshotVerifier.Verify(run, expected, body, cancellationToken);
    }
}
