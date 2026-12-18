using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AEIH.Core.Integration;
using AEIH.Core.Inventory;
using AEIH.Infrastructure.Erp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace AEIH.Tests.Erp;

public sealed partial class ErpDestinationTests : IDisposable
{
    private const string Origin = "https://localhost:7101";
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly Guid _id = Guid.NewGuid();
    private readonly Stub _stub = new();
    private readonly ServiceProvider _provider;
    private readonly IErpDestination _erp;
    private readonly Mock<ILogger<IErpDestination>> _log = new();
    private static readonly DateTimeOffset Observed = DateTimeOffset.UnixEpoch.AddTicks(1234567);

    public ErpDestinationTests()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton(_log.Object);
        services.AddErpDestination(Config(Origin, _token)).ConfigurePrimaryHttpMessageHandler(() => _stub);
        _provider = services.BuildServiceProvider();
        _erp = _provider.GetRequiredService<IErpDestination>();
    }

    public void Dispose() => _provider.Dispose();

    private static IConfigurationSection Config(string origin, string token) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ErpDestination:Origin"] = origin, ["ErpDestination:Token"] = token
        }).Build().GetSection("ErpDestination");

    private static InventoryItem Row(string sku, decimal? price = null, string partner = "oem-a",
        string? description = null, string location = "MEL") => InventoryValidator.ValidateRow(
        new(partner, sku, location, 0, description, price, price.HasValue ? "AUD" : null,
            price.HasValue ? Observed.AddTicks(-1) : null)).Item!;

    private static VerifiedInventorySnapshot Snapshot(params InventoryItem[] rows)
    {
        var identity = new IntegrationRunIdentity("oem-a", new string('a', 64), new string('b', 64),
            Guid.NewGuid(), Guid.NewGuid(), Observed.AddHours(-1), "oem-a-v1", new string('c', 64));
        var raw = new RawPayloadReference(Guid.NewGuid(), new string('d', 64), Observed);
        return new(identity, raw, new(Guid.NewGuid(), new string('e', 64), raw.Sha256, Observed,
            new(rows.Length + 2, rows.Length, 1, 1)), rows);
    }

    private static JsonObject Receipt(IFrozenErpBatch batch) => new()
    {
        ["deliveryId"] = batch.DeliveryId, ["syncId"] = batch.SyncId, ["correlationId"] = batch.CorrelationId,
        ["partnerCode"] = batch.PartnerCode, ["payloadHash"] = batch.PayloadHash, ["status"] = "completed",
        ["received"] = 2, ["inserted"] = 1, ["updated"] = 0, ["unchanged"] = 0, ["stale"] = 1,
        ["completedAtUtc"] = "2026-12-17T10:00:00.1234567Z"
    };

    private static HttpResponseMessage Reply(string body, int status = 200) =>
        new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task MapsOnlyAcceptedRowsAndSendsTheSameFrozenBytesOnEverySubmission()
    {
        var snapshot = Snapshot(Row("001a", 1e-28m, description: "Part"), Row("001A"));
        var batch = _erp.Prepare(snapshot, _id);
        var frozen = batch.CopyBody();
        batch.CopyBody()[0] = 0;
        Assert.Equal(frozen, _erp.Prepare(snapshot, _id).CopyBody());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(frozen)), batch.PayloadHash);
        using var json = JsonDocument.Parse(frozen);
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(snapshot.Identity.SyncId, root.GetProperty("syncId").GetGuid());
        Assert.Equal(_id, root.GetProperty("deliveryId").GetGuid());
        Assert.Equal("oem-a", root.GetProperty("partnerCode").GetString());
        Assert.Equal("1970-01-01T00:00:00.1234567Z", root.GetProperty("observedAtUtc").GetString());
        var items = root.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("001a", items[0].GetProperty("sku").GetString());
        Assert.Equal("001A", items[1].GetProperty("sku").GetString());
        Assert.Equal("MEL", items[0].GetProperty("warehouseCode").GetString());
        Assert.Equal(0, items[0].GetProperty("availableQuantity").GetInt32());
        Assert.Equal("Part", items[0].GetProperty("description").GetString());
        Assert.Equal("AUD", items[0].GetProperty("currencyCode").GetString());
        Assert.Equal(1e-28m, items[0].GetProperty("unitPrice").GetDecimal());
        Assert.Equal("1970-01-01T00:00:00.1234566Z", items[0].GetProperty("sourceUpdatedAtUtc").GetString());
        foreach (var name in new[] { "description", "unitPrice", "currencyCode", "sourceUpdatedAtUtc" })
            Assert.Equal(JsonValueKind.Null, items[1].GetProperty(name).ValueKind);

        _stub.Respond = async (request, ct) =>
        {
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.True(request.Headers.Authorization.Parameter == _token);
            Assert.Equal(snapshot.Identity.CorrelationId.ToString(), request.Headers.GetValues("X-Correlation-ID").Single());
            if (_stub.Calls <= 2)
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal(Origin + "/api/v1/supplier-inventory/batches", request.RequestUri!.AbsoluteUri);
                Assert.Equal(_id.ToString(), request.Headers.GetValues("Idempotency-Key").Single());
                Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
                Assert.Equal(frozen, await request.Content.ReadAsByteArrayAsync(ct));
            }
            else
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal($"{Origin}/api/v1/deliveries/{_id:D}", request.RequestUri!.AbsoluteUri);
                Assert.False(request.Headers.Contains("Idempotency-Key"));
                Assert.Null(request.Content);
            }
            return Reply(Receipt(batch).ToJsonString());
        };
        var first = await _erp.SubmitAsync(batch, default);
        Assert.Equal(ErpOutcome.Confirmed, first.Outcome);
        Assert.Equal(1, first.Receipt!.Stale);
        Assert.Equal(1234567L, first.Receipt.CompletedAtUtc.Ticks % TimeSpan.TicksPerSecond);
        Assert.Equal(first, await _erp.SubmitAsync(batch, default));
        Assert.Equal(first, await _erp.LookupAsync(batch, default));
        Assert.Equal(3, _stub.Calls);
    }

    [Fact]
    public void ExactPriceAndScalarLimitsSurviveMapping()
    {
        var batch = _erp.Prepare(Snapshot(Row(string.Concat(Enumerable.Repeat("🚗", 128)), decimal.MaxValue),
            Row("b", 0m)), _id);
        using var parsed = JsonDocument.Parse(batch.CopyBody());
        var items = parsed.RootElement.GetProperty("items");
        Assert.Equal(decimal.MaxValue, items[0].GetProperty("unitPrice").GetDecimal());
        Assert.Equal(0m, items[1].GetProperty("unitPrice").GetDecimal());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10000)]
    public void AcceptsBoundaryCounts(int count)
    {
        var rows = Enumerable.Range(1, count).Select(i => Row(i.ToString())).ToArray();
        Assert.Equal(count, _erp.Prepare(Snapshot(rows), _id).Accepted);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("tooMany")]
    [InlineData("tooLarge")]
    [InlineData("duplicate")]
    [InlineData("partner")]
    [InlineData("sku")]
    [InlineData("warehouse")]
    [InlineData("description")]
    [InlineData("nul")]
    [InlineData("surrogate")]
    [InlineData("delivery")]
    [InlineData("sync")]
    [InlineData("count")]
    [InlineData("quantity")]
    [InlineData("currency")]
    [InlineData("price")]
    public void RejectsWholeInvalidMappingBeforeTransport(string fault)
    {
        var item = Row("001", fault is "currency" or "price" ? 1m : null);
        var snapshot = fault switch
        {
            "empty" => Snapshot(),
            "tooMany" => Snapshot(Enumerable.Range(0, 10001).Select(i => Row(i.ToString())).ToArray()),
            "tooLarge" => Snapshot(Enumerable.Range(0, 10000).Select(i =>
                Row(i.ToString(), description: string.Concat(Enumerable.Repeat("🚗", 512)))).ToArray()),
            "duplicate" => Snapshot(item, item),
            "partner" => Snapshot(item, Row("2", partner: "oem-b")),
            "sku" => Snapshot(Row(new string('x', 129))),
            "warehouse" => Snapshot(Row("x", location: new string('x', 65))),
            "description" => Snapshot(Row("x", description: new string('x', 513))),
            "nul" => Snapshot(Row("a\0b")),
            "surrogate" => Snapshot(Row("a\ud800")),
            _ => Snapshot(item)
        };
        if (fault == "sync") snapshot = snapshot with { Identity = snapshot.Identity with { SyncId = Guid.Empty } };
        if (fault == "count") snapshot = snapshot with { Items = [item, Row("002")] };
        // Simulate a broken upstream invariant without adding an unsafe domain constructor.
        if (fault is "quantity" or "currency" or "price")
        {
            var field = fault switch { "quantity" => "AvailableQuantity", "currency" => "CurrencyCode", _ => "UnitPrice" };
            typeof(InventoryItem).GetField($"<{field}>k__BackingField",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(item, fault switch { "quantity" => (object)(-1), "currency" => "123", _ => -1m });
        }
        Assert.Throws<ErpMappingException>(() => _erp.Prepare(snapshot, fault == "delivery" ? Guid.Empty : _id));
        Assert.Equal(0, _stub.Calls);
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("https://user@localhost")]
    [InlineData("https://localhost/path")]
    [InlineData("https://localhost?url=other")]
    [InlineData("https://localhost#other")]
    [InlineData("https://localhost/../")]
    [InlineData("https://other.example")]
    public void RejectsInvalidConfiguration(string origin)
    {
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddErpDestination(Config(origin, _token)));
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddErpDestination(Config(Origin, "short")));
    }

    [Fact]
    public async Task AllStaleStillConfirms()
    {
        var batch = _erp.Prepare(Snapshot(Row("a"), Row("b")), _id);
        var receipt = Receipt(batch);
        receipt["inserted"] = 0;
        receipt["stale"] = 2;
        _stub.Respond = (_, _) => Task.FromResult(Reply(receipt.ToJsonString()));
        Assert.Equal(2, (await _erp.SubmitAsync(batch, default)).Receipt!.Stale);
    }

    [Theory]
    [InlineData("deliveryId")]
    [InlineData("syncId")]
    [InlineData("correlationId")]
    [InlineData("partnerCode")]
    [InlineData("payloadHash")]
    [InlineData("status")]
    [InlineData("received")]
    [InlineData("negative")]
    [InlineData("overflow")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("type")]
    [InlineData("time")]
    [InlineData("offset")]
    [InlineData("precision")]
    [InlineData("total")]
    [InlineData("empty")]
    [InlineData("json")]
    [InlineData("oversize")]
    [InlineData("chunked")]
    public async Task NeverConfirmsInvalidReceipt(string fault)
    {
        var batch = _erp.Prepare(Snapshot(Row("a"), Row("b")), _id);
        var receipt = Receipt(batch);
        switch (fault)
        {
            case "deliveryId": case "syncId": case "correlationId": receipt[fault] = Guid.NewGuid(); break;
            case "partnerCode": receipt[fault] = "oem-b"; break;
            case "payloadHash": receipt[fault] = new string('a', 64); break;
            case "status": receipt[fault] = "pending"; break;
            case "received": receipt[fault] = 3; receipt["updated"] = 1; break;
            case "negative": receipt["updated"] = -1; receipt["unchanged"] = 1; break;
            case "overflow": receipt["updated"] = int.MaxValue; receipt["unchanged"] = int.MaxValue; receipt["stale"] = 3; break;
            case "missing": receipt.Remove("unchanged"); break;
            case "type": receipt["updated"] = "0"; break;
            case "time": receipt["completedAtUtc"] = "invalid"; break;
            case "offset": receipt["completedAtUtc"] = "2026-01-01T00:00:00+00:00"; break;
            case "precision": receipt["completedAtUtc"] = "2026-01-01T00:00:00.12345678Z"; break;
            case "total": receipt["updated"] = 1; break;
        }
        var body = fault switch
        {
            "empty" => "",
            "json" => "{",
            "duplicate" => receipt.ToJsonString()[..^1] + ",\"updated\":0}",
            "oversize" or "chunked" => receipt.ToJsonString() + new string(' ', 65536),
            _ => receipt.ToJsonString()
        };
        _stub.Respond = (_, _) =>
        {
            var reply = Reply(body);
            if (fault == "chunked")
                reply.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(body)))
                { Headers = { ContentLength = null, ContentType = new("application/json") } };
            return Task.FromResult(reply);
        };
        foreach (var result in new[] { await _erp.SubmitAsync(batch, default), await _erp.LookupAsync(batch, default) })
        {
            Assert.Equal(ErpOutcome.ConfirmationUnknown, result.Outcome);
            Assert.Equal("invalid_confirmation", result.Code);
            Assert.Null(result.Receipt);
        }
        Assert.Equal(2, _stub.Calls);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(409)]
    [InlineData(413)]
    [InlineData(415)]
    [InlineData(422)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(504)]
    [InlineData(307)]
    [InlineData(202)]
    public async Task ClassifiesOneAttemptAndPreservesLookupUncertainty(int status)
    {
        var batch = _erp.Prepare(Snapshot(Row("private-sku")), _id);
        _stub.Respond = (_, _) =>
        {
            var response = Reply("{\"message\":\"private-message\"}", status);
            response.Headers.Location = new Uri("https://untrusted.example/");
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(90));
            return Task.FromResult(response);
        };
        var post = await _erp.SubmitAsync(batch, default);
        Assert.Equal(1, _stub.Calls);
        Assert.Equal(status, post.StatusCode);
        Assert.Equal(status switch
        {
            429 => ErpOutcome.TransientRefusal,
            400 or 401 or 403 or 404 or 409 or 413 or 415 or 422 => ErpOutcome.PermanentRefusal,
            _ => ErpOutcome.ConfirmationUnknown
        }, post.Outcome);
        Assert.Equal(status is 429 or 503 ? 90 : (int?)null, post.RetryAfterSeconds);
        var lookup = await _erp.LookupAsync(batch, default);
        Assert.Equal(ErpOutcome.ConfirmationUnknown, lookup.Outcome);
        if (status == 404) Assert.Equal("receipt_absent", lookup.Code);
        Assert.Equal(2, _stub.Calls);
        var logs = string.Join(" ", _log.Invocations.Where(i => i.Method.Name == "Log").Select(i => i.Arguments[2]));
        Assert.Contains(batch.CorrelationId.ToString(), logs);
        Assert.Contains(_id.ToString(), logs);
        Assert.Contains(post.Outcome.ToString(), logs);
        Assert.Contains(status.ToString(), logs);
        Assert.DoesNotContain(_token, logs);
        Assert.DoesNotContain("private-sku", logs);
        Assert.DoesNotContain("private-message", logs);
        Assert.DoesNotContain("Authorization", logs);
        Assert.DoesNotContain("Idempotency-Key", logs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TimeoutAndNetworkFailureStayUncertain(bool timeout)
    {
        var batch = _erp.Prepare(Snapshot(Row("a")), _id);
        _stub.Respond = (_, _) => throw (timeout ? new TaskCanceledException() : new HttpRequestException("private"));
        var result = await _erp.SubmitAsync(batch, default);
        Assert.Equal(ErpOutcome.ConfirmationUnknown, result.Outcome);
        Assert.Equal(timeout ? "timeout" : "transport_failure", result.Code);
        Assert.Equal(1, _stub.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CallerCancellationPropagatesBeforeAndDuringRequest(bool lookup)
    {
        var batch = _erp.Prepare(Snapshot(Row("a")), _id);
        using var source = new CancellationTokenSource();
        Task Send(CancellationToken ct) => lookup ? _erp.LookupAsync(batch, ct) : _erp.SubmitAsync(batch, ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Send(new CancellationToken(true)));
        Assert.Equal(0, _stub.Calls);
        _stub.Respond = (_, ct) =>
        {
            source.Cancel();
            ct.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Send(source.Token));
        Assert.Equal(1, _stub.Calls);
    }

    [Theory]
    [InlineData("idempotency_conflict", "idempotency_conflict")]
    [InlineData("inventory_version_conflict", "inventory_version_conflict")]
    [InlineData("malicious-code", "write_refused")]
    [InlineData("unauthorized", "write_refused")]
    public async Task OnlyRecognisedConflictCodesCrossTheBoundary(string code, string expected)
    {
        var batch = _erp.Prepare(Snapshot(Row("001")), _id);
        _stub.Respond = (_, _) => Task.FromResult(Reply(JsonSerializer.Serialize(new
        {
            code, message = "private-error", correlationId = batch.CorrelationId
        }), 409));

        var result = await _erp.SubmitAsync(batch, default);

        Assert.Equal(ErpOutcome.PermanentRefusal, result.Outcome);
        Assert.Equal(expected, result.Code);
        Assert.DoesNotContain("private-error", result.ToString());
        Assert.Equal(1, _stub.Calls);
    }

    [Fact]
    public void DefaultTransportCannotFollowRedirectsOrReuseCookies()
    {
        var services = new ServiceCollection();
        services.AddErpDestination(Config(Origin, _token));
        using var provider = services.BuildServiceProvider();
        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler("mock-erp");
        while (handler is DelegatingHandler wrapper)
            handler = wrapper.InnerHandler!;
        var transport = Assert.IsType<SocketsHttpHandler>(handler);
        Assert.False(transport.AllowAutoRedirect);
        Assert.False(transport.UseCookies);
    }

    [Fact]
    public async Task RetryAfterIsBoundedEvenForAnUntrustedLargeDelay()
    {
        var batch = _erp.Prepare(Snapshot(Row("001")), _id);
        _stub.Respond = (_, _) =>
        {
            var response = Reply("{}", 429);
            response.Headers.TryAddWithoutValidation("Retry-After", "999999999999999999999999");
            return Task.FromResult(response);
        };
        var result = await _erp.SubmitAsync(batch, default);
        Assert.Equal(ErpOutcome.TransientRefusal, result.Outcome);
        Assert.Equal(int.MaxValue, result.RetryAfterSeconds);
        Assert.Equal(1, _stub.Calls);
    }

    private sealed class Stub : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
            (_, _) => throw new InvalidOperationException();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Respond(request, token);
        }
    }
}
