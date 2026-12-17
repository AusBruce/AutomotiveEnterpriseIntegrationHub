using System.Security.Claims;
using System.Security.Cryptography;
using AEIH.Functions.Http;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moq;

namespace AEIH.Tests.Http;

public class EntraAuthenticationTests
{
    private const string Tenant = "65fe02d2-0efe-4772-ae01-448ddfc10f14";
    private const string Issuer = "https://login.microsoftonline.com/" + Tenant + "/v2.0";
    private const string Audience = "api://aeih-test";

    [Theory]
    [InlineData("valid", true)]
    [InlineData("wrong-issuer", false)]
    [InlineData("wrong-audience", false)]
    [InlineData("wrong-signature", false)]
    [InlineData("expired", false)]
    [InlineData("id-token", false)]
    public async Task BearerBoundary_VerifiesTokensAndOnlyGrantsTheSignedPartnerRole(string scenario, bool accepted)
    {
        using var rsa = RSA.Create(2048);
        using var untrustedRsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "aeih-tests" };
        var signer = scenario == "wrong-signature"
            ? new RsaSecurityKey(untrustedRsa) { KeyId = key.KeyId } : key;
        var services = new ServiceCollection().AddLogging();
        ApiAccess.Register(services, Configuration(), Mock.Of<IHostEnvironment>(host => host.EnvironmentName == "Production"));
        services.PostConfigure<JwtBearerOptions>("Bearer", options =>
        {
            var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
            metadata.SigningKeys.Add(key);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
        });
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<ApiAccess>();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var claims = new Dictionary<string, object> { ["roles"] = new[] { "Inventory.Sync.oem-a" } };
        if (scenario != "id-token")
        {
            claims["idtyp"] = "app";
        }

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = scenario == "wrong-issuer" ? "https://issuer.example.test" : Issuer,
            Audience = scenario == "wrong-audience" ? "api://untrusted" : Audience,
            Claims = claims,
            IssuedAt = DateTime.UtcNow.AddHours(-1),
            NotBefore = DateTime.UtcNow.AddHours(-1),
            Expires = scenario == "expired" ? DateTime.UtcNow.AddMinutes(-15) : DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(signer, SecurityAlgorithms.RsaSha256)
        });
        context.Request.Headers.Authorization = $"Bearer {token}";
        context.Request.Headers["X-MS-CLIENT-PRINCIPAL"] = "forged";
        var principal = await access.AuthenticateAsync(context);

        Assert.Equal(accepted, principal is not null);
        if (principal is not null)
        {
            Assert.True(access.CanSync(principal, "oem-a"));
            Assert.False(access.CanSync(principal, "oem-b"));
        }
    }

    [Theory]
    [InlineData("Production", null, false)]
    [InlineData("Development", "azure-instance", false)]
    [InlineData("Development", null, true)]
    public async Task LocalBypass_RequiresDevelopmentAndIsDisabledOnAzure(
        string environment, string? azureInstance, bool bypass)
    {
        var services = new ServiceCollection().AddLogging();
        ApiAccess.Register(services, Configuration(azureInstance), Mock.Of<IHostEnvironment>(host => host.EnvironmentName == environment));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<ApiAccess>();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("idtyp", "app")], "forged"));
        Assert.Equal(bypass, await access.AuthenticateAsync(context) is not null);
    }

    private static IConfiguration Configuration(string? azureInstance = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:TenantId"] = Tenant,
            ["Authentication:Audience"] = Audience,
            ["Authentication:AllowLocalAnonymous"] = "true",
            ["WEBSITE_INSTANCE_ID"] = azureInstance
        }).Build();
}
