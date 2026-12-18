using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AEIH.MockErp.Api.Data;

// Migration scaffolding needs the model, without web credentials or a live database.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<MockErpDbContext>
{
    public MockErpDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<MockErpDbContext>()
            .UseSqlite(ErpDatabase.ConnectionString(":memory:")).Options;
        return new MockErpDbContext(options);
    }
}
