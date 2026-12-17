using System.Net.Http.Headers;
using System.Text.Json;
using AEIH.Core.Integration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace AEIH.Functions.Http;

public sealed class InventorySyncFunction(InventorySyncService sync, ApiAccess access)
{
    [Function("InventorySync")]
    public async Task<IActionResult> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/inventory/{partnerCode}/sync")] HttpRequest request,
        string partnerCode, CancellationToken cancellationToken)
    {
        var correlationHeader = request.Headers["X-Correlation-ID"];
        var hasCorrelation = correlationHeader.Count != 0;
        var validCorrelation = Guid.TryParseExact(correlationHeader.ToString(), "D", out var suppliedCorrelation) &&
            correlationHeader.Count == 1;
        var correlationId = validCorrelation ? suppliedCorrelation : Guid.NewGuid();
        var principal = await access.AuthenticateAsync(request.HttpContext).ConfigureAwait(false);
        if (principal is null)
        {
            return ApiResponses.Unauthorized(request, correlationId);
        }

        var partner = InventorySyncRequest.NormalizePartnerCode(partnerCode);
        if (partner is null || (hasCorrelation && !validCorrelation))
        {
            return ApiResponses.Error(request, 400, "invalid_request", correlationId);
        }

        if (!access.CanSync(principal, partner))
        {
            return ApiResponses.Error(request, 403, "forbidden", correlationId);
        }

        var keyHeader = request.Headers["Idempotency-Key"];
        var key = keyHeader.ToString();
        using var work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, request.HttpContext.RequestAborted);
        if (keyHeader.Count != 1 || !InventorySyncRequest.IsValidIdempotencyKey(key) ||
            !MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType) ||
            !string.Equals(contentType.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            !await HasEmptyJsonObjectAsync(request.Body, work.Token).ConfigureAwait(false))
        {
            return ApiResponses.Error(request, 400, "invalid_request", correlationId);
        }

        var result = await sync.SyncAsync(new InventorySyncRequest(partner, key, correlationId), work.Token).ConfigureAwait(false);
        return ApiResponses.FromSync(request, result);
    }

    private static async Task<bool> HasEmptyJsonObjectAsync(Stream body, CancellationToken cancellationToken)
    {
        try
        {
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            return json.RootElement.ValueKind == JsonValueKind.Object && !json.RootElement.EnumerateObject().MoveNext();
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
