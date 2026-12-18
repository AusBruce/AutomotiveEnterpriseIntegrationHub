using System.Globalization;
using System.Text.Json;
using AEIH.Core.Integration;

namespace AEIH.Infrastructure.Erp;

internal static class ErpResponseReader
{
    private const int MaxBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true
    };

    private sealed record ReceiptDto(string DeliveryId, string SyncId, string CorrelationId, string PartnerCode,
        string PayloadHash, string Status, int Received, int Inserted, int Updated, int Unchanged, int Stale,
        string CompletedAtUtc);

    private sealed record ErrorDto(string Code, string Message, Guid CorrelationId);

    public static async Task<string> ConflictAsync(HttpContent content, Guid correlation, CancellationToken token)
    {
        var error = await ReadAsync<ErrorDto>(content, token).ConfigureAwait(false);
        return error != null && error.CorrelationId == correlation && !string.IsNullOrWhiteSpace(error.Message) &&
            error.Code is "idempotency_conflict" or "inventory_version_conflict" ? error.Code : "write_refused";
    }

    private static async Task<T?> ReadAsync<T>(HttpContent content, CancellationToken token) where T : class
    {
        if (!string.Equals(content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            content.Headers.ContentLength > MaxBytes)
            return null;

        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[MaxBytes + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false,
            cancellationToken: token).ConfigureAwait(false);
        if (length > MaxBytes)
            return null;

        try
        {
            return JsonSerializer.Deserialize<T>(buffer.AsSpan(0, length), Strict);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task<ErpReceipt?> ConfirmAsync(HttpContent content, IFrozenErpBatch batch, CancellationToken token)
    {
        var r = await ReadAsync<ReceiptDto>(content, token).ConfigureAwait(false);
        if (r == null || r.DeliveryId != batch.DeliveryId.ToString("D") || r.SyncId != batch.SyncId.ToString("D") ||
            r.CorrelationId != batch.CorrelationId.ToString("D") || r.PartnerCode != batch.PartnerCode ||
            r.PayloadHash != batch.PayloadHash || r.Status != "completed" || r.Received != batch.Accepted ||
            r.Inserted < 0 || r.Updated < 0 || r.Unchanged < 0 || r.Stale < 0 ||
            (long)r.Inserted + r.Updated + r.Unchanged + r.Stale != r.Received ||
            r.CompletedAtUtc is not { Length: >= 20 and <= 28 } text ||
            (text.Length != 20 && (text.Length < 22 || text[19] != '.')) ||
            !DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var completed))
            return null;

        return new ErpReceipt(batch.DeliveryId, batch.SyncId, batch.CorrelationId, r.PartnerCode,
            r.PayloadHash, r.Status, r.Received, r.Inserted, r.Updated, r.Unchanged, r.Stale, completed);
    }
}
