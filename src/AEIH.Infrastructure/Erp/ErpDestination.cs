using System.Globalization;
using System.Diagnostics;
using System.Net.Http.Headers;
using AEIH.Core.Integration;
using Microsoft.Extensions.Logging;

namespace AEIH.Infrastructure.Erp;

internal sealed class ErpDestination(IHttpClientFactory clients, Uri origin, string credential,
    ILogger<IErpDestination> logger, TimeProvider clock) : IErpDestination
{
    public IFrozenErpBatch Prepare(VerifiedInventorySnapshot snapshot, Guid deliveryId) =>
        new FrozenErpBatch(snapshot, deliveryId);

    public Task<ErpResult> SubmitAsync(IFrozenErpBatch batch, CancellationToken cancellationToken) =>
        SendAsync(batch, HttpMethod.Post, cancellationToken);

    public Task<ErpResult> LookupAsync(IFrozenErpBatch batch, CancellationToken cancellationToken) =>
        SendAsync(batch, HttpMethod.Get, cancellationToken);

    private async Task<ErpResult> SendAsync(IFrozenErpBatch batch, HttpMethod method, CancellationToken caller)
    {
        caller.ThrowIfCancellationRequested();
        if (batch is not FrozenErpBatch)
            throw new ErpMappingException();

        var started = Stopwatch.GetTimestamp();
        var post = method == HttpMethod.Post;
        var path = post ? "/api/v1/supplier-inventory/batches" : $"/api/v1/deliveries/{batch.DeliveryId:D}";
        using var request = new HttpRequestMessage(method, new Uri(origin, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        request.Headers.Add("X-Correlation-ID", batch.CorrelationId.ToString("D"));
        if (post)
        {
            request.Headers.Add("Idempotency-Key", batch.DeliveryId.ToString("D"));
            request.Content = new ByteArrayContent(batch.CopyBody());
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        }

        using var client = clients.CreateClient(ErpRegistration.ClientName);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        ErpResult result;
        int? status = null;
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token)
                .ConfigureAwait(false);
            status = (int)response.StatusCode;
            if (status == 200)
            {
                var receipt = await ErpResponseReader.ConfirmAsync(response.Content, batch, budget.Token).ConfigureAwait(false);
                result = receipt == null
                    ? new(ErpOutcome.ConfirmationUnknown, "invalid_confirmation", status)
                    : new(ErpOutcome.Confirmed, "completed", status, Receipt: receipt);
            }
            else
            {
                result = Classify(response, post);
                if (post && status == 409)
                {
                    var code = await ErpResponseReader.ConflictAsync(response.Content, batch.CorrelationId, budget.Token)
                        .ConfigureAwait(false);
                    result = result with { Code = code };
                }
            }
            budget.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (caller.IsCancellationRequested)
        {
            Log(new ErpResult(ErpOutcome.ConfirmationUnknown, "cancelled", status));
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or HttpRequestException or IOException)
        {
            caller.ThrowIfCancellationRequested();
            var timeout = budget.IsCancellationRequested || ex is OperationCanceledException or TimeoutException;
            result = post && status == 409
                ? new(ErpOutcome.PermanentRefusal, "write_refused", status)
                : new(ErpOutcome.ConfirmationUnknown, timeout ? "timeout" : "transport_failure", status);
        }
        Log(result);
        return result;

        void Log(ErpResult outcome) =>
            logger.LogInformation("ERP {Method} partner {PartnerCode} sync {SyncId} delivery {DeliveryId} " +
                "correlation {CorrelationId} status {StatusCode} outcome {Outcome} code {Code} duration {DurationMs} ms",
                method.Method, batch.PartnerCode, batch.SyncId, batch.DeliveryId, batch.CorrelationId,
                outcome.StatusCode, outcome.Outcome, outcome.Code, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private ErpResult Classify(HttpResponseMessage response, bool post)
    {
        // The ERP emits seconds. Accept HTTP dates from intermediaries without rounding down.
        var status = (int)response.StatusCode;
        int? delay = null;
        if (status is 429 or 503 && response.Headers.NonValidated.TryGetValues("Retry-After", out var values) &&
            values.Count == 1 && values.First() is { Length: > 0 } value)
        {
            if (value.All(char.IsAsciiDigit))
                delay = int.TryParse(value, out var parsed) ? parsed : int.MaxValue;
            else if (DateTimeOffset.TryParseExact(value, "r", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var date))
                delay = (int)Math.Clamp(Math.Ceiling((date - clock.GetUtcNow()).TotalSeconds), 0, int.MaxValue);
        }
        if (!post)
            return new(ErpOutcome.ConfirmationUnknown, status == 404 ? "receipt_absent" : "lookup_unavailable", status, delay);
        return status switch
        {
            400 => new(ErpOutcome.PermanentRefusal, "invalid_request", status),
            401 => new(ErpOutcome.PermanentRefusal, "unauthorized", status),
            403 => new(ErpOutcome.PermanentRefusal, "forbidden", status),
            404 => new(ErpOutcome.PermanentRefusal, "supplier_not_found", status),
            409 => new(ErpOutcome.PermanentRefusal, "write_refused", status),
            413 => new(ErpOutcome.PermanentRefusal, "payload_too_large", status),
            415 => new(ErpOutcome.PermanentRefusal, "unsupported_media_type", status),
            422 => new(ErpOutcome.PermanentRefusal, "validation_failed", status),
            429 => new(ErpOutcome.TransientRefusal, "rate_limited", status, delay),
            _ => new(ErpOutcome.ConfirmationUnknown, "unconfirmed_response", status, delay)
        };
    }
}
