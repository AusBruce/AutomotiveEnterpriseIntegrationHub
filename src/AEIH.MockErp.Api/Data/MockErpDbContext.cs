using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AEIH.MockErp.Api.Data;

public static class ErpDatabase
{
    public static string ConnectionString(string path) =>
        new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false, DefaultTimeout = 2 }.ToString();
}

public sealed class MockErpDbContext(DbContextOptions<MockErpDbContext> options) : DbContext(options)
{
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierInventory> SupplierInventory => Set<SupplierInventory>();
    public DbSet<DeliveryReceipt> DeliveryReceipts => Set<DeliveryReceipt>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration)
    {
        configuration.Properties<DateTimeOffset>().HaveConversion<UtcTicks>();
        configuration.Properties<Guid>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.ApplyConfiguration(new SupplierConfiguration());
        model.ApplyConfiguration(new ReceiptConfiguration());
        model.ApplyConfiguration(new InventoryConfiguration());
    }

    private sealed class UtcTicks() : ValueConverter<DateTimeOffset, long>(value => value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
}
