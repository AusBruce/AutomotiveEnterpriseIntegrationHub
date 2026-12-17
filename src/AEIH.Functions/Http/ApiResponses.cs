using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEIH.Core.Integration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AEIH.Functions.Http;

internal static class ApiResponses
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static JsonResult FromSync(HttpRequest request, InventorySyncResult result)
    {
        if (result.RetryAfterSeconds is > 0 and var delay)
        {
            request.HttpContext.Response.Headers.RetryAfter = delay.ToString(CultureInfo.InvariantCulture);
        }

        if (result.StatusCode == 200 && result.Counts is { } counts)
        {
            SetCorrelationHeader(request, result.CorrelationId);
            return new JsonResult(new
            {
                result.SyncId,
                result.CorrelationId,
                result.PartnerCode,
                Status = result.Code,
                counts.Received,
                counts.Accepted,
                counts.Filtered,
                counts.Rejected
            }, Json) { StatusCode = 200 };
        }

        return Error(request, result.StatusCode, result.Code, result.CorrelationId, result.SyncId);
    }

    public static JsonResult Unauthorized(HttpRequest request, Guid? correlationId = null)
    {
        request.HttpContext.Response.Headers.WWWAuthenticate = "Bearer";
        return Error(request, 401, "unauthorized", correlationId);
    }

    public static JsonResult Error(HttpRequest request, int status, string code, Guid? correlationId, Guid? syncId = null)
    {
        SetCorrelationHeader(request, correlationId);
        var message = code switch
        {
            "invalid_request" => "The request body, partner code or headers are invalid.",
            "unauthorized" => "A valid access token is required.",
            "forbidden" => "The caller is not authorized for this partner.",
            "partner_not_found" => "The partner is unknown or disabled.",
            "sync_in_progress" => "A sync with this key is in progress.",
            "idempotency_conflict" => "The idempotency key was already used for a different request.",
            "too_many_requests" => "Too many requests.",
            "upstream_throttled" => "The OEM throttled the inventory request.",
            "upstream_error" => "The OEM inventory request failed.",
            "invalid_upstream_payload" => "The OEM payload is invalid or exceeds the supported limits.",
            "storage_unavailable" => "The sync outcome could not be confirmed. Retry the original key.",
            "upstream_timeout" => "The OEM inventory request timed out.",
            _ => "The inventory request failed."
        };
        return new JsonResult(new { Code = code, Message = message, CorrelationId = correlationId, SyncId = syncId }, Json)
        {
            StatusCode = status
        };
    }

    private static void SetCorrelationHeader(HttpRequest request, Guid? correlationId)
    {
        if (correlationId is { } id)
        {
            request.HttpContext.Response.Headers["X-Correlation-ID"] = id.ToString("D");
        }
    }
}
