using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Operations;
using AEIH.Infrastructure.Erp;
using AEIH.Infrastructure.Storage;
using Azure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AEIH.Functions.Http;

public static class OperationsRegistration
{
    public static void AddOperations(this IServiceCollection services, IConfiguration config, bool development)
    {
        if (!config.GetValue<bool>("Operations:Enabled")) return;
        if (!development || !string.IsNullOrEmpty(config["WEBSITE_INSTANCE_ID"]) ||
            !string.IsNullOrEmpty(config["WEBSITE_SITE_NAME"]) || config.GetValue<bool>("Authentication:AllowLocalAnonymous") ||
            config["Storage:ConnectionString"] != "UseDevelopmentStorage=true")
            throw new ArgumentException("Operations require local authenticated Development with Azurite.");
        if (!config.GetValue<bool>("ErpDelivery:Enabled"))
            services.AddErpDestination(config.GetSection("ErpDestination"));
        services.AddSingleton<IOperationHistory, BlobOperationHistory>();
        if (config.GetValue<bool>("Operations:SettingsEnabled"))
        {
            var allowed = new[] { "oem-a", "oem-b" }.ToDictionary(p => p, p =>
                config.GetValue<bool?>($"Operations:Suppliers:{p}:Enabled")
                    ?? throw new ArgumentException("Configure both local supplier permissions."));
            services.AddSingleton(provider => new BlobSupplierSettings(
                provider.GetRequiredService<Azure.Storage.Blobs.BlobServiceClient>(), allowed,
                provider.GetRequiredService<TimeProvider>()));
            services.AddHostedService<InitializeSettings>();
        }
    }

    private sealed class InitializeSettings(BlobSupplierSettings settings) : IHostedService
    {
        public Task StartAsync(CancellationToken token) => settings.InitializeAsync(token);
        public Task StopAsync(CancellationToken token) => Task.CompletedTask;
    }
}

public sealed partial class OperationsFunction(ApiAccess access, IServiceProvider services, TimeProvider clock)
{
    private const string Root = "v1/operations/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Function("OperationsOverview")]
    public Task<IActionResult> Overview([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Root + "overview")]
        HttpRequest request, CancellationToken token) => Handle(request, "overview", token);

    [Function("OperationsSuppliers")]
    public Task<IActionResult> Suppliers([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Root + "suppliers")]
        HttpRequest request, CancellationToken token) => Handle(request, "suppliers", token);

    [Function("OperationsInventory")]
    public Task<IActionResult> Inventory([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Root + "supplier-inventory")]
        HttpRequest request, CancellationToken token) => Handle(request, "inventory", token);

    [Function("OperationsRuns")]
    public Task<IActionResult> Runs([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Root + "runs")]
        HttpRequest request, CancellationToken token) => Handle(request, "runs", token);

    [Function("OperationsRun")]
    public Task<IActionResult> Run([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Root + "runs/{syncId}")]
        HttpRequest request, string syncId, CancellationToken token) => Handle(request, "run", token, syncId);

    [Function("OperationsDelivery")]
    public Task<IActionResult> Delivery([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Root + "deliveries/{deliveryId}")]
        HttpRequest request, string deliveryId, CancellationToken token) => Handle(request, "delivery", token, deliveryId);

    [Function("OperationsArtifact")]
    public Task<IActionResult> Artifact([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Root + "runs/{syncId}/artifacts/{kind}")]
        HttpRequest request, string syncId, string kind, CancellationToken token) =>
        Handle(request, "evidence", token, syncId, kind);

    private async Task<IActionResult> Handle(HttpRequest request, string resource, CancellationToken caller,
        string? key = null, string? kind = null)
    {
        var headers = request.HttpContext.Response.Headers;
        headers.CacheControl = "no-store";
        headers["X-Content-Type-Options"] = "nosniff";
        var supplied = request.Headers["X-Correlation-ID"];
        var valid = Guid.TryParseExact(supplied.ToString(), "D", out var correlation);
        if (!valid) correlation = Guid.NewGuid();
        headers["X-Correlation-ID"] = correlation.ToString("D");
        using var work = CancellationTokenSource.CreateLinkedTokenSource(caller, request.HttpContext.RequestAborted);
        work.CancelAfter(TimeSpan.FromSeconds(resource == "recovery" ? 30 : 10));
        var token = work.Token;
        try
        {
            var history = services.GetService<IOperationHistory>() ?? throw OperationFault.Missing();
            var principal = await access.AuthenticateAsync(request.HttpContext) ?? throw new OperationFault(401, "unauthorized");
            var permission = resource switch
            {
                "evidence" => "Inspect", "settings" => "Settings", "recovery" => "Recover", _ => "Read"
            };
            var scope = OperatorScope.Create(principal, permission);
            if (supplied.Count > 0 && !valid || resource == "evidence" && kind is not ("raw" or "canonical" or "rejections" or "receipt"))
                throw OperationFault.Invalid();
            var query = OperationQuery.Parse(request, kind ?? resource);
            var partner = resource == "settings" ? OperationQuery.PartnerCode(key!) : query.Partner;
            var partners = scope.Select(partner, key != null);
            var id = key == null || resource == "settings" ? Guid.Empty : OperationQuery.Id(key);
            var result = resource switch
            {
                "settings" => await UpdateAsync(request, scope, partners.Single(), token),
                "recovery" => await RecoverAsync(request, scope, history, partners.Single(), id, token),
                _ => await ReadAsync(history, partners, resource, query, id, kind, correlation, token)
            };
            token.ThrowIfCancellationRequested();
            if (resource == "evidence" && JsonSerializer.SerializeToUtf8Bytes(result, Json).Length > 512 * 1024)
                throw OperationFault.TooLarge();
            return new JsonResult(result, Json) { StatusCode = 200 };
        }
        catch (OperationFault error)
        {
            if (error.Status == 401) headers.WWWAuthenticate = "Bearer";
            if (error.RetryAfter is { } delay) headers.RetryAfter = delay.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Error(error.Status, error.Code);
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested && !request.HttpContext.RequestAborted.IsCancellationRequested)
        {
            return Error(504, "timeout");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is RequestFailedException or IntegrationStorageException or IOException or AggregateException)
        {
            return Error(503, "storage_unavailable");
        }
        catch (InvalidSnapshotException) { return Error(502, "invalid_evidence"); }
        catch (Exception) { return Error(500, "internal_error"); }

        JsonResult Error(int status, string code) =>
            new(new { code, message = "The operation could not be completed.", correlationId = correlation }, Json)
                { StatusCode = status };
    }

    private async Task<object> ReadAsync(IOperationHistory history, string[] partners, string resource,
        OperationQuery query, Guid id, string? kind, Guid correlation, CancellationToken token)
    {
        var erp = services.GetRequiredService<IErpQueries>();
        if (resource == "inventory")
            return await OperationViews.InventoryAsync(erp, partners, query, correlation, token);

        var rows = OperationViews.Filter(await history.ReadAsync(partners, token), query);
        switch (resource)
        {
            case "overview": return OperationViews.Overview(rows, clock);
            case "runs": return query.Slice(rows.Select(e => OperationViews.Run(e)));
            case "suppliers":
                var names = new List<SupplierName>();
                foreach (var code in partners)
                    if (await erp.SupplierAsync(code, query.Search, correlation, token) is { } name) names.Add(name);
                string Sort(SupplierName s) => query.Sort == "partnerCode" ? s.PartnerCode : s.DisplayName;
                var ordered = query.Descending ? names.OrderByDescending(Sort, StringComparer.Ordinal) :
                    names.OrderBy(Sort, StringComparer.Ordinal);
                var suppliers = new List<object>();
                foreach (var supplier in ordered.ThenBy(x => x.PartnerCode, StringComparer.Ordinal))
                {
                    var partnerCode = supplier.PartnerCode;
                    var last = rows.FirstOrDefault(e => e.Run.Identity.PartnerCode == partnerCode && e.Run.Result != null);
                    var setting = services.GetService<BlobSupplierSettings>() is { } settings
                        ? await settings.ReadAsync(partnerCode, token)
                        : new SupplierSetting(partnerCode, true, "\"deployment\"", null);
                    suppliers.Add(new { partnerCode, supplier.DisplayName, setting, lastOutcome = last == null ? null : OperationViews.Run(last) });
                }
                return query.Slice(suppliers);
            case "delivery":
                return OperationViews.Delivery(rows.SingleOrDefault(e => e.Delivery?.DeliveryId == id) ?? throw OperationFault.Missing());
            default:
                var entry = rows.SingleOrDefault(e => e.Run.Identity.SyncId == id) ?? throw OperationFault.Missing();
                return kind == null ? OperationViews.Run(entry, true) :
                    await EvidenceView.ReadAsync(history, entry, kind, query, token);
        }
    }
}
