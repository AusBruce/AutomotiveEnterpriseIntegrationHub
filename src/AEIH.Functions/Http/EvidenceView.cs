using System.Text;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Operations;

namespace AEIH.Functions.Http;

public static class EvidenceView
{
    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    {
        "manufacturer", "inventory", "sku", "description", "stock", "unit_price", "currency", "warehouse",
        "supplierCode", "products", "partNumber", "partName", "availability", "quantity", "locationCode",
        "pricing", "amount", "currencyCode"
    };

    public sealed record RawPreview(string Text, bool Truncated, bool Redacted);

    // Never copy arbitrary token values, including text before a JSON parse failure.
    public static RawPreview Preview(ReadOnlyMemory<byte> raw)
    {
        var reader = new Utf8JsonReader(raw.Span);
        var text = new StringBuilder();
        string? field = null;
        try
        {
            while (reader.Read())
            {
                var piece = reader.TokenType switch
                {
                    JsonTokenType.StartArray => "[",
                    JsonTokenType.EndArray => "]",
                    JsonTokenType.StartObject => "{",
                    JsonTokenType.EndObject => "}",
                    JsonTokenType.PropertyName => (field = reader.ValueIsEscaped || reader.ValueSpan.Length > 32
                        ? null : reader.GetString()) != null && Fields.Contains(field) ? field + ":" : "*:",
                    JsonTokenType.Number when field is "stock" or "quantity" && reader.TryGetInt32(out var n)
                        => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ => "*"
                };
                if (text.Length + piece.Length + 1 > 16384) return new(text.ToString(), true, true);
                text.Append(piece).Append(' ');
                if (reader.TokenType != JsonTokenType.PropertyName) field = null;
            }
        }
        catch (JsonException)
        {
            if (text.Length == 0) return new("[withheld]", false, true);
        }
        return new(text.Length == 0 ? "[withheld]" : text.ToString(), false, true);
    }

    public static async Task<object> ReadAsync(IOperationHistory history, RunEvidence entry, string kind,
        OperationQuery query, CancellationToken token)
    {
        var run = entry.Run;
        object data;
        switch (kind)
        {
            case "raw":
                var raw = await history.RawAsync(run, token);
                var preview = Preview(raw);
                data = new { run.Archive!.Sha256, byteLength = raw.Length, preview.Text, preview.Truncated, preview.Redacted };
                break;
            case "canonical":
                var snapshot = (await history.InspectAsync(run, token)).Snapshot;
                data = new
                {
                    snapshot.Snapshot.Sha256, observedAtUtc = snapshot.Snapshot.ObservedAtUtc.UtcDateTime,
                    snapshot.Snapshot.Counts,
                    items = query.Slice(snapshot.Items.Select(i => new
                    {
                        i.PartnerCode, i.Sku, i.LocationCode, i.AvailableQuantity, i.Description, i.UnitPrice,
                        i.CurrencyCode, sourceUpdatedAtUtc = i.SourceUpdatedAtUtc?.UtcDateTime
                    }))
                };
                break;
            case "rejections":
                var rejected = run.Snapshot != null ? (await history.InspectAsync(run, token)).Rejections :
                    run.Rejections ?? throw OperationFault.Missing();
                data = query.Slice(rejected.OrderBy(r => r.Index).Select(Rejection));
                break;
            case "receipt":
                var r = entry.Delivery?.Receipt ?? throw OperationFault.Missing();
                data = new
                {
                    r.DeliveryId, r.SyncId, r.PartnerCode, r.CorrelationId, r.PayloadHash, r.Status,
                    r.Received, r.Inserted, r.Updated, r.Unchanged, r.Stale, completedAtUtc = r.CompletedAtUtc.UtcDateTime
                };
                break;
            default: throw OperationFault.Invalid();
        }
        return new { run.Identity.PartnerCode, run.Identity.SyncId, deliveryId = entry.Delivery?.DeliveryId, kind, data };
    }

    private static object Rejection(InventoryRejection r) => new
    {
        r.Index,
        wireErrors = r.WireErrors.Select(e => new
        {
            field = Fields.Contains(e.Field) ? e.Field : "row", code = e.Code.ToString()
        }),
        validationErrors = r.ValidationErrors.Select(e => e.ToString())
    };
}
