using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AEIH.MockErp.Api;

// Single backend credential for the local synthetic MVP only.
public static class LocalAuthentication
{
    public static void AddLocalErpAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var token = configuration["Erp:Token"];
        var partners = configuration.GetSection("Erp:Partners").Get<string[]>() ?? [];
        var permissions = configuration.GetSection("Erp:Permissions").Get<string[]>() ?? [];
        if (token is not { Length: >= 32 and <= 256 } || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_') ||
            partners.Length == 0 || partners.Any(p => p is not ("oem-a" or "oem-b")) ||
            permissions.Length == 0 || permissions.Any(p => p is not ("read" or "write")))
        {
            throw new InvalidOperationException("Configure a random local ERP token, allowed partners and permissions.");
        }

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        services.AddAuthentication("Bearer").AddScheme<AuthenticationSchemeOptions, LocalBearerHandler>("Bearer", null);
        services.AddSingleton(new LocalCredential(digest, partners, permissions));
        services.AddAuthorization();
    }
}

internal sealed record LocalCredential(byte[] Digest, string[] Partners, string[] Permissions);

internal sealed class LocalBearerHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, LocalCredential credential)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization;
        if (header.Count != 1 || header[0] is not string value ||
            !value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(value[7..])), credential.Digest))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid local ERP credential."));
        }

        var identity = new ClaimsIdentity(Scheme.Name);
        identity.AddClaims(credential.Partners.Select(p => new Claim("partner", p)));
        identity.AddClaims(credential.Permissions.Select(p => new Claim("permission", p)));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Response.WriteAsJsonAsync(new { code = "unauthorized", message = "A valid bearer token is required.",
            correlationId = Context.TraceIdentifier }, Context.RequestAborted);
    }
}
