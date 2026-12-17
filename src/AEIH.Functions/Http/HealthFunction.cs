using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace AEIH.Functions.Http;

public sealed class HealthFunction(ApiAccess access)
{
    [Function("Health")]
    public async Task<IActionResult> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "health")] HttpRequest request)
    {
        if (await access.AuthenticateAsync(request.HttpContext).ConfigureAwait(false) is null)
        {
            return ApiResponses.Unauthorized(request);
        }

        return new JsonResult(new { status = "ok" }) { StatusCode = 200 };
    }
}
