using AEIH.Core.Integration;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging;

namespace AEIH.Infrastructure.Storage;

public sealed record DeliverySelection(DateTimeOffset? CutoverUtc, IReadOnlySet<Guid> Enrolled)
{
    public bool Includes(IntegrationRunIdentity identity) =>
        Enrolled.Contains(identity.SyncId) || identity.AcceptedAtUtc >= CutoverUtc;
}

public sealed record DeliveryPage(IReadOnlyList<IntegrationRunIdentity> Runs, string? Continuation);

public interface IDeliveryDiscovery
{
    Task<DeliveryPage> ReadPageAsync(string? continuation, CancellationToken cancellationToken);
}

public sealed class BlobDeliveryDiscovery(BlobServiceClient service, DeliverySelection selection,
    int pageSize = 25, ILogger<BlobDeliveryDiscovery>? logger = null) : IDeliveryDiscovery
{
    public async Task<DeliveryPage> ReadPageAsync(string? continuation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (selection.CutoverUtc == null && selection.Enrolled.Count == 0) return new([], null);
        var container = service.GetBlobContainerClient(InventoryBlobStorage.RunContainer);
        try
        {
            var pages = container.GetBlobsAsync(cancellationToken: cancellationToken).AsPages(continuation, pageSize);
            await foreach (var page in pages.WithCancellation(cancellationToken))
            {
                var eligible = new List<IntegrationRunIdentity>();
                foreach (var item in page.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var data = await InventoryBlobData.ReadAsync(container.GetBlobClient(item.Name), cancellationToken);
                    if (data == null) continue;
                    try
                    {
                        var run = SnapshotVerifier.Decode<IntegrationRun>(data.Content);
                        if (run.Identity is not { } identity || run.Result?.StatusCode != 200 ||
                            !selection.Includes(identity)) continue;
                        SnapshotVerifier.CheckIdentity(identity);
                        if (item.Name != $"{identity.PartnerCode}/{identity.IdempotencyKeyHash}.json")
                            throw new InvalidSnapshotException();
                        SnapshotVerifier.CheckManifest(run, identity);
                        eligible.Add(identity);
                    }
                    catch (InvalidSnapshotException)
                    {
                        logger?.LogWarning("Skipping invalid ingestion manifest during ERP discovery.");
                    }
                }
                return new(eligible, string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken);
            }
            return new([], null);
        }
        catch (Exception e) when (InventoryBlobData.IsStorageFailure(e, cancellationToken))
        {
            throw new IntegrationStorageException("Could not list ingestion runs.", e);
        }
    }
}
