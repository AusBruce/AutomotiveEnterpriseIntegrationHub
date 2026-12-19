using System.Security.Claims;
using AEIH.Core.Operations;
using AEIH.Functions.Http;
using Microsoft.AspNetCore.Http;

namespace AEIH.Tests.Http;

public class OperationsTests
{
    [Theory]
    [InlineData("Read.oem-a", "Inspect.oem-b")]
    [InlineData("Read.oem-b", "Inspect.oem-a")]
    public void TC06_RequiresBothRolesForTheSamePartner(string read, string inspect)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new("oid", Guid.NewGuid().ToString()), new("scp", "Operations.Access"),
            new("roles", "Operations." + read), new("roles", "Operations." + inspect)
        ], "Bearer"));
        var error = Assert.Throws<OperationFault>(() => OperatorScope.Create(principal, "Inspect"));
        Assert.Equal(403, error.Status);
    }

    [Fact]
    public void TC04_TC09_DatesAndPagingAreStrict()
    {
        var request = new DefaultHttpContext().Request;
        request.QueryString = new("?fromUtc=2026-01-01T00:00:00Z&page=2147483647&pageSize=100");
        var query = OperationQuery.Parse(request, "runs");
        Assert.Equal(214748364600L, query.Offset);
        Assert.True(query.Descending);
        request.QueryString = new("?pageSize=100&pageSize=1");
        Assert.Throws<OperationFault>(() => OperationQuery.Parse(request, "runs"));
    }

    [Theory]
    [InlineData("{\"token\":\"secret\",\"inventory\":[{\"description\":\"secret\"}]}")]
    [InlineData("{\"secret\":\"<img src=x>")]
    public void TC06_MasksUnknownFieldsAndMalformedValues(string payload)
    {
        var preview = EvidenceView.Preview(System.Text.Encoding.UTF8.GetBytes(payload));
        Assert.True(preview.Redacted);
        Assert.DoesNotContain("secret", preview.Text);
        Assert.DoesNotContain("<img", preview.Text);
    }
}
