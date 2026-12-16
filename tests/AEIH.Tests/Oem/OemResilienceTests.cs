using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using AEIH.Core.Inventory;
using AEIH.Infrastructure.Oem;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Polly;

namespace AEIH.Tests.Oem;

public class OemResilienceTests
{
    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task Fetch_RetriesTransientGetStatusThenReturnsTheSuccessfulPayload(int statusCode)
    {
        var handler = new StubHandler((attempt, _) => Reply(attempt == 1 ? (HttpStatusCode)statusCode : HttpStatusCode.OK));
        using var provider = BuildServices(handler);

        var payload = await Adapter(provider).FetchAsync(CancellationToken.None);

        Assert.Equal("""{"manufacturer":"OEM-A","inventory":[]}""", System.Text.Encoding.UTF8.GetString(payload.Body.Span));
        Assert.Equal(2, handler.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fetch_HonoursBothRetryAfterFormats(bool useDate)
    {
        var clock = new AdjustableClock();
        long firstAttempt = 0;
        var handler = new StubHandler((attempt, _) =>
        {
            if (attempt != 1)
            {
                Assert.True(Stopwatch.GetElapsedTime(firstAttempt) >= TimeSpan.FromMilliseconds(900));
                return Reply(HttpStatusCode.OK);
            }

            firstAttempt = Stopwatch.GetTimestamp();
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = useDate
                ? new RetryConditionHeaderValue(clock.GetUtcNow().AddSeconds(1))
                : new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
            return Task.FromResult(response);
        });
        using var provider = BuildServices(handler, clock: clock,
            settings: new() { ["Oem:oem-a:TotalRequestTimeout"] = "00:00:04" });

        await Adapter(provider).FetchAsync(CancellationToken.None);

        Assert.Equal(2, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_DoesNotRetryEarlierThanAnUnaffordableRetryAfter()
    {
        var handler = new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
            return Task.FromResult(response);
        });
        using var provider = BuildServices(handler);

        var failure = await Assert.ThrowsAsync<OemInventoryException>(() => Adapter(provider).FetchAsync(CancellationToken.None));

        Assert.Equal(OemFailureKind.Throttled, failure.Kind);
        Assert.Equal(429, failure.UpstreamStatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), failure.RetryAfterDelay);
        Assert.Equal(1, handler.Attempts);
    }

    [Theory]
    [InlineData(500, OemFailureKind.UpstreamError)]
    [InlineData(429, OemFailureKind.Throttled)]
    public async Task Fetch_StopsAfterTwoRetriesAndPreservesTheLastResponse(int status, OemFailureKind kind)
    {
        var handler = new StubHandler((_, _) => Reply((HttpStatusCode)status));
        using var provider = BuildServices(handler);

        var failure = await Assert.ThrowsAsync<OemInventoryException>(() => Adapter(provider).FetchAsync(CancellationToken.None));

        Assert.Equal(3, handler.Attempts);
        Assert.Equal(kind, failure.Kind);
        Assert.Equal(status, failure.UpstreamStatusCode);
    }

    [Fact]
    public async Task Fetch_RetriesAConnectionFailure()
    {
        var handler = new StubHandler((attempt, _) => attempt == 1
            ? throw new HttpRequestException(HttpRequestError.ConnectionError, "Stub connection failed.")
            : Reply(HttpStatusCode.OK));
        using var provider = BuildServices(handler);

        await Adapter(provider).FetchAsync(CancellationToken.None);

        Assert.Equal(2, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_RetriesAnAttemptThatTimesOutAfterReceivingHeaders()
    {
        var blocked = new BlockingBody();
        var handler = new StubHandler((attempt, _) => attempt == 1
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(blocked) })
            : Reply(HttpStatusCode.OK));
        using var provider = BuildServices(handler);

        await Adapter(provider).FetchAsync(CancellationToken.None);

        Assert.True(blocked.ReadStarted);
        Assert.Equal(2, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_TotalBudgetCancelsTheNextAttemptAndStopsFurtherRetries()
    {
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var provider = BuildServices(handler, settings: new()
        {
            ["Oem:oem-a:RequestTimeout"] = "00:00:00.250",
            ["Oem:oem-a:TotalRequestTimeout"] = "00:00:00.450"
        });

        var failure = await Assert.ThrowsAsync<OemInventoryException>(() => Adapter(provider).FetchAsync(CancellationToken.None));

        Assert.Equal(OemFailureKind.Timeout, failure.Kind);
        Assert.Equal(2, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_OpensAndRecoversTheCircuitForOnlyTheFailingOem()
    {
        var clock = new AdjustableClock();
        var oemA = new StubHandler((attempt, _) => Reply(attempt <= 2 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK));
        var oemB = new StubHandler((_, _) => Reply(HttpStatusCode.OK));
        using var provider = BuildServices(oemA, oemB, clock, new()
        {
            ["Oem:oem-a:MaxRetryAttempts"] = "0",
            ["Oem:oem-a:CircuitMinimumThroughput"] = "2",
            ["Oem:oem-a:CircuitBreakDuration"] = "00:00:01"
        });
        var a = Adapter(provider);
        var b = Adapter(provider, "oem-b");

        for (var call = 0; call < 2; call++)
        {
            var responseFailure = await Assert.ThrowsAsync<OemInventoryException>(() => a.FetchAsync(CancellationToken.None));
            Assert.Equal(500, responseFailure.UpstreamStatusCode);
        }

        var openCircuit = await Assert.ThrowsAsync<OemInventoryException>(() => a.FetchAsync(CancellationToken.None));
        Assert.Equal(OemFailureKind.UpstreamError, openCircuit.Kind);
        Assert.Null(openCircuit.UpstreamStatusCode);
        Assert.Equal(2, oemA.Attempts);

        await b.FetchAsync(CancellationToken.None);
        Assert.Equal(1, oemB.Attempts);
        clock.Advance(TimeSpan.FromSeconds(2));
        await a.FetchAsync(CancellationToken.None);
        await a.FetchAsync(CancellationToken.None);
        Assert.Equal(4, oemA.Attempts);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(501)]
    public async Task Fetch_DoesNotRetryPermanentResponses(int status)
    {
        var handler = new StubHandler((_, _) => Reply((HttpStatusCode)status));
        using var provider = BuildServices(handler);

        var failure = await Assert.ThrowsAsync<OemInventoryException>(() => Adapter(provider).FetchAsync(CancellationToken.None));

        Assert.Equal(status, failure.UpstreamStatusCode);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task NamedClient_DoesNotRetryPost()
    {
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.InternalServerError));
        using var provider = BuildServices(handler);
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("oem-a");
        using var response = await client.PostAsync("https://oem-a.example.test/inventory", new StringContent("{}"),
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_CallerCancellationReachesTheTransportWithoutRetry()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, transportToken) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, transportToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var provider = BuildServices(handler);
        using var caller = new CancellationTokenSource();
        var operation = Adapter(provider).FetchAsync(caller.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        caller.Cancel();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => operation.WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.Equal(caller.Token, failure.CancellationToken);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_CallerCancellationStopsTheRetryAfterWait()
    {
        var clock = new AdjustableClock();
        var handler = new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
            return Task.FromResult(response);
        });
        using var provider = BuildServices(handler, clock: clock);
        using var caller = new CancellationTokenSource();

        var operation = Adapter(provider).FetchAsync(caller.Token);
        await clock.OneSecondTimerStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        caller.Cancel();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => operation.WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.Equal(caller.Token, failure.CancellationToken);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_DoesNotStackAPreconfiguredResilienceHandler()
    {
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.InternalServerError));
        using var provider = BuildServices(handler, configurePriorPolicy: true);

        var failure = await Assert.ThrowsAsync<OemInventoryException>(() => Adapter(provider).FetchAsync(CancellationToken.None));

        Assert.Equal(OemFailureKind.UpstreamError, failure.Kind);
        Assert.Equal(3, handler.Attempts);
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("""{"manufacturer":"WRONG","inventory":[]}""")]
    public async Task Transform_RejectsInvalidPayloadAfterFetchWithoutRetry(string body)
    {
        var handler = new StubHandler((_, _) => Reply(HttpStatusCode.OK, body));
        using var provider = BuildServices(handler);
        var adapter = Adapter(provider);

        var payload = await adapter.FetchAsync(CancellationToken.None);
        var failure = Assert.Throws<OemInventoryException>(() => adapter.Transform(payload, CancellationToken.None));

        Assert.Equal(OemFailureKind.InvalidPayload, failure.Kind);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task Fetch_LogsStructuredAttemptsWithoutUriQueryOrPayload()
    {
        using var sink = new TestLogProvider();
        var handler = new StubHandler((attempt, _) =>
            Reply(attempt == 1 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK, "complete-private-payload"));
        using var provider = BuildServices(handler, logProvider: sink, settings: new()
        {
            ["Oem:oem-a:Endpoint"] = "https://oem-a.example.test/inventory?key=private-query-value"
        });
        var correlationId = Guid.Parse("d7d62cd3-3e30-4045-835f-a5a93133dd64");
        using var activity = new Activity("TestSync").SetTag("aeih.correlation_id", correlationId.ToString()).Start();

        await Adapter(provider).FetchAsync(CancellationToken.None);

        var attempts = sink.Entries.Where(entry => entry.Properties.ContainsKey("RetryAttempt")).ToArray();
        Assert.Collection(attempts,
            entry => AssertAttempt(entry, correlationId, 500, 0, "UpstreamError"),
            entry => AssertAttempt(entry, correlationId, 200, 1, "Success"));
        var request = Assert.Single(sink.Entries, entry => entry.Properties.ContainsKey("Attempts"));
        Assert.Equal(2, request.Properties["Attempts"]);
        Assert.Equal(200, request.Properties["StatusCode"]);
        Assert.Equal("Success", request.Properties["FailureClassification"]);
        Assert.DoesNotContain(sink.Entries, entry => entry.Message.Contains("private-query-value", StringComparison.Ordinal)
            || entry.Message.Contains("complete-private-payload", StringComparison.Ordinal));
    }

    private static IOemInventoryAdapter Adapter(ServiceProvider provider, string partner = "oem-a") =>
        provider.GetRequiredService<IOemInventoryAdapterResolver>().Resolve(partner);

    private static Task<HttpResponseMessage> Reply(HttpStatusCode status, string body = """{"manufacturer":"OEM-A","inventory":[]}""") =>
        Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
        });

    private static ServiceProvider BuildServices(StubHandler oemA, StubHandler? oemB = null, TimeProvider? clock = null,
        Dictionary<string, string?>? settings = null, ILoggerProvider? logProvider = null, bool configurePriorPolicy = false)
    {
        var values = new Dictionary<string, string?>
        {
            ["Oem:oem-a:Endpoint"] = "https://oem-a.example.test/inventory",
            ["Oem:oem-b:Endpoint"] = "https://oem-b.example.test/inventory",
            ["Oem:oem-a:RequestTimeout"] = "00:00:00.230",
            ["Oem:oem-a:TotalRequestTimeout"] = "00:00:02",
            ["Oem:oem-a:RetryBaseDelay"] = "00:00:00"
        };
        foreach (var entry in settings ?? [])
        {
            values[entry.Key] = entry.Value;
        }

        var services = new ServiceCollection();
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        if (logProvider is not null)
        {
            services.AddLogging(logging => logging.AddProvider(logProvider));
        }

        if (configurePriorPolicy)
        {
            services.ConfigureHttpClientDefaults(client => client.AddResilienceHandler("prior", pipeline =>
                pipeline.AddRetry(new HttpRetryStrategyOptions { Delay = TimeSpan.Zero, MaxRetryAttempts = 1 })));
        }

        services.AddOemInventoryAdapters(new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection("Oem"));
        services.AddHttpClient("oem-a").ConfigurePrimaryHttpMessageHandler(() => oemA);
        if (oemB is not null)
        {
            services.AddHttpClient("oem-b").ConfigurePrimaryHttpMessageHandler(() => oemB);
        }

        return services.BuildServiceProvider();
    }

    private static void AssertAttempt(LogEntry entry, Guid correlationId, int statusCode, int retryAttempt,
        string failureClassification)
    {
        Assert.Equal("oem-a", entry.Properties["PartnerCode"]);
        Assert.Equal(correlationId.ToString(), entry.Properties["CorrelationId"]);
        Assert.Equal(statusCode, entry.Properties["StatusCode"]);
        Assert.Equal(retryAttempt, entry.Properties["RetryAttempt"]);
        Assert.True(Convert.ToDouble(entry.Properties["DurationMs"], CultureInfo.InvariantCulture) >= 0);
        Assert.Equal(failureClassification, entry.Properties["FailureClassification"]);
    }

    private sealed class StubHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        private int _attempts;
        public int Attempts => Volatile.Read(ref _attempts);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(Interlocked.Increment(ref _attempts), cancellationToken);
    }

    private sealed class AdjustableClock : TimeProvider
    {
        private long _offsetTicks;
        public TaskCompletionSource OneSecondTimerStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref _offsetTicks));
        public override long GetTimestamp() => Stopwatch.GetTimestamp()
            + (long)(Interlocked.Read(ref _offsetTicks) * (double)TimestampFrequency / TimeSpan.TicksPerSecond);

        public void Advance(TimeSpan period) => Interlocked.Add(ref _offsetTicks, period.Ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime == TimeSpan.FromSeconds(1))
            {
                OneSecondTimerStarted.TrySetResult();
            }
            return timer;
        }
    }

    private sealed class BlockingBody : Stream
    {
        public bool ReadStarted { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadStarted = true;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed record LogEntry(string Message, IReadOnlyDictionary<string, object?> Properties);

    private sealed class TestLogProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new TestLogger(Entries);
        public void Dispose() { }

        private sealed class TestLogger(ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (state is IEnumerable<KeyValuePair<string, object?>> fields)
                {
                    entries.Enqueue(new LogEntry(formatter(state, exception), fields.ToDictionary()));
                }
            }
        }
    }
}
