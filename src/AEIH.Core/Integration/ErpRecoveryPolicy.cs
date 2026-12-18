namespace AEIH.Core.Integration;

/// <summary>Shared only by the local ERP processor. No retry or circuit state is shared with OEM clients.</summary>
public sealed class ErpRecoveryPolicy(TimeProvider clock, Func<double>? jitter = null,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    internal static readonly TimeSpan CycleBudget = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan AttemptBudget = TimeSpan.FromSeconds(5);
    internal const int MaxCycles = 3;
    internal const int MaxAttempts = 3;

    private readonly Lock _gate = new();
    private int _failures;
    private DateTimeOffset _openUntil;

    internal bool Open
    {
        get { lock (_gate) return clock.GetUtcNow() < _openUntil; }
    }

    internal void Observe(ErpResult result)
    {
        lock (_gate)
        {
            if (result.StatusCode >= 500 || result.StatusCode == null ||
                result.Code is "invalid_confirmation" or "timeout" or "transport_failure")
            {
                if (++_failures >= 3)
                {
                    _openUntil = clock.GetUtcNow().AddSeconds(30);
                    _failures = 0;
                }
            }
            else _failures = 0;
        }
    }

    internal DateTimeOffset Next(int attempt, int? retryAfterSeconds)
    {
        var backoff = 250 * (1 << Math.Min(attempt - 1, 4));
        var wait = backoff * (1 + (jitter?.Invoke() ?? Random.Shared.NextDouble()));
        return clock.GetUtcNow().AddMilliseconds(Math.Max(wait, (retryAfterSeconds ?? 0) * 1000d));
    }

    internal Task WaitAsync(TimeSpan wait, CancellationToken token) =>
        delay?.Invoke(wait, token) ?? Task.Delay(wait, clock, token);
}
