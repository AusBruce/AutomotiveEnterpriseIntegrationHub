using System.Globalization;

namespace AEIH.MockErp.Api.Http;

internal sealed record ListOptions(int Page, int Size, string Sort, bool Descending, string? Partner,
    string? Search, string? Warehouse, int? Minimum, int? Maximum)
{
    public static ListOptions Parse(IQueryCollection query, string[] partners, bool inventory)
    {
        foreach (var (key, values) in query)
        {
            if (values.Count != 1 || !(key is "page" or "pageSize" or "sort" or "direction" or "partnerCode" or "search" ||
                inventory && key is "warehouseCode" or "minQuantity" or "maxQuantity"))
                throw ApiError.BadRequest();
        }

        string? Value(string key) => query[key].FirstOrDefault();
        int? Number(string key)
        {
            if (Value(key) is not { } text) return null;
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? n : throw ApiError.BadRequest();
        }

        try
        {
            var partner = Value("partnerCode") is { } code ? RequestValidation.Partner(code) : null;
            if (partner != null && !partners.Contains(partner))
                throw ApiError.Forbidden();
            var search = Value("search") is { } text ? RequestValidation.Text(text, 128) : null;
            var warehouse = Value("warehouseCode") is { } wh ? RequestValidation.Text(wh, 64).ToUpperInvariant() : null;
            var page = Number("page") ?? 1;
            var size = Number("pageSize") ?? 25;
            var min = Number("minQuantity");
            var max = Number("maxQuantity");
            var direction = Value("direction") ?? "asc";
            if (page < 1 || size is < 1 or > 100 || min > max || direction is not ("asc" or "desc"))
                throw ApiError.BadRequest();
            return new(page, size, Value("sort") ?? (inventory ? "sku" : "partnerCode"),
                direction == "desc", partner, search, warehouse, min, max);
        }
        catch (ApiError error) when (error.Status == 422)
        {
            throw ApiError.BadRequest();
        }
    }
}
