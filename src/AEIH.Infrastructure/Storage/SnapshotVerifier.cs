using System.Text.Json;
using System.Text.Json.Serialization;
using AEIH.Core.Integration;
using AEIH.Core.Inventory;
using AEIH.Infrastructure.Oem;

namespace AEIH.Infrastructure.Storage;

internal static class SnapshotVerifier
{
    // Missing quantities and counters must never deserialize as zero.
    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        Converters = { new UtcInstantConverter() }
    };

    private sealed record Document(int SchemaVersion, DateTimeOffset ObservedAtUtc, InventoryCounts Counts,
        Row[] Items, InventoryRejection[] Rejections);

    private sealed record Row(string PartnerCode, string Sku, string LocationCode, int AvailableQuantity,
        string? Description, JsonElement UnitPrice, string? CurrencyCode, DateTimeOffset? SourceUpdatedAtUtc);

    internal static T Decode<T>(BinaryData body) where T : class
    {
        try
        {
            return body.ToObjectFromJson<T>(Strict) ?? throw new InvalidSnapshotException();
        }
        catch (JsonException)
        {
            throw new InvalidSnapshotException();
        }
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);

    internal static void CheckIdentity(IntegrationRunIdentity identity)
    {
        if (string.IsNullOrEmpty(identity.PartnerCode) ||
            InventorySyncRequest.NormalizePartnerCode(identity.PartnerCode) != identity.PartnerCode ||
            !IsHash(identity.IdempotencyKeyHash) || identity.SyncId == Guid.Empty ||
            identity.AcceptedAtUtc == default || identity.AcceptedAtUtc.Offset != TimeSpan.Zero ||
            identity.RequestFingerprint != InventorySyncService.V1Fingerprint ||
            identity.AdapterRevision != $"{identity.PartnerCode}-v1" || !IsHash(identity.RulesRevision))
            throw new InvalidSnapshotException();
    }

    internal static void CheckManifest(IntegrationRun run, IntegrationRunIdentity expected)
    {
        if (run.Identity != expected || run.Result is not { StatusCode: 200 } result ||
            result.PartnerCode != expected.PartnerCode || result.SyncId != expected.SyncId ||
            result.CorrelationId != expected.CorrelationId || run.Rejections != null ||
            run.Archive is not { } raw || run.Snapshot is not { Counts: { } counts } snapshot ||
            run.Attempts is not { Count: > 0 } attempts || attempts.Contains(Guid.Empty) ||
            attempts.Distinct().Count() != attempts.Count || !attempts.Contains(raw.AttemptId) ||
            !attempts.Contains(snapshot.AttemptId) || snapshot.RawSha256 != raw.Sha256 ||
            !IsHash(raw.Sha256) || !IsHash(snapshot.Sha256) || raw.ObservedAtUtc == default ||
            snapshot.ObservedAtUtc != raw.ObservedAtUtc || counts != result.Counts ||
            counts.Accepted < 0 || counts.Filtered < 0 || counts.Rejected < 0 ||
            counts.Received != (long)counts.Accepted + counts.Filtered + counts.Rejected ||
            (counts.Received > 0 && counts.Received == counts.Rejected) ||
            result.Code != (counts.Rejected > 0 ? "partially_succeeded" : "succeeded"))
            throw new InvalidSnapshotException();
    }

    internal static VerifiedInventorySnapshot Verify(IntegrationRun run, IntegrationRunIdentity expected,
        BinaryData body, CancellationToken token)
        => Inspect(run, expected, body, token).Snapshot;

    internal static AEIH.Core.Operations.Inspection Inspect(IntegrationRun run, IntegrationRunIdentity expected,
        BinaryData body, CancellationToken token)
    {
        var doc = Decode<Document>(body);
        var snapshot = run.Snapshot!;
        if (doc.SchemaVersion != 1 || doc.ObservedAtUtc != snapshot.ObservedAtUtc ||
            doc.Counts != snapshot.Counts || doc.Items?.Length != snapshot.Counts.Accepted ||
            doc.Rejections?.Length != snapshot.Counts.Rejected)
            throw new InvalidSnapshotException();

        var rejected = new HashSet<int>();
        foreach (var rejection in doc.Rejections)
        {
            token.ThrowIfCancellationRequested();
            if (rejection == null || rejection.Index < 0 || rejection.Index >= doc.Counts.Received ||
                !rejected.Add(rejection.Index) || rejection.WireErrors == null || rejection.ValidationErrors == null ||
                (rejection.WireErrors.Count == 0 && rejection.ValidationErrors.Count == 0) ||
                rejection.WireErrors.Any(e => e == null || string.IsNullOrWhiteSpace(e.Field) || !Enum.IsDefined(e.Code)) ||
                rejection.ValidationErrors.Any(e => !Enum.IsDefined(e)))
                throw new InvalidSnapshotException();
        }

        var items = new List<InventoryItem>(doc.Items.Length);
        var keys = new HashSet<InventoryKey>();
        foreach (var row in doc.Items)
        {
            token.ThrowIfCancellationRequested();
            if (row == null || row.PartnerCode != expected.PartnerCode)
                throw new InvalidSnapshotException();

            decimal? price = null;
            if (row.UnitPrice.ValueKind != JsonValueKind.Null)
            {
                if (row.UnitPrice.ValueKind != JsonValueKind.Number ||
                    !ExactDecimal.TryRead(row.UnitPrice.GetRawText(), out var amount))
                    throw new InvalidSnapshotException();
                price = amount;
            }

            // The writer already normalised these fields. Do not silently repair a changed artifact.
            var item = InventoryValidator.ValidateRow(new InventoryItemInput(row.PartnerCode, row.Sku,
                row.LocationCode, row.AvailableQuantity, row.Description, price, row.CurrencyCode,
                row.SourceUpdatedAtUtc)).Item;
            if (item == null || item.Sku != row.Sku || item.LocationCode != row.LocationCode ||
                item.Description != row.Description || item.CurrencyCode != row.CurrencyCode || !keys.Add(item.Key))
                throw new InvalidSnapshotException();
            items.Add(item);
        }
        return new(new(expected, run.Archive!, snapshot, items.AsReadOnly()), doc.Rejections);
    }

    // Reject missing offsets and excess fractional digits before the JSON reader can truncate precision.
    private sealed class UtcInstantConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String || reader.GetString() is not { } text ||
                !reader.TryGetDateTimeOffset(out var instant) || instant.Offset != TimeSpan.Zero)
                throw new JsonException();
            var length = text.EndsWith('Z') ? text.Length - 1 :
                text.EndsWith("+00:00", StringComparison.Ordinal) ? text.Length - 6 : 0;
            if (length != 19 && (length is < 21 or > 27 || text[19] != '.'))
                throw new JsonException();
            return instant;
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }
}
