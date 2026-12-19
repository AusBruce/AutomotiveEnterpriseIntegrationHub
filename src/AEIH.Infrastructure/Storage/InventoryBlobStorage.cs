using System.Globalization;
using System.Text;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Inventory;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace AEIH.Infrastructure.Storage;

public sealed class InventoryBlobStorage : IRawPayloadArchive, ICanonicalSnapshotStore
{
    internal const string RunContainer = "integration-runs";
    private const string RawContainer = "raw-payloads";
    private const string SnapshotContainer = "canonical-snapshots";

    private readonly BlobServiceClient _service;
    private readonly bool _development;

    internal InventoryBlobStorage(BlobServiceClient service, bool development)
    {
        _service = service;
        _development = development;
    }

    public async Task InitializeDevelopmentStorageAsync(CancellationToken cancellationToken)
    {
        if (!_development)
        {
            throw new InvalidOperationException("The container initializer is for development storage.");
        }

        foreach (var name in new[] { RawContainer, SnapshotContainer, RunContainer })
        {
            var container = _service.GetBlobContainerClient(name);
            await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken).ConfigureAwait(false);
            var policy = await container.GetAccessPolicyAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (policy.Value.BlobPublicAccess != PublicAccessType.None)
            {
                throw new IntegrationStorageException("The integration storage container must be private.");
            }
        }
    }

    public async Task<ArchivedOemPayload?> ReadAsync(IntegrationRunIdentity identity, Guid attemptId,
        CancellationToken cancellationToken)
    {
        var blob = GetArtifact(RawContainer, identity, attemptId);
        var stored = await InventoryBlobData.ReadAsync(blob, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return null;
        }

        return VerifyArchive(stored, identity, attemptId);
    }

    internal static ArchivedOemPayload VerifyArchive(BlobDownloadResult stored, IntegrationRunIdentity identity, Guid attemptId)
    {
        var (checksum, observedAt) = VerifyArtifact(stored, identity, attemptId);
        string? contentType = null;
        if (stored.Details.Metadata.TryGetValue("source_content_type", out var encoded))
        {
            try
            {
                contentType = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            }
            catch (FormatException exception)
            {
                throw new IntegrationStorageException("The raw payload metadata could not be verified.", exception);
            }
        }

        return new(new RawPayloadReference(attemptId, checksum, observedAt),
            new OemInventoryPayload(stored.Content.ToMemory(), observedAt, contentType));
    }

    public async Task<ArchivedOemPayload> WriteAsync(IntegrationRunIdentity identity, Guid attemptId,
        OemInventoryPayload payload, CancellationToken cancellationToken)
    {
        var blob = GetArtifact(RawContainer, identity, attemptId);
        var checksum = InventoryBlobData.Sha256(payload.Body.Span);
        var observedAt = payload.ObservedAtUtc.ToUniversalTime();
        var metadata = Metadata(identity, attemptId, checksum, observedAt);
        if (payload.ContentType is { Length: > 0 } contentType)
        {
            metadata["source_content_type"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(contentType));
        }

        var reference = new RawPayloadReference(attemptId, checksum, observedAt);
        if (await InventoryBlobData.TryCreateAsync(blob, new BinaryData(payload.Body), "application/octet-stream",
                metadata, cancellationToken).ConfigureAwait(false) is null)
        {
            var existing = await ReadAsync(identity, attemptId, cancellationToken).ConfigureAwait(false);
            if (existing?.Reference != reference || existing.Payload.ContentType != payload.ContentType)
            {
                throw new IntegrationStorageException("The existing raw artifact does not match this attempt.");
            }
            return existing;
        }

        return new(reference, payload with { ObservedAtUtc = observedAt });
    }

    public async Task<CanonicalSnapshotReference?> ReadAsync(IntegrationRunIdentity identity, Guid attemptId,
        RawPayloadReference raw, CancellationToken cancellationToken)
    {
        var stored = await InventoryBlobData.ReadAsync(GetArtifact(SnapshotContainer, identity, attemptId), cancellationToken)
            .ConfigureAwait(false);
        if (stored is null)
        {
            return null;
        }

        var (checksum, observedAt) = VerifyArtifact(stored, identity, attemptId);
        if (!stored.Details.Metadata.TryGetValue("raw_sha256", out var sourceChecksum))
        {
            throw new IntegrationStorageException("The canonical snapshot source could not be verified.");
        }

        if (sourceChecksum != raw.Sha256 || observedAt != raw.ObservedAtUtc)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(stored.Content.ToMemory());
            var root = json.RootElement;
            var counts = root.GetProperty("counts").Deserialize<InventoryCounts>(InventoryBlobData.Json);
            if (root.GetProperty("schemaVersion").GetInt32() != 1 ||
                root.GetProperty("observedAtUtc").GetDateTimeOffset() != observedAt ||
                counts is null || counts.Accepted < 0 || counts.Filtered < 0 || counts.Rejected < 0 ||
                counts.Received != (long)counts.Accepted + counts.Filtered + counts.Rejected ||
                root.GetProperty("items").GetArrayLength() != counts.Accepted ||
                root.GetProperty("rejections").GetArrayLength() != counts.Rejected)
            {
                throw new IntegrationStorageException("The canonical snapshot contents could not be verified.");
            }
            return new CanonicalSnapshotReference(attemptId, checksum, sourceChecksum, observedAt, counts);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new IntegrationStorageException("The canonical snapshot contents could not be read.", exception);
        }
    }

    public async Task<CanonicalSnapshotReference> WriteAsync(IntegrationRunIdentity identity, Guid attemptId,
        RawPayloadReference raw, CanonicalSnapshotWrite snapshot, CancellationToken cancellationToken)
    {
        var observedAt = snapshot.ObservedAtUtc.ToUniversalTime();
        var document = new
        {
            schemaVersion = 1,
            observedAtUtc = observedAt,
            snapshot.Counts,
            items = snapshot.Items.Select(item => new
            {
                item.PartnerCode, item.Sku, item.LocationCode, item.AvailableQuantity,
                item.Description, item.UnitPrice, item.CurrencyCode, item.SourceUpdatedAtUtc
            }),
            snapshot.Rejections
        };

        var body = BinaryData.FromObjectAsJson(document, InventoryBlobData.Json);
        var checksum = InventoryBlobData.Sha256(body.ToMemory().Span);
        var metadata = Metadata(identity, attemptId, checksum, observedAt);
        metadata["raw_sha256"] = raw.Sha256;
        var reference = new CanonicalSnapshotReference(attemptId, checksum, raw.Sha256, observedAt, snapshot.Counts);
        if (await InventoryBlobData.TryCreateAsync(GetArtifact(SnapshotContainer, identity, attemptId), body,
                "application/json", metadata, cancellationToken).ConfigureAwait(false) is null)
        {
            var existing = await ReadAsync(identity, attemptId, raw, cancellationToken).ConfigureAwait(false);
            if (existing != reference)
            {
                throw new IntegrationStorageException("The existing canonical artifact does not match this attempt.");
            }
        }

        return reference;
    }

    internal async Task<BinaryData> ReadCommittedArtifactsAsync(IntegrationRunIdentity identity,
        RawPayloadReference raw, CanonicalSnapshotReference snapshot, CancellationToken token)
    {
        // Keep storage access errors distinct from corrupt evidence. Parse exactly the bytes we hash.
        var archive = await InventoryBlobData.ReadAsync(GetArtifact(RawContainer, identity, raw.AttemptId), token)
            .ConfigureAwait(false) ?? throw new InvalidSnapshotException();
        var canonical = await InventoryBlobData.ReadAsync(GetArtifact(SnapshotContainer, identity, snapshot.AttemptId), token)
            .ConfigureAwait(false) ?? throw new InvalidSnapshotException();
        try
        {
            var verified = VerifyArtifact(canonical, identity, snapshot.AttemptId);
            if (VerifyArchive(archive, identity, raw.AttemptId).Reference != raw ||
                verified.Checksum != snapshot.Sha256 || verified.ObservedAt != snapshot.ObservedAtUtc ||
                !canonical.Details.Metadata.TryGetValue("raw_sha256", out var link) || link != raw.Sha256)
                throw new InvalidSnapshotException();
        }
        catch (IntegrationStorageException)
        {
            throw new InvalidSnapshotException();
        }
        return canonical.Content;
    }

    private BlobClient GetArtifact(string container, IntegrationRunIdentity identity, Guid attemptId) =>
        _service.GetBlobContainerClient(container).GetBlobClient($"{identity.PartnerCode}/{identity.SyncId:N}/{attemptId:N}.json");

    private static Dictionary<string, string> Metadata(IntegrationRunIdentity identity, Guid attemptId,
        string checksum, DateTimeOffset observedAt) => new()
    {
        ["sha256"] = checksum,
        ["partner_code"] = identity.PartnerCode,
        ["sync_id"] = identity.SyncId.ToString("D"),
        ["correlation_id"] = identity.CorrelationId.ToString("D"),
        ["attempt_id"] = attemptId.ToString("D"),
        ["observed_at_utc"] = observedAt.ToString("O", CultureInfo.InvariantCulture),
        ["adapter_revision"] = identity.AdapterRevision,
        ["rules_revision"] = identity.RulesRevision
    };

    internal static (string Checksum, DateTimeOffset ObservedAt) VerifyArtifact(BlobDownloadResult stored,
        IntegrationRunIdentity identity, Guid attemptId)
    {
        var checksum = InventoryBlobData.Sha256(stored.Content.ToMemory().Span);
        if (!stored.Details.Metadata.TryGetValue("observed_at_utc", out var observed) ||
            !DateTimeOffset.TryParseExact(observed, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var observedAt) ||
            observedAt.Offset != TimeSpan.Zero ||
            !Metadata(identity, attemptId, checksum, observedAt).All(value =>
                stored.Details.Metadata.TryGetValue(value.Key, out var actual) && actual == value.Value))
        {
            throw new IntegrationStorageException("The artifact failed its storage integrity check.");
        }

        return (checksum, observedAt);
    }
}
