using System.Security.Cryptography;
using AEIH.MockErp.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AEIH.MockErp.Tests;

public sealed class LocalAuthenticationTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("wrong")]
    [InlineData("multiple")]
    [InlineData("valid")]
    public async Task OnlyConfiguredBearerProducesScopedPrincipal(string scenario)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Erp:Token"] = token, ["Erp:Partners:0"] = "oem-a", ["Erp:Permissions:0"] = "read"
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddLocalErpAuthentication(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (scenario != "missing")
            http.Request.Headers.Authorization = "Bearer " + (scenario == "wrong" ? token + "x" : token);
        if (scenario == "multiple")
            http.Request.Headers.Append("Authorization", "Bearer " + token);

        var result = await http.AuthenticateAsync();
        Assert.Equal(scenario == "valid", result.Succeeded);
        if (result.Succeeded)
        {
            Assert.True(result.Principal.HasClaim("partner", "oem-a"));
            Assert.False(result.Principal.HasClaim("partner", "oem-b"));
            Assert.True(result.Principal.HasClaim("permission", "read"));
            Assert.False(result.Principal.HasClaim("permission", "write"));
            Assert.DoesNotContain(result.Principal.Claims, claim => claim.Value.Contains(token));
        }
    }

    [Fact]
    public void MissingConfigurationFailsClosed() =>
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddLocalErpAuthentication(new ConfigurationBuilder().Build()));
}
