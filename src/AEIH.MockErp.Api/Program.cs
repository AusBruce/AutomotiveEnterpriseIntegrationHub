using AEIH.MockErp.Api;
using AEIH.MockErp.Api.Data;
using AEIH.MockErp.Api.Http;
using AEIH.MockErp.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
if (!builder.Environment.IsDevelopment() || !string.IsNullOrEmpty(builder.Configuration["WEBSITE_INSTANCE_ID"]) ||
    !string.IsNullOrEmpty(builder.Configuration["WEBSITE_SITE_NAME"]))
{
    throw new InvalidOperationException("The synthetic Mock ERP is for local Development only.");
}

var path = Path.GetFullPath(builder.Configuration["Erp:DatabasePath"] ?? ".local/mock-erp.db",
    builder.Environment.ContentRootPath);
builder.Services.AddLocalErpAuthentication(builder.Configuration);
builder.Services.AddDbContext<MockErpDbContext>(options => options.UseSqlite(ErpDatabase.ConnectionString(path)));
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = BatchReader.MaxBytes);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<InventoryQueries>();

var app = builder.Build();
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MockErpDbContext>();
    await db.Database.MigrateAsync(app.Lifetime.ApplicationStopping);
}

// Keep Development exception pages (including request headers) out of API responses.
app.UseExceptionHandler(errors => errors.Run(async context =>
{
    var id = context.TraceIdentifier;
    context.Response.Headers["X-Correlation-ID"] = id;
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new
    {
        code = "internal_error", message = "The request failed.", correlationId = id
    }, context.RequestAborted);
}));
app.Use(async (context, next) =>
{
    var supplied = context.Request.Headers["X-Correlation-ID"];
    var valid = RequestValidation.TryUuid(supplied.ToString(), out var id) && supplied.Count == 1;
    var correlationId = valid ? id : Guid.NewGuid();
    context.TraceIdentifier = correlationId.ToString("D");
    context.Response.Headers["X-Correlation-ID"] = context.TraceIdentifier;
    if (supplied.Count > 0 && !valid)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { code = "invalid_request", message = "Invalid correlation ID.", correlationId },
            context.RequestAborted);
        return;
    }
    await ApiError.HandleAsync(context, next, app.Logger);
});
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/openapi/v1.json", () => Results.Stream(
    typeof(Program).Assembly.GetManifestResourceStream("MockErp.v1.json")!, "application/json"))
    .RequireAuthorization();
app.MapInventory();
app.MapGet("/api/v1/health", (HttpContext context) =>
{
    RequestValidation.CheckGet(context);
    return new Health("ok");
})
    .WithName("getErpHealth").RequireAuthorization().Produces(400).Produces(401);
await app.RunAsync();

internal sealed record Health(string Status);
