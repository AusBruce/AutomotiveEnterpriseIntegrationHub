using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Timeout;

namespace AEIH.Infrastructure.Oem;

internal static class OemHttpResilience
{
    public static void Configure(ResiliencePipelineBuilder<HttpResponseMessage> pipeline, OemInventoryOptions options,
        TimeProvider clock)
    {
        pipeline.TimeProvider = clock;
        // Log safe fields through the OEM handlers. Default telemetry can include transport exception text.
        pipeline.TelemetryListener = null;
        pipeline.AddTimeout(options.TotalRequestTimeout);
        pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = options.CircuitFailureRatio,
            MinimumThroughput = options.CircuitMinimumThroughput,
            SamplingDuration = options.CircuitSamplingDuration,
            BreakDuration = options.CircuitBreakDuration,
            ShouldHandle = args => ValueTask.FromResult(IsTransientGet(args.Outcome, args.Context))
        });

        if (options.MaxRetryAttempts > 0)
        {
            pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = options.MaxRetryAttempts,
                Delay = options.RetryBaseDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldRetryAfterHeader = false,
                ShouldHandle = args => ValueTask.FromResult(IsTransientGet(args.Outcome, args.Context)
                    && RetryAfterFits(args.Outcome.Result, args.Context, options.TotalRequestTimeout, clock)),
                DelayGenerator = args => ValueTask.FromResult(GetRetryAfter(args.Outcome.Result, clock))
            });
        }

        pipeline.AddTimeout(options.RequestTimeout);
    }

    public static bool IsTransientTransport(Exception exception) => exception switch
    {
        HttpRequestException { StatusCode: null } request => request.HttpRequestError is
            HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or
            HttpRequestError.ResponseEnded or HttpRequestError.Unknown,
        IOException => true,
        _ => false
    };

    private static bool IsTransientGet(Outcome<HttpResponseMessage> outcome, ResilienceContext context)
    {
        if (context.CancellationToken.IsCancellationRequested || context.GetRequestMessage()?.Method != HttpMethod.Get)
        {
            return false;
        }

        return outcome.Result?.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError
                or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
            || outcome.Exception is TimeoutRejectedException
            || (outcome.Exception is { } failure && IsTransientTransport(failure));
    }

    private static bool RetryAfterFits(HttpResponseMessage? response, ResilienceContext context, TimeSpan budget,
        TimeProvider clock)
    {
        if (GetRetryAfter(response, clock) is not { } wait)
        {
            return true;
        }

        return context.GetRequestMessage()?.Options.TryGetValue(OemHttpRequestState.Key, out var state) == true
            && wait < budget - clock.GetElapsedTime(state.StartedAt);
    }

    private static TimeSpan? GetRetryAfter(HttpResponseMessage? response, TimeProvider clock)
    {
        if (response?.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return null;
        }

        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delay)
        {
            return delay;
        }

        if (retryAfter?.Date is not { } date)
        {
            return null;
        }

        var remaining = date - clock.GetUtcNow();
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
