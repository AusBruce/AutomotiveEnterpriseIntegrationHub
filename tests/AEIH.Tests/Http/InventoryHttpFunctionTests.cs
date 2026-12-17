using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Inventory;
using AEIH.Functions.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace AEIH.Tests.Http;

public class InventoryHttpFunctionTests
{
    private static readonly Guid OriginalCorrelation = Guid.Parse("a447c8a9-38fc-482b-906f-bcaf9730128a");
    private static readonly Guid OriginalSync = Guid.Parse("de4064b5-bda8-46ce-98d6-40ffae055768");

    [Fact]
    public async Task Health_ReturnsOnlyTheLivenessStatus()
    {
        var context = Request();
        var response = Assert.IsType<JsonResult>(await new HealthFunction(new ApiAccess(true)).RunAsync(context.Request));
        Assert.Equal(200, response.StatusCode);
        Assert.Equal("{\"status\":\"ok\"}", Body(response).GetRawText());
    }

    [Theory]
    [InlineData("OEM-A", "oem-a", "succeeded", 2, 0, 0)]
    [InlineData("oem-b", "oem-b", "partially_succeeded", 1, 1, 1)]
    public async Task Sync_ReturnsRecordedSummaryWithOriginalIdentifiers(string input, string partner,
        string status, int accepted, int filtered, int rejected)
    {
        var recorded = new InventorySyncResult(200, status, null, partner, OriginalSync, OriginalCorrelation,
            new InventoryCounts(accepted + filtered + rejected, accepted, filtered, rejected));
        var context = Request();
        context.Request.Headers["X-Correlation-ID"] = Guid.NewGuid().ToString("D");
        var response = Assert.IsType<JsonResult>(await Sync(recorded).RunAsync(context.Request, input, CancellationToken.None));

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(OriginalCorrelation.ToString("D"), context.Response.Headers["X-Correlation-ID"].ToString());
        var json = Body(response);
        Assert.Equal(8, json.EnumerateObject().Count());
        Assert.Equal(OriginalSync, json.GetProperty("syncId").GetGuid());
        Assert.Equal(OriginalCorrelation, json.GetProperty("correlationId").GetGuid());
        Assert.Equal(partner, json.GetProperty("partnerCode").GetString());
        Assert.Equal(status, json.GetProperty("status").GetString());
        Assert.Equal(accepted, json.GetProperty("accepted").GetInt32());
        Assert.Equal(filtered, json.GetProperty("filtered").GetInt32());
        Assert.Equal(rejected, json.GetProperty("rejected").GetInt32());
    }

    [Theory]
    [InlineData("oem-a", null, "{}", "key-1", null)]
    [InlineData("oem-a", "text/plain", "{}", "key-1", null)]
    [InlineData("oem-a", "application/json", "", "key-1", null)]
    [InlineData("oem-a", "application/json", "{", "key-1", null)]
    [InlineData("oem-a", "application/json", "{}{}", "key-1", null)]
    [InlineData("oem-a", "application/json", "[]", "key-1", null)]
    [InlineData("oem-a", "application/json", "null", "key-1", null)]
    [InlineData("oem-a", "application/json", """{"url":"https://example.test"}""", "key-1", null)]
    [InlineData("oem-a", "application/json", """{"extra":null}""", "key-1", null)]
    [InlineData("oem-a", "application/json", "{}", null, null)]
    [InlineData("oem-a", "application/json", "{}", "with spaces", null)]
    [InlineData("oem-a", "application/json", "{}", "non-ascii-ü", null)]
    [InlineData("oem-a", "application/json", "{}", "key", "bad")]
    [InlineData("oem_a", "application/json", "{}", "key", null)]
    public async Task Sync_RejectsInvalidRequestsBeforeInvokingDependencies(
        string partner, string? contentType, string body, string? key, string? correlation)
    {
        var context = Request(body, contentType, key);
        if (correlation is not null)
        {
            context.Request.Headers["X-Correlation-ID"] = correlation;
        }
        var response = Assert.IsType<JsonResult>(await Sync().RunAsync(context.Request, partner, CancellationToken.None));
        Assert.Equal(400, response.StatusCode);
        Assert.Equal("invalid_request", Body(response).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Sync_RejectsRepeatedIdempotencyHeaders()
    {
        var context = Request();
        context.Request.Headers["Idempotency-Key"] = new Microsoft.Extensions.Primitives.StringValues(["key", "key"]);
        var result = Assert.IsType<JsonResult>(await Sync().RunAsync(context.Request, "oem-a", CancellationToken.None));
        Assert.Equal(400, result.StatusCode);
    }

    [Fact]
    public async Task Sync_UnknownPartnerGets404WithGeneratedCorrelation()
    {
        var context = Request(contentType: "application/json; charset=utf-8");
        var result = Assert.IsType<JsonResult>(await Sync().RunAsync(context.Request, "oem-z", CancellationToken.None));
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("partner_not_found", Body(result).GetProperty("code").GetString());
        Assert.NotEqual(Guid.Empty, Body(result).GetProperty("correlationId").GetGuid());
        Assert.False(Body(result).TryGetProperty("syncId", out _));
    }

    [Theory]
    [InlineData(409, "sync_in_progress", 5)]
    [InlineData(409, "idempotency_conflict", null)]
    [InlineData(429, "too_many_requests", 9)]
    [InlineData(502, "upstream_throttled", null)]
    [InlineData(502, "upstream_error", null)]
    [InlineData(502, "invalid_upstream_payload", null)]
    [InlineData(503, "storage_unavailable", null)]
    [InlineData(504, "upstream_timeout", null)]
    public async Task Sync_MapsErrorsWithoutExposingInternalMessages(int status, string code, int? retryAfter)
    {
        var context = Request();
        var stored = new InventorySyncResult(status, code, "internal test secret", "oem-a", OriginalSync,
            OriginalCorrelation, RetryAfterSeconds: retryAfter);
        var response = Assert.IsType<JsonResult>(await Sync(stored).RunAsync(context.Request, "oem-a", CancellationToken.None));
        var json = Body(response);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, json.GetProperty("code").GetString());
        Assert.DoesNotContain("internal test secret", json.GetRawText());
        Assert.Equal(OriginalSync, json.GetProperty("syncId").GetGuid());
        Assert.Equal(OriginalCorrelation, json.GetProperty("correlationId").GetGuid());
        Assert.Equal(retryAfter?.ToString() ?? "", context.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    public async Task BothRoutes_IgnoreForgedIdentityAndRejectUnauthenticatedRequests()
    {
        var context = Request();
        context.Request.Headers["X-MS-CLIENT-PRINCIPAL"] = "forged";
        context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = "forged";
        context.User = Principal("Inventory.Sync.oem-a");
        SetAuthentication(context, AuthenticateResult.NoResult());
        var health = Assert.IsType<JsonResult>(await new HealthFunction(new ApiAccess(false)).RunAsync(context.Request));
        var sync = Assert.IsType<JsonResult>(await Sync(local: false).RunAsync(context.Request, "oem-a", CancellationToken.None));
        Assert.Equal(401, health.StatusCode);
        Assert.Equal(401, sync.StatusCode);
        Assert.Equal("Bearer", context.Response.Headers.WWWAuthenticate.ToString());
    }

    [Fact]
    public async Task Sync_RequiresARoleForTheRequestedPartner()
    {
        var context = Request();
        SetAuthentication(context, AuthenticateResult.Success(new AuthenticationTicket(Principal("Inventory.Sync.oem-b"), "Bearer")));
        var denied = Assert.IsType<JsonResult>(await Sync(local: false).RunAsync(context.Request, "oem-a", CancellationToken.None));
        Assert.Equal(403, denied.StatusCode);
        var known = new InventorySyncResult(200, "succeeded", null, "oem-b", OriginalSync, OriginalCorrelation, new(0, 0, 0, 0));
        var allowed = Assert.IsType<JsonResult>(await Sync(known, false).RunAsync(context.Request, "oem-b", CancellationToken.None));
        Assert.Equal(200, allowed.StatusCode);
    }

    [Fact]
    public async Task Health_RejectsAnAuthenticatedIdentityWithoutAccessTokenClaims()
    {
        var context = Request();
        var identity = new ClaimsIdentity([new Claim("roles", "Inventory.Sync.oem-a")], "Bearer", "name", "roles");
        SetAuthentication(context, AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "Bearer")));
        var response = Assert.IsType<JsonResult>(await new HealthFunction(new ApiAccess(false)).RunAsync(context.Request));
        Assert.Equal(401, response.StatusCode);
    }

    private static InventorySyncFunction Sync(InventorySyncResult? outcome = null, bool local = true)
    {
        var adapters = new Mock<IOemInventoryAdapterResolver>(MockBehavior.Strict);
        adapters.Setup(resolver => resolver.Resolve("oem-z")).Throws<KeyNotFoundException>();
        var store = new Mock<IIntegrationRunStore>(MockBehavior.Strict);
        if (outcome is not null)
        {
            var adapter = new Mock<IOemInventoryAdapter>();
            adapters.Setup(resolver => resolver.Resolve(outcome.PartnerCode!)).Returns(adapter.Object);
            store.Setup(storage => storage.AcquireAsync(
                    It.Is<IntegrationRun>(run => run.Identity.PartnerCode == outcome.PartnerCode),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((IntegrationRun candidate, CancellationToken _) =>
                    new IntegrationRunClaim(IntegrationClaimStatus.Replay, candidate with { Result = outcome }, null));
        }

        return new InventorySyncFunction(new InventorySyncService(adapters.Object, store.Object,
            Mock.Of<IRawPayloadArchive>(), Mock.Of<ICanonicalSnapshotStore>(), TimeProvider.System), new ApiAccess(local));
    }

    private static DefaultHttpContext Request(string body = "{}", string? contentType = "application/json", string? key = "key-1")
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Request.ContentType = contentType;
        if (key is not null)
        {
            context.Request.Headers["Idempotency-Key"] = key;
        }
        return context;
    }

    private static ClaimsPrincipal Principal(string role) =>
        new(new ClaimsIdentity([new Claim("idtyp", "app"), new Claim("roles", role)], "Bearer", "name", "roles"));

    private static void SetAuthentication(DefaultHttpContext context, AuthenticateResult result)
    {
        var authentication = new Mock<IAuthenticationService>();
        authentication.Setup(service => service.AuthenticateAsync(context, "Bearer")).ReturnsAsync(result);
        var services = new Mock<IServiceProvider>();
        services.Setup(provider => provider.GetService(typeof(IAuthenticationService))).Returns(authentication.Object);
        context.RequestServices = services.Object;
    }

    private static JsonElement Body(JsonResult response) =>
        JsonSerializer.SerializeToElement(response.Value, (JsonSerializerOptions?)response.SerializerSettings);
}
