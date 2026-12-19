using System.Globalization;
using System.Security.Claims;
using AEIH.Core.Operations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace AEIH.Functions.Http;

public sealed record OperatorScope(Guid Actor, string[] Partners)
{
    public static OperatorScope Create(ClaimsPrincipal principal, string permission)
    {
        var ids = principal.FindAll("oid").ToArray();
        if (principal.HasClaim("idtyp", "app") || ids.Length != 1 ||
            !Guid.TryParseExact(ids[0].Value, "D", out var actor) || actor == Guid.Empty ||
            !principal.FindAll("scp").Any(c => c.Value.Split(' ').Contains("Operations.Access")))
            throw new OperationFault(403, "forbidden");

        var roles = principal.FindAll("roles").Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
        var partners = new[] { "oem-a", "oem-b" }.Where(p =>
            roles.Contains($"Operations.Read.{p}") && roles.Contains($"Operations.{permission}.{p}")).ToArray();
        return partners.Length == 0 ? throw new OperationFault(403, "forbidden") : new(actor, partners);
    }

    public string[] Select(string? partner, bool individual)
    {
        if (partner == null) return Partners;
        if (!Partners.Contains(partner))
            throw individual ? OperationFault.Missing() : new OperationFault(403, "forbidden");
        return [partner];
    }
}

public sealed record OperationQuery(string? Partner, int Page, int Size, string Sort, bool Descending,
    string? Search, string? Warehouse, int? Minimum, int? Maximum, DateTimeOffset? From, DateTimeOffset? To,
    string? Ingestion, string? Delivery)
{
    public static readonly IReadOnlyList<string> IngestionStates =
        ["in_progress", "succeeded", "partially_succeeded", "failed"];
    public static readonly IReadOnlyList<string> DeliveryStates = ["not_applicable", "not_recorded",
        "pending", "in_progress", "no_items", "delivered", "retry_pending", "confirmation_unknown", "failed_permanent"];

    public long Offset => (long)(Page - 1) * Size;

    public static Guid Id(string text) =>
        text.Length == 36 && Guid.TryParseExact(text, "D", out var id) && id != Guid.Empty
            ? id : throw OperationFault.Invalid();

    public static string PartnerCode(string text) =>
        text.Length is > 0 and <= 64 && text.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? text.ToLowerInvariant() : throw OperationFault.Invalid();

    public static OperationQuery Parse(HttpRequest request, string resource)
    {
        if (HttpMethods.IsGet(request.Method) && (request.ContentLength > 0 ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true))
            throw OperationFault.Invalid();
        var names = resource switch
        {
            "overview" => "partnerCode fromUtc toUtc",
            "runs" => "partnerCode page pageSize sort direction fromUtc toUtc ingestionStatus deliveryState",
            "suppliers" => "partnerCode page pageSize sort direction search",
            "inventory" => "partnerCode page pageSize sort direction search warehouseCode minQuantity maxQuantity",
            "canonical" or "rejections" => "partnerCode page pageSize",
            "settings" => "",
            _ => "partnerCode"
        };
        var allowed = names.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (key, values) in request.Query)
            if (!allowed.Contains(key) || values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
                throw OperationFault.Invalid();

        string? Value(string name) => request.Query[name].FirstOrDefault();
        int? Number(string name) => Value(name) is not { } text ? null :
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? n : throw OperationFault.Invalid();
        string? Text(string name, int max) => Value(name) is not { } text ? null :
            text.Contains('\0') || text.EnumerateRunes().Count() > max ? throw OperationFault.Invalid() : text.Trim();
        DateTimeOffset? Date(string name) => Value(name) is not { } text ? null :
            DateTimeOffset.TryParseExact(text, ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"],
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant) && !text.EndsWith(".Z", StringComparison.Ordinal)
                ? instant : throw OperationFault.Invalid();

        var partner = Value("partnerCode") is { } code ? PartnerCode(code) : null;
        if (partner == null && resource is not ("overview" or "runs" or "inventory" or "suppliers" or "settings"))
            throw OperationFault.Invalid();
        string[] sorts = resource switch
        {
            "inventory" => ["sku", "inventoryId", "partnerCode", "warehouseCode", "availableQuantity", "observedAtUtc"],
            "suppliers" => ["partnerCode", "displayName"],
            _ => ["acceptedAtUtc"]
        };
        var sort = Value("sort") ?? sorts[0];
        var direction = Value("direction") ?? (resource is "runs" or "overview" ? "desc" : "asc");
        var page = Number("page") ?? 1;
        var size = Number("pageSize") ?? 25;
        var min = Number("minQuantity");
        var max = Number("maxQuantity");
        var from = Date("fromUtc");
        var to = Date("toUtc");
        var ingestion = Value("ingestionStatus");
        var delivery = Value("deliveryState");
        if (page < 1 || size is < 1 or > 100 || min > max || from >= to || !sorts.Contains(sort) ||
            direction is not ("asc" or "desc") || ingestion != null && !IngestionStates.Contains(ingestion) ||
            delivery != null && !DeliveryStates.Contains(delivery))
            throw OperationFault.Invalid();
        return new(partner, page, size, sort, direction == "desc", Text("search", 128),
            Text("warehouseCode", 64)?.ToUpperInvariant(), min, max, from, to, ingestion, delivery);
    }

    public object Slice<T>(IEnumerable<T> source)
    {
        var all = source.ToArray();
        var items = Offset >= all.Length ? Array.Empty<T>() : all.Skip((int)Offset).Take(Size).ToArray();
        return new { items, page = Page, pageSize = Size, totalCount = all.Length, totalPages = (all.Length + Size - 1) / Size };
    }
}
