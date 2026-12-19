using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using AEIH.Core.Operations;

namespace AEIH.Infrastructure.Erp;

internal sealed class ErpQueries(IHttpClientFactory clients, Uri origin, string credential) : IErpQueries
{
    private sealed record Suppliers(SupplierName[] Items, int Page, int PageSize, int TotalCount, int TotalPages);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };

    private static OperationFault Invalid() => new(502, "invalid_upstream_response");

    public async Task<SupplierName?> SupplierAsync(string partner, string? search, Guid correlation, CancellationToken token)
    {
        var page = await GetAsync<Suppliers>("suppliers", new() { ["partnerCode"] = partner, ["search"] = search },
            correlation, token);
        if (page.Items == null || page.TotalCount != page.Items.Length || page.TotalCount > 1 || page.Page != 1 ||
            page.PageSize != 25 || page.TotalPages != page.TotalCount || page.TotalCount == 0 && search == null ||
            page.Items.Any(x => x?.PartnerCode != partner || string.IsNullOrWhiteSpace(x.DisplayName)))
            throw Invalid();
        return page.Items.SingleOrDefault();
    }

    public async Task<AvailabilityPage> InventoryAsync(IReadOnlyList<string> partners, InventoryFilter filter,
        Guid correlation, CancellationToken token)
    {
        // The entire registered local ERP scope is exactly A and B. Never trim a broader page.
        var full = partners.Count == 2 && partners.Contains("oem-a") && partners.Contains("oem-b");
        if (!full && (partners.Count != 1 || partners[0] is not ("oem-a" or "oem-b")))
            throw new OperationFault(400, "partner_required");
        var page = await GetAsync<AvailabilityPage>("supplier-inventory", new()
        {
            ["partnerCode"] = full ? null : partners[0],
            ["page"] = filter.Page.ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = filter.PageSize.ToString(CultureInfo.InvariantCulture),
            ["direction"] = filter.Descending ? "desc" : "asc", ["sort"] = filter.Sort,
            ["warehouseCode"] = filter.WarehouseCode, ["search"] = filter.Search,
            ["minQuantity"] = filter.MinQuantity?.ToString(CultureInfo.InvariantCulture),
            ["maxQuantity"] = filter.MaxQuantity?.ToString(CultureInfo.InvariantCulture)
        }, correlation, token);
        if (page.Items == null || page.Page != filter.Page || page.PageSize != filter.PageSize ||
            page.TotalCount is < 0 or > 9007199254740991 ||
            page.TotalPages != (page.TotalCount + page.PageSize - 1) / page.PageSize ||
            page.Items.Length != Math.Clamp(page.TotalCount - (page.Page - 1L) * page.PageSize, 0, page.PageSize) ||
            page.Items.Any(x => x == null || !partners.Contains(x.PartnerCode) || x.InventoryId is < 1 or > 9007199254740991 ||
                x.AvailableQuantity < 0 || string.IsNullOrWhiteSpace(x.Sku) || string.IsNullOrWhiteSpace(x.WarehouseCode) ||
                x.ObservedAtUtc.Kind != DateTimeKind.Utc || x.UpdatedAtUtc.Kind != DateTimeKind.Utc ||
                x.SourceUpdatedAtUtc is { Kind: not DateTimeKind.Utc } || x.UnitPrice < 0 ||
                x.UnitPrice?.ToString("0.############################", CultureInfo.InvariantCulture) != x.UnitPriceText ||
                (x.UnitPrice == null) != (x.CurrencyCode == null)))
            throw Invalid();
        return page;
    }

    private async Task<T> GetAsync<T>(string resource, Dictionary<string, string?> values,
        Guid correlation, CancellationToken token) where T : class
    {
        var query = string.Join("&", values.Where(v => v.Value != null)
            .Select(v => v.Key + "=" + Uri.EscapeDataString(v.Value!)));
        using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, $"/api/v1/{resource}?{query}"));
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        message.Headers.Add("X-Correlation-ID", correlation.ToString("D"));
        using var client = clients.CreateClient(ErpRegistration.ClientName);
        try
        {
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token);
            int? retry = response.Headers.RetryAfter?.Delta?.TotalSeconds is >= 0 and <= int.MaxValue and var seconds
                ? (int)seconds : null;
            var status = (int)response.StatusCode;
            if (status == 429) throw new OperationFault(429, "rate_limited", retry);
            if (status == 504) throw new OperationFault(504, "timeout");
            if (status >= 500) throw new OperationFault(503, "erp_unavailable", status == 503 ? retry : null);
            const int limit = 1024 * 1024;
            if (status != 200 || response.Content.Headers.ContentType?.MediaType != "application/json" ||
                response.Content.Headers.ContentLength > limit) throw Invalid();
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            var bytes = new byte[limit + 1];
            var read = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token);
            if (read > limit) throw Invalid();
            return JsonSerializer.Deserialize<T>(bytes.AsSpan(0, read), Json) ?? throw Invalid();
        }
        catch (JsonException) { throw Invalid(); }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new OperationFault(503, "erp_unavailable");
        }
    }
}
