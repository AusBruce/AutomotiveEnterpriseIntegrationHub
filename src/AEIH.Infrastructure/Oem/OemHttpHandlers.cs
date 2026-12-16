using System.Diagnostics;
using System.Net;
using AEIH.Core.Inventory;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace AEIH.Infrastructure.Oem;

internal sealed class OemHttpRequestState(long startedAt, CancellationToken callerToken, string? correlationId)
{
    public static readonly HttpRequestOptionsKey<OemHttpRequestState> Key = new("AEIH.OemRequest");
    public long StartedAt { get; } = startedAt;
    public CancellationToken CallerToken { get; } = callerToken;
    public string? CorrelationId { get; } = correlationId;
    public int Attempts { get; set; }
    public int? LastStatusCode { get; set; }
    public string LastClassification { get; set; } = nameof(OemFailureKind.UpstreamError);
}

internal sealed class OemRequestLogHandler(string partnerCode, TimeProvider clock, ILogger<OemRequestLogHandler> logger)
    : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var activity = Activity.Current;
        var correlationId = Guid.TryParse(activity?.GetTagItem("aeih.correlation_id") as string, out var id)
            ? id.ToString()
            : activity is { IdFormat: ActivityIdFormat.W3C } ? activity.TraceId.ToHexString() : null;
        var state = new OemHttpRequestState(clock.GetTimestamp(), cancellationToken, correlationId);
        request.Options.Set(OemHttpRequestState.Key, state);
        string? terminalClassification = null;

        try
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is BrokenCircuitException or TimeoutRejectedException)
        {
            terminalClassification = exception is BrokenCircuitException ? "CircuitOpen" : nameof(OemFailureKind.Timeout);
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            terminalClassification = "CallerCancelled";
            throw;
        }
        finally
        {
            var classification = terminalClassification ?? state.LastClassification;
            logger.Log(classification == "Success" ? LogLevel.Information : LogLevel.Warning,
                "OEM request for {PartnerCode} with correlation {CorrelationId}, last status {StatusCode}, attempts {Attempts}, duration {DurationMs} ms, classification {FailureClassification}",
                partnerCode, state.CorrelationId, state.LastStatusCode, state.Attempts,
                clock.GetElapsedTime(state.StartedAt).TotalMilliseconds, classification);
        }
    }
}

internal sealed class OemHttpAttemptHandler(string partnerCode, TimeProvider clock, ILogger<OemHttpAttemptHandler> logger)
    : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Options.TryGetValue(OemHttpRequestState.Key, out var state);
        var retryAttempt = state is null ? 0 : state.Attempts++;
        var startedAt = clock.GetTimestamp();
        HttpResponseMessage? response = null;
        int? status = null;
        var classification = "ConnectionFailure";

        try
        {
            response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            status = (int)response.StatusCode;
            cancellationToken.ThrowIfCancellationRequested();
            if (response.StatusCode == HttpStatusCode.OK && request.Method == HttpMethod.Get)
            {
                await BufferSnapshotAsync(response, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            classification = response.StatusCode switch
            {
                HttpStatusCode.OK => "Success",
                HttpStatusCode.TooManyRequests => nameof(OemFailureKind.Throttled),
                _ => nameof(OemFailureKind.UpstreamError)
            };
            return response;
        }
        catch (OperationCanceledException)
        {
            classification = state?.CallerToken.IsCancellationRequested == true ? "CallerCancelled" : nameof(OemFailureKind.Timeout);
            response?.Dispose();
            throw;
        }
        catch (Exception exception)
        {
            classification = exception is OemInventoryException failure ? failure.Kind.ToString()
                : exception is HttpRequestException or IOException ? nameof(OemFailureKind.ConnectionFailure)
                : nameof(OemFailureKind.UpstreamError);
            response?.Dispose();
            throw;
        }
        finally
        {
            if (state is not null)
            {
                state.LastStatusCode = status;
                state.LastClassification = classification;
            }

            logger.LogInformation(
                "OEM HTTP attempt for {PartnerCode} with correlation {CorrelationId}, status {StatusCode}, retry attempt {RetryAttempt}, duration {DurationMs} ms, classification {FailureClassification}",
                partnerCode, state?.CorrelationId, status, retryAttempt, clock.GetElapsedTime(startedAt).TotalMilliseconds,
                classification);
        }
    }

    private static async Task BufferSnapshotAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var content = response.Content;
        var length = content.Headers.ContentLength;
        if (length > OemInventoryAdapter.MaxBodyBytes)
        {
            throw PayloadTooLarge();
        }

        using var body = new MemoryStream((int)(length ?? 0));
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (body.Length + read > OemInventoryAdapter.MaxBodyBytes)
            {
                throw PayloadTooLarge();
            }

            body.Write(buffer, 0, read);
        }

        if (length.HasValue && length.Value != body.Length)
        {
            throw new IOException("The OEM response did not match its declared length.");
        }

        var buffered = new OemSnapshotContent(body.ToArray());
        foreach (var header in content.Headers)
        {
            buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        response.Content = buffered;
        content.Dispose();
    }

    private static OemInventoryException PayloadTooLarge() =>
        new(OemFailureKind.PayloadTooLarge, "The OEM snapshot exceeds the supported byte limit.");
}

internal sealed class OemSnapshotContent(byte[] body) : ByteArrayContent(body)
{
    public ReadOnlyMemory<byte> Body { get; } = body;
}
