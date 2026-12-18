using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEIH.MockErp.Api.Services;
using static AEIH.MockErp.Api.Http.RequestValidation;

namespace AEIH.MockErp.Api.Http;

internal static class BatchReader
{
    public const int MaxBytes = 32 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static async Task<InventoryBatch> ReadAsync(HttpRequest request, string[] partners, CancellationToken token)
    {
        if (request.Query.Count != 0 || request.Headers["Idempotency-Key"].Count != 1 ||
            request.Headers["X-Correlation-ID"].Count != 1 || request.Headers.ContentType.Count > 1 ||
            request.Headers.ContentEncoding.Count > 1)
            throw ApiError.BadRequest();

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) ||
            !string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            (type.CharSet != null && !type.CharSet.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase)) ||
            (request.Headers.ContentEncoding.Count != 0 &&
             !request.Headers.ContentEncoding.ToString().Equals("identity", StringComparison.OrdinalIgnoreCase)))
            throw new ApiError(415, "unsupported_media_type");

        var bytes = await ReadBodyAsync(request, token);
        BatchRequest body;
        try
        {
            body = JsonSerializer.Deserialize<BatchRequest>(bytes.Span, Json) ?? throw ApiError.BadRequest();
        }
        catch (JsonException)
        {
            throw ApiError.BadRequest();
        }

        var partner = Partner(body.PartnerCode);
        if (!partners.Contains(partner))
            throw ApiError.Forbidden();
        var deliveryId = Identifier(body.DeliveryId);
        if (request.Headers["Idempotency-Key"].ToString() != deliveryId.ToString("D"))
            throw ApiError.BadRequest();
        if (Integer(body.SchemaVersion) != 1 || body.Items is not { Length: >= 1 and <= 10000 })
            throw ApiError.Invalid();

        var items = new List<InventoryInput>(body.Items.Length);
        var keys = new HashSet<(string, string)>();
        foreach (var row in body.Items)
        {
            token.ThrowIfCancellationRequested();
            if (row == null)
                throw ApiError.Invalid();
            var sku = Text(row.Sku, 128);
            var warehouse = Text(row.WarehouseCode, 64).ToUpperInvariant();
            if (!keys.Add((sku, warehouse)))
                throw ApiError.Invalid();

            var price = WirePrice.Parse(row.UnitPrice);
            if (price.HasValue != (row.CurrencyCode != null) ||
                row.CurrencyCode is { } currency && (currency.Length != 3 || !currency.All(char.IsAsciiLetter)))
                throw ApiError.Invalid();

            var description = row.Description == null ? null : Text(row.Description, 512, optional: true);
            items.Add(new InventoryInput(sku, warehouse, Integer(row.AvailableQuantity),
                description is "" ? null : description, price, row.CurrencyCode?.ToUpperInvariant(),
                row.SourceUpdatedAtUtc == null ? null : Instant(row.SourceUpdatedAtUtc)));
        }

        return new InventoryBatch(deliveryId, Identifier(body.SyncId), Guid.Parse(request.HttpContext.TraceIdentifier),
            Convert.ToHexStringLower(SHA256.HashData(bytes.Span)), partner, Instant(body.ObservedAtUtc), items);
    }

    private static async Task<ReadOnlyMemory<byte>> ReadBodyAsync(HttpRequest request, CancellationToken token)
    {
        if (request.ContentLength > MaxBytes)
            throw new ApiError(413, "payload_too_large");
        using var body = new MemoryStream();
        var buffer = new byte[65536];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, token)) > 0)
        {
            if (body.Length + read > MaxBytes)
                throw new ApiError(413, "payload_too_large");
            body.Write(buffer, 0, read);
        }
        return body.GetBuffer().AsMemory(0, (int)body.Length);
    }

    private static int Integer(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            throw ApiError.Invalid();
        if (value.ValueKind != JsonValueKind.Number)
            throw ApiError.BadRequest();
        return value.TryGetInt32(out var result) && result >= 0 ? result : throw ApiError.Invalid();
    }

    private static Guid Identifier(string? value) =>
        TryUuid(value, out var id) && id != Guid.Empty ? id : throw ApiError.Invalid();

    private static DateTimeOffset Instant(string? value)
    {
        if (value is not { Length: >= 20 and <= 28 } || (value.Length != 20 && (value.Length < 22 || value[19] != '.')) ||
            !DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var instant))
            throw ApiError.Invalid();
        return instant;
    }
}
