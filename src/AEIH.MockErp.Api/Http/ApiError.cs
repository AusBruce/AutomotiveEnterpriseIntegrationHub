using AEIH.MockErp.Api.Services;
using Microsoft.Data.Sqlite;

namespace AEIH.MockErp.Api.Http;

internal sealed class ApiError(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public static ApiError BadRequest() => new(400, "invalid_request");
    public static ApiError Forbidden() => new(403, "forbidden");
    public static ApiError Invalid() => new(422, "validation_failed");

    public static async Task HandleAsync(HttpContext context, RequestDelegate next, ILogger logger)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
        {
            var error = ex switch
            {
                ApiError known => known,
                InventoryConflict conflict => new ApiError(409, conflict.Code),
                UnknownSupplierException => new ApiError(404, "supplier_not_found"),
                BadHttpRequestException { StatusCode: 413 } => new ApiError(413, "payload_too_large"),
                BadHttpRequestException => BadRequest(),
                _ when ex.GetBaseException() is SqliteException { SqliteErrorCode: 5 or 6 } =>
                    new ApiError(503, "temporarily_unavailable"),
                _ => new ApiError(500, "internal_error")
            };
            logger.LogWarning("ERP request {CorrelationId} returned {Status} {Code}",
                context.TraceIdentifier, error.Status, error.Code);
            context.Response.StatusCode = error.Status;
            await context.Response.WriteAsJsonAsync(new
            {
                code = error.Code,
                message = error.Status == 422 ? "Invalid inventory batch." : "The request could not be completed.",
                correlationId = context.TraceIdentifier
            }, context.RequestAborted);
        }
    }
}
