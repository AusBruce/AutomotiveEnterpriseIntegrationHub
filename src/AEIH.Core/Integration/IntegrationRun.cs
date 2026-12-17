using AEIH.Core.Inventory;

namespace AEIH.Core.Integration;

public sealed record InventorySyncRequest(string PartnerCode, string IdempotencyKey, Guid? CorrelationId = null)
{
    public static string? NormalizePartnerCode(string? value)
    {
        var partner = value?.Trim().ToLowerInvariant();
        return !string.IsNullOrEmpty(partner) &&
            partner.All(character => char.IsAsciiLetterOrDigit(character) || character == '-') ? partner : null;
    }

    public static bool IsValidIdempotencyKey(string? key) =>
        key is { Length: >= 1 and <= 128 } && key.All(character => char.IsAsciiLetterOrDigit(character)
            || character is '.' or '_' or ':' or '-');
}

public sealed record InventoryCounts(int Received, int Accepted, int Filtered, int Rejected);

public sealed record InventorySyncResult(
    int StatusCode,
    string Code,
    string? Message,
    string? PartnerCode,
    Guid? SyncId,
    Guid? CorrelationId,
    InventoryCounts? Counts = null,
    int? RetryAfterSeconds = null);

public sealed record IntegrationRunIdentity(
    string PartnerCode,
    string IdempotencyKeyHash,
    string RequestFingerprint,
    Guid SyncId,
    Guid CorrelationId,
    DateTimeOffset AcceptedAtUtc,
    string AdapterRevision,
    string RulesRevision);

public sealed record IntegrationRun(
    IntegrationRunIdentity Identity,
    IReadOnlyList<Guid> Attempts,
    RawPayloadReference? Archive = null,
    CanonicalSnapshotReference? Snapshot = null,
    InventorySyncResult? Result = null,
    IReadOnlyList<InventoryRejection>? Rejections = null);

public sealed record RawPayloadReference(Guid AttemptId, string Sha256, DateTimeOffset ObservedAtUtc);

public sealed record ArchivedOemPayload(RawPayloadReference Reference, OemInventoryPayload Payload);

public sealed record CanonicalSnapshotReference(
    Guid AttemptId, string Sha256, string RawSha256, DateTimeOffset ObservedAtUtc, InventoryCounts Counts);

public sealed record InventoryRejection(
    int Index,
    IReadOnlyList<OemWireError> WireErrors,
    IReadOnlyList<InventoryValidationCode> ValidationErrors);

public sealed record CanonicalSnapshotWrite(
    DateTimeOffset ObservedAtUtc,
    InventoryCounts Counts,
    IReadOnlyList<InventoryItem> Items,
    IReadOnlyList<InventoryRejection> Rejections);
