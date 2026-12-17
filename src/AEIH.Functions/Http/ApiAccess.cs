using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace AEIH.Functions.Http;

public sealed class ApiAccess(bool allowLocalAnonymous)
{
    public async Task<ClaimsPrincipal?> AuthenticateAsync(HttpContext context)
    {
        if (allowLocalAnonymous)
        {
            return new ClaimsPrincipal(new ClaimsIdentity("LocalDevelopment"));
        }

        // Authenticate the bearer token independently of any inbound principal headers.
        var result = await context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme).ConfigureAwait(false);
        var principal = result.Principal;
        return result.Succeeded && principal is not null &&
            (principal.HasClaim("idtyp", "app") || principal.FindAll("scp").Any(claim => !string.IsNullOrWhiteSpace(claim.Value)))
            ? principal : null;
    }

    public bool CanSync(ClaimsPrincipal principal, string normalizedPartner) =>
        allowLocalAnonymous || principal.IsInRole($"Inventory.Sync.{normalizedPartner}");

    public static void Register(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var allowLocalAnonymous = environment.IsDevelopment() &&
            configuration.GetValue<bool>("Authentication:AllowLocalAnonymous") &&
            string.IsNullOrEmpty(configuration["WEBSITE_SITE_NAME"]) &&
            string.IsNullOrEmpty(configuration["WEBSITE_INSTANCE_ID"]);
        services.AddSingleton(new ApiAccess(allowLocalAnonymous));

        if (allowLocalAnonymous)
        {
            return;
        }

        var audience = configuration["Authentication:Audience"];
        if (!Guid.TryParse(configuration["Authentication:TenantId"], out var tenant) || tenant == Guid.Empty ||
            string.IsNullOrWhiteSpace(audience))
        {
            throw new InvalidOperationException("Configure Authentication:TenantId and Authentication:Audience for Entra authentication.");
        }

        var issuer = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
        services.AddAuthentication().AddJwtBearer(options =>
        {
            options.Authority = issuer;
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateAudience = true,
                ValidAudience = audience,
                IgnoreTrailingSlashWhenValidatingAudience = false,
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                RoleClaimType = "roles"
            };
        });
    }
}
