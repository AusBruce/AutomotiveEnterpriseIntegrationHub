namespace AEIH.Core.Inventory;

public sealed class OemInventoryException(
    OemFailureKind kind,
    string message,
    int? upstreamStatusCode = null,
    TimeSpan? retryAfterDelay = null,
    DateTimeOffset? retryAfterDate = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public OemFailureKind Kind { get; } = kind;
    public int? UpstreamStatusCode { get; } = upstreamStatusCode;
    public TimeSpan? RetryAfterDelay { get; } = retryAfterDelay;
    public DateTimeOffset? RetryAfterDate { get; } = retryAfterDate;
}

public enum OemFailureKind
{
    Throttled,
    UpstreamError,
    ConnectionFailure,
    Timeout,
    InvalidPayload,
    PayloadTooLarge
}
