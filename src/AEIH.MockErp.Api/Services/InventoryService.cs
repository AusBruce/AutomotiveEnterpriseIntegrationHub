using System.Diagnostics;
using System.Text.Json;
using AEIH.MockErp.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AEIH.MockErp.Api.Services;

public sealed class InventoryConflict(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed class InventoryService(MockErpDbContext db, TimeProvider clock, ILogger<InventoryService> logger)
{
    public async Task<DeliveryReceipt> ApplyAsync(InventoryBatch batch, CancellationToken token)
    {
        var started = Stopwatch.GetTimestamp();
        DeliveryReceipt receipt;
        bool replay;
        try
        {
            (receipt, replay) = await WriteAsync(batch, token);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: 1555 or 2067 })
        {
            // After rollback, only a committed matching receipt can confirm a unique-key race.
            db.ChangeTracker.Clear();
            await using var recovery = await db.Database.BeginTransactionAsync(token);
            var winner = await FindReceiptAsync(batch, token);
            if (winner == null)
                throw;
            receipt = winner;
            replay = true;
        }

        logger.LogInformation("ERP {PartnerCode} sync {SyncId} delivery {DeliveryId} correlation {CorrelationId} " +
            "replay {Replay} in {DurationMs} ms, {Inserted} inserted, {Updated} updated, {Unchanged} unchanged, {Stale} stale",
            batch.PartnerCode, batch.SyncId, batch.DeliveryId, batch.CorrelationId, replay,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds, receipt.Inserted, receipt.Updated,
            receipt.Unchanged, receipt.Stale);
        return receipt;
    }

    private async Task<DeliveryReceipt?> FindReceiptAsync(InventoryBatch batch, CancellationToken token)
    {
        var receipt = await db.DeliveryReceipts.AsNoTracking().FirstOrDefaultAsync(r =>
            r.DeliveryId == batch.DeliveryId || (r.PartnerCode == batch.PartnerCode && r.SyncId == batch.SyncId), token);
        if (receipt != null && (receipt.DeliveryId != batch.DeliveryId || receipt.SyncId != batch.SyncId ||
            receipt.PartnerCode != batch.PartnerCode || receipt.PayloadHash != batch.PayloadHash))
            throw new InventoryConflict("idempotency_conflict");
        return receipt;
    }

    private async Task<(DeliveryReceipt Receipt, bool Replay)> WriteAsync(InventoryBatch batch, CancellationToken token)
    {
        // Microsoft.Data.Sqlite starts an immediate (non-deferred) write transaction by default.
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (await FindReceiptAsync(batch, token) is { } saved)
            return (saved, true);
        if (!await db.Suppliers.AnyAsync(s => s.PartnerCode == batch.PartnerCode, token))
            throw new UnknownSupplierException();

        // One parameter for up to 10,000 keys. Drive the composite index lookup from the key set.
        var keys = JsonSerializer.Serialize(batch.Items.Select(i => new { i.Sku, i.WarehouseCode }));
        var existing = await db.SupplierInventory.FromSql($"""
            SELECT i.* FROM json_each({keys}) AS k CROSS JOIN SupplierInventory AS i
            WHERE i.PartnerCode = {batch.PartnerCode}
              AND i.Sku = json_extract(k.value, '$.Sku')
              AND i.WarehouseCode = json_extract(k.value, '$.WarehouseCode')
            """).AsNoTracking().ToDictionaryAsync(i => (i.Sku, i.WarehouseCode), token);

        var receipt = new DeliveryReceipt
        {
            DeliveryId = batch.DeliveryId, PartnerCode = batch.PartnerCode, SyncId = batch.SyncId,
            CorrelationId = batch.CorrelationId, PayloadHash = batch.PayloadHash, Status = "completed",
            Received = batch.Items.Count, CompletedAtUtc = clock.GetUtcNow()
        };
        var writes = new List<SupplierInventory>();
        foreach (var item in batch.Items)
        {
            token.ThrowIfCancellationRequested();
            existing.TryGetValue((item.Sku, item.WarehouseCode), out var current);
            var change = Plan(current, item, batch.ObservedAtUtc);
            switch (change)
            {
                case Change.Stale: receipt.Stale++; continue;
                case Change.Same: receipt.Unchanged++; continue;
                case Change.Advance: receipt.Unchanged++; break;
                case Change.Insert: receipt.Inserted++; break;
                case Change.Update: receipt.Updated++; break;
            }

            var row = current ?? new SupplierInventory
            {
                PartnerCode = batch.PartnerCode, Sku = item.Sku, WarehouseCode = item.WarehouseCode
            };
            row.AvailableQuantity = item.AvailableQuantity;
            row.Description = item.Description ?? row.Description;
            row.UnitPrice = item.UnitPrice ?? row.UnitPrice;
            row.CurrencyCode = item.CurrencyCode ?? row.CurrencyCode;
            row.SourceUpdatedAtUtc = item.SourceUpdatedAtUtc;
            row.ObservedAtUtc = batch.ObservedAtUtc;
            row.LastSyncId = batch.SyncId;
            row.LastDeliveryId = batch.DeliveryId;
            row.UpdatedAtUtc = receipt.CompletedAtUtc;
            writes.Add(row);
        }

        // The immediate composite FK needs its parent before any inventory write.
        db.DeliveryReceipts.Add(receipt);
        await db.SaveChangesAsync(token);
        foreach (var row in writes)
        {
            if (row.InventoryId == 0)
                db.SupplierInventory.Add(row);
            else
                db.SupplierInventory.Update(row);
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return (receipt, false);
    }

    public enum Change { Insert, Update, Advance, Same, Stale }

    public static Change Plan(SupplierInventory? current, InventoryInput item, DateTimeOffset observed)
    {
        if (current == null)
            return Change.Insert;
        if (observed < current.ObservedAtUtc)
            return Change.Stale;

        var same = current.AvailableQuantity == item.AvailableQuantity &&
            (item.Description == null || current.Description == item.Description) &&
            (item.UnitPrice == null || current.UnitPrice == item.UnitPrice && current.CurrencyCode == item.CurrencyCode);
        if (observed == current.ObservedAtUtc)
            return same ? Change.Same : throw new InventoryConflict("inventory_version_conflict");
        return same ? Change.Advance : Change.Update;
    }
}

internal sealed class UnknownSupplierException : Exception;
