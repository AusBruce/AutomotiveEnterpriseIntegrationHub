using System.Linq.Expressions;
using AEIH.MockErp.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AEIH.MockErp.Api.Http;

internal sealed class InventoryQueries(MockErpDbContext db)
{
    private static readonly Expression<Func<SupplierInventory, InventoryDto>> Project = row =>
        new InventoryDto(row.InventoryId, row.PartnerCode, row.Sku, row.WarehouseCode, row.AvailableQuantity,
            row.Description, row.UnitPrice, row.CurrencyCode,
            row.SourceUpdatedAtUtc.HasValue ? row.SourceUpdatedAtUtc.Value.UtcDateTime : null,
            row.ObservedAtUtc.UtcDateTime, row.UpdatedAtUtc.UtcDateTime);

    private IQueryable<SupplierInventory> Inventory(string[] partners) =>
        db.SupplierInventory.AsNoTracking().Where(i => partners.Contains(i.PartnerCode));

    public async Task<InventoryDto> ItemAsync(string[] partners, long id, CancellationToken token) =>
        await Inventory(partners).Where(i => i.InventoryId == id).Select(Project).SingleOrDefaultAsync(token)
        ?? throw new ApiError(404, "inventory_not_found");

    public async Task<ReceiptDto> ReceiptAsync(string[] partners, Guid id, CancellationToken token)
    {
        var receipt = await db.DeliveryReceipts.AsNoTracking()
            .SingleOrDefaultAsync(r => partners.Contains(r.PartnerCode) && r.DeliveryId == id, token);
        return receipt == null ? throw new ApiError(404, "delivery_not_found") : ReceiptDto.From(receipt);
    }

    public Task<Page<SupplierDto>> SuppliersAsync(string[] partners, ListOptions options, CancellationToken token)
    {
        var rows = db.Suppliers.AsNoTracking().Where(s => partners.Contains(s.PartnerCode));
        if (options.Partner != null)
            rows = rows.Where(s => s.PartnerCode == options.Partner);
        if (options.Search != null)
        {
            var pattern = Literal(options.Search);
            rows = rows.Where(s => EF.Functions.Like(s.PartnerCode, pattern, "!") ||
                EF.Functions.Like(s.DisplayName, pattern, "!"));
        }
        var ordered = options.Sort switch
        {
            "partnerCode" => Sort(rows, s => s.PartnerCode, options.Descending),
            "displayName" => Sort(rows, s => s.DisplayName, options.Descending),
            _ => throw ApiError.BadRequest()
        };
        return ReadPageAsync(ordered.ThenBy(s => s.PartnerCode).Select(s => new SupplierDto(s.PartnerCode, s.DisplayName)),
            options, token);
    }

    public Task<Page<InventoryDto>> ListAsync(string[] partners, ListOptions options, CancellationToken token)
    {
        var rows = Inventory(partners);
        if (options.Partner != null)
            rows = rows.Where(i => i.PartnerCode == options.Partner);
        if (options.Warehouse != null)
            rows = rows.Where(i => i.WarehouseCode == options.Warehouse);
        if (options.Minimum.HasValue)
            rows = rows.Where(i => i.AvailableQuantity >= options.Minimum);
        if (options.Maximum.HasValue)
            rows = rows.Where(i => i.AvailableQuantity <= options.Maximum);
        if (options.Search != null)
        {
            var pattern = Literal(options.Search);
            rows = rows.Where(i => EF.Functions.Like(i.Sku, pattern, "!") ||
                EF.Functions.Like(i.Description, pattern, "!"));
        }
        var ordered = options.Sort switch
        {
            "sku" => Sort(rows, i => i.Sku, options.Descending),
            "inventoryId" => Sort(rows, i => i.InventoryId, options.Descending),
            "partnerCode" => Sort(rows, i => i.PartnerCode, options.Descending),
            "warehouseCode" => Sort(rows, i => i.WarehouseCode, options.Descending),
            "availableQuantity" => Sort(rows, i => i.AvailableQuantity, options.Descending),
            "observedAtUtc" => Sort(rows, i => i.ObservedAtUtc, options.Descending),
            _ => throw ApiError.BadRequest()
        };
        return ReadPageAsync(ordered.ThenBy(i => i.InventoryId).Select(Project), options, token);
    }

    private static string Literal(string text) =>
        "%" + text.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";

    private static IOrderedQueryable<T> Sort<T, TKey>(IQueryable<T> rows, Expression<Func<T, TKey>> field, bool desc) =>
        desc ? rows.OrderByDescending(field) : rows.OrderBy(field);

    private async Task<Page<T>> ReadPageAsync<T>(IQueryable<T> rows, ListOptions options, CancellationToken token)
    {
        await db.Database.OpenConnectionAsync(token);
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        // Deferred reads keep count and page in one snapshot without reserving a writer.
        await using var snapshot = connection.BeginTransaction(deferred: true);
        await using var enlisted = await db.Database.UseTransactionAsync(snapshot, token);
        var total = await rows.LongCountAsync(token);
        var offset = ((long)options.Page - 1) * options.Size;
        var items = offset >= total ? [] : await rows.Skip(checked((int)offset)).Take(options.Size).ToListAsync(token);
        await snapshot.CommitAsync(token);
        return new Page<T>(items, options.Page, options.Size, total);
    }
}
