using AEIH.Core.Operations;

namespace AEIH.Functions.Http;

internal static class OperationViews
{
    public static RunEvidence[] Filter(IReadOnlyList<RunEvidence> entries, OperationQuery query)
    {
        var filtered = entries.Where(e =>
            (query.From == null || e.Run.Identity.AcceptedAtUtc >= query.From) &&
            (query.To == null || e.Run.Identity.AcceptedAtUtc < query.To) &&
            (query.Ingestion == null || e.IngestionStatus == query.Ingestion) &&
            (query.Delivery == null || e.DeliveryState == query.Delivery));
        var ordered = query.Descending || query.Sort != "acceptedAtUtc"
            ? filtered.OrderByDescending(e => e.Run.Identity.AcceptedAtUtc)
            : filtered.OrderBy(e => e.Run.Identity.AcceptedAtUtc);
        return ordered.ThenBy(e => e.Run.Identity.PartnerCode, StringComparer.Ordinal)
            .ThenBy(e => e.Run.Identity.SyncId).ToArray();
    }

    public static object Overview(RunEvidence[] rows, TimeProvider clock) => new
    {
        readAtUtc = clock.GetUtcNow().UtcDateTime,
        totalRuns = rows.Length,
        ingestionCounts = OperationQuery.IngestionStates.ToDictionary(k => k, k => rows.Count(e => e.IngestionStatus == k)),
        deliveryCounts = OperationQuery.DeliveryStates.ToDictionary(k => k, k => rows.Count(e => e.DeliveryState == k)),
        lastSuccessfulObservationUtc = rows.Max(e => e.Run.Snapshot?.ObservedAtUtc.UtcDateTime),
        lastReceiptCompletedAtUtc = rows.Max(e => e.Delivery?.Receipt?.CompletedAtUtc.UtcDateTime),
        recentRuns = rows.Take(10).Select(e => Run(e))
    };

    public static object Run(RunEvidence entry, bool detail = false)
    {
        var run = entry.Run;
        var id = run.Identity;
        object? counts = run.Result?.Counts is { } c ? new { c.Received, c.Accepted, c.Filtered, c.Rejected } : null;
        var result = new Dictionary<string, object?>
        {
            ["partnerCode"] = id.PartnerCode, ["syncId"] = id.SyncId, ["correlationId"] = id.CorrelationId,
            ["acceptedAtUtc"] = id.AcceptedAtUtc.UtcDateTime, ["observedAtUtc"] = run.Archive?.ObservedAtUtc.UtcDateTime,
            ["ingestionStatus"] = entry.IngestionStatus, ["ingestionCode"] = run.Result?.Code, ["counts"] = counts,
            ["deliveryId"] = entry.Delivery?.DeliveryId, ["deliveryState"] = entry.DeliveryState,
            ["quarantined"] = entry.Delivery?.Quarantined ?? false
        };
        if (detail)
        {
            result["ingestionHttpStatus"] = run.Result?.StatusCode;
            result["attemptIds"] = run.Attempts;
            result["adapterRevision"] = id.AdapterRevision;
            result["rulesRevision"] = id.RulesRevision;
            result["delivery"] = entry.Delivery == null ? null : Delivery(entry);
        }
        return result;
    }

    public static object Delivery(RunEvidence entry)
    {
        var d = entry.Delivery ?? throw OperationFault.Missing();
        return new
        {
            d.Identity.PartnerCode, d.Identity.SyncId, d.Identity.CorrelationId, d.DeliveryId,
            entry.DeliveryState, d.Quarantined, d.Attempt, d.PostAttempts, d.AutomaticCycles, d.CycleAttempt, d.IsLookup,
            startedAtUtc = d.StartedAtUtc?.UtcDateTime, nextEligibleAtUtc = d.NextEligibleAtUtc?.UtcDateTime,
            d.AutoEnabled, d.Code, d.StatusCode, d.RetryAfterSeconds, d.MappingRevision, payloadHash = d.Body?.Sha256,
            receiptSummary = d.Receipt is { } r ? new
            {
                completedAtUtc = r.CompletedAtUtc.UtcDateTime, r.Received, r.Inserted, r.Updated, r.Unchanged, r.Stale
            } : null,
            grantCount = d.Grants?.Count ?? 0
        };
    }

    public static async Task<object> InventoryAsync(IErpQueries erp, string[] partners, OperationQuery query,
        Guid correlation, CancellationToken token)
    {
        var page = await erp.InventoryAsync(partners, new(query.Page, query.Size, query.Sort, query.Descending,
            query.Search, query.Warehouse, query.Minimum, query.Maximum), correlation, token);
        return new
        {
            page.Page, page.PageSize, page.TotalCount, page.TotalPages,
            items = page.Items.Select(i => new
            {
                i.InventoryId, i.PartnerCode, i.Sku, i.WarehouseCode, i.AvailableQuantity, i.Description,
                i.UnitPrice, i.UnitPriceText, i.CurrencyCode, i.SourceUpdatedAtUtc, i.ObservedAtUtc, i.UpdatedAtUtc
            })
        };
    }
}
