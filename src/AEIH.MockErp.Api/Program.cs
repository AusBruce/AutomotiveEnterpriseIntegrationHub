using AEIH.MockErp.Api;
using AEIH.MockErp.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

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
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Components ??= new OpenApiComponents();
    document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
    {
        ["Bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer",
            Description = "Local synthetic MVP backend credential only." }
    };
    document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] }];
    return Task.CompletedTask;
}));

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
    var valid = Guid.TryParseExact(supplied.ToString(), "D", out var id) && supplied.Count == 1;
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
    await next(context);
});
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi().RequireAuthorization();
app.MapGet("/api/v1/health", () => new Health("ok"))
    .WithName("getErpHealth").RequireAuthorization().Produces(400).Produces(401);
await app.RunAsync();

internal sealed record Health(string Status);
