using System.Net.Http.Headers;
using System.Text.Json;
using AEIH.Core.Integration;
using AEIH.Core.Operations;
using AEIH.Infrastructure.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AEIH.Functions.Http;

public sealed partial class OperationsFunction
{
    [Function("OperationsSettings")]
    public Task<IActionResult> Settings([HttpTrigger(AuthorizationLevel.Anonymous, "put",
        Route = Root + "suppliers/{partnerCode}/settings")] HttpRequest request, string partnerCode,
        CancellationToken token) => Handle(request, "settings", token, partnerCode);

    [Function("OperationsRecovery")]
    public Task<IActionResult> Recovery([HttpTrigger(AuthorizationLevel.Anonymous, "post",
        Route = Root + "deliveries/{deliveryId}/recoveries")] HttpRequest request, string deliveryId,
        CancellationToken token) => Handle(request, "recovery", token, deliveryId);

    private static async Task<JsonElement> BodyAsync(HttpRequest request, string[] names, CancellationToken token)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var media) ||
            !string.Equals(media.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            throw new OperationFault(415, "unsupported_media_type");
        var bytes = new byte[1025];
        var length = await request.Body.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        if (length == bytes.Length) throw new OperationFault(413, "payload_too_large");
        try
        {
            var body = JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan(0, length),
                new JsonSerializerOptions { AllowDuplicateProperties = false });
            if (body.ValueKind != JsonValueKind.Object || body.EnumerateObject().Any(p => !names.Contains(p.Name)))
                throw OperationFault.Invalid();
            if (names.Any(name => !body.TryGetProperty(name, out _))) throw new OperationFault(422, "validation_failed");
            return body;
        }
        catch (JsonException) { throw OperationFault.Invalid(); }
    }

    private async Task<object> UpdateAsync(HttpRequest request, OperatorScope scope, string partner, CancellationToken token)
    {
        var settings = services.GetService<BlobSupplierSettings>() ?? throw new OperationFault(409, "supplier_locked");
        var supplied = request.Headers.IfMatch;
        if (supplied.Count == 0) throw new OperationFault(428, "precondition_required");
        if (supplied.Count != 1 || !EntityTagHeaderValue.TryParse(supplied[0], out var tag) ||
            tag.IsWeak || tag.Tag == "*") throw OperationFault.Invalid();
        var body = await BodyAsync(request, ["enabled"], token);
        var value = body.GetProperty("enabled");
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new OperationFault(422, "validation_failed");
        var result = await settings.UpdateAsync(partner, value.GetBoolean(), tag.Tag, scope.Actor, token);
        request.HttpContext.Response.Headers.ETag = result.Version;
        Audit(request, scope, partner, "settings", null);
        return result;
    }

    private async Task<object> RecoverAsync(HttpRequest request, OperatorScope scope, IOperationHistory history,
        string partner, Guid deliveryId, CancellationToken token)
    {
        var body = await BodyAsync(request, ["actionId", "expectedAttempt"], token);
        if (body.GetProperty("actionId") is not { ValueKind: JsonValueKind.String } action ||
            !action.TryGetGuid(out var actionId) || actionId == Guid.Empty ||
            body.GetProperty("expectedAttempt") is not { ValueKind: JsonValueKind.Number } number ||
            !number.TryGetInt32(out var attempt) || attempt <= 0) throw new OperationFault(422, "validation_failed");
        var intent = new RecoveryRequest(deliveryId, attempt, scope.Actor, actionId);
        var record = (await history.ReadAsync([partner], token))
            .SingleOrDefault(e => e.Delivery?.DeliveryId == deliveryId)?.Delivery ?? throw OperationFault.Missing();
        // Acknowledging a prior action never depends on current eligibility or starts another cycle.
        var result = RecoveryResult.Existing(record, intent);
        if (result == null)
        {
            if (services.GetService<DeliverySelection>()?.Includes(record.Identity) != true)
                throw new OperationFault(409, "recovery_ineligible");
            var operation = new OperatorRecovery(services.GetRequiredService<DeliveryProcessor>(),
                (actor, code) => actor == scope.Actor && code == partner && scope.Partners.Contains(code));
            result = await operation.DecideAsync(record.Identity, intent, token);
            // A rival may own the lease before its first checkpoint becomes visible. Only
            // reread this delivery, never resubmit the command or repeat a history scan.
            for (var read = 0; read < 5 && result.Decision == RecoveryDecision.Busy; read++)
            {
                if (read > 0) await Task.Delay(50 * read, token);
                var latest = await history.ReloadAsync(record, token);
                result = RecoveryResult.Existing(latest, intent) ?? result;
                if (latest.Attempt != attempt) break;
            }
        }
        if (result.Grant is not { } grant || grant.Request != intent)
            throw result.Decision switch
            {
                RecoveryDecision.Conflict => new OperationFault(409, "action_conflict"),
                RecoveryDecision.Stale => new OperationFault(409, "stale_attempt"),
                RecoveryDecision.Busy => new OperationFault(409, "recovery_busy"),
                RecoveryDecision.InvalidEvidence => OperationFault.Corrupt(),
                _ => new OperationFault(409, "recovery_ineligible")
            };
        Audit(request, scope, partner, "recovery", actionId);
        return new
        {
            partnerCode = partner, record.Identity.SyncId, deliveryId, actionId, expectedAttempt = attempt,
            grantedAtUtc = grant.GrantedAtUtc.UtcDateTime, outcome = "granted"
        };
    }

    private void Audit(HttpRequest request, OperatorScope scope, string partner, string operation, Guid? action) =>
        services.GetRequiredService<ILogger<OperationsFunction>>().LogInformation(
            "Operations {Operation} tenant {Tenant} actor {Actor} partner {Partner} action {Action} correlation {Correlation}",
            operation, services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["Authentication:TenantId"],
            scope.Actor, partner, action, request.HttpContext.Response.Headers["X-Correlation-ID"].ToString());
}
