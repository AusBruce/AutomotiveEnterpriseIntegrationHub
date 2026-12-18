using System.Globalization;
using AEIH.MockErp.Api.Services;

namespace AEIH.MockErp.Api.Http;

internal static class InventoryEndpoints
{
    public static void MapInventory(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1").RequireAuthorization();
        group.MapGet("/suppliers", (HttpContext context, InventoryQueries queries, CancellationToken token) =>
        {
            var partners = Scope(context, allowQuery: true);
            return queries.SuppliersAsync(partners, ListOptions.Parse(context.Request.Query, partners, false), token);
        });
        group.MapGet("/supplier-inventory", (HttpContext context, InventoryQueries queries, CancellationToken token) =>
        {
            var partners = Scope(context, allowQuery: true);
            return queries.ListAsync(partners, ListOptions.Parse(context.Request.Query, partners, true), token);
        });
        group.MapGet("/supplier-inventory/{id}", (string id, HttpContext context, InventoryQueries queries, CancellationToken token) =>
        {
            var partners = Scope(context);
            if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var key) ||
                key is < 1 or > 9007199254740991)
                throw ApiError.BadRequest();
            return queries.ItemAsync(partners, key, token);
        });
        group.MapGet("/deliveries/{deliveryId}", (string deliveryId, HttpContext context, InventoryQueries queries, CancellationToken token) =>
        {
            var partners = Scope(context);
            if (!RequestValidation.TryUuid(deliveryId, out var key) || key == Guid.Empty)
                throw ApiError.BadRequest();
            return queries.ReceiptAsync(partners, key, token);
        });
        group.MapPost("/supplier-inventory/batches", async (HttpContext context, InventoryService service, CancellationToken token) =>
        {
            var batch = await BatchReader.ReadAsync(context.Request, Scope(context, "write"), token);
            return ReceiptDto.From(await service.ApplyAsync(batch, token));
        });
    }

    private static string[] Scope(HttpContext context, string permission = "read", bool allowQuery = false)
    {
        if (!context.User.HasClaim("permission", permission))
            throw ApiError.Forbidden();
        if (permission == "read")
            RequestValidation.CheckGet(context, allowQuery);
        return context.User.FindAll("partner").Select(c => c.Value).ToArray();
    }
}
