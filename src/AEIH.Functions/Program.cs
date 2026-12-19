using AEIH.Functions;
using AEIH.Functions.Http;
using AEIH.Infrastructure.Oem;
using AEIH.Infrastructure.Storage;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
ApiAccess.Register(builder.Services, builder.Configuration, builder.Environment);
builder.Services.AddOemInventoryAdapters(builder.Configuration.GetSection("Oem"));
builder.Services.AddInventoryBlobStorage(builder.Configuration.GetSection("Storage"));
builder.Services.AddLocalDelivery(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddOperations(builder.Configuration, builder.Environment.IsDevelopment());

if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPLICATIONINSIGHTS_CONNECTION_STRING")))
{
    builder.Services.AddOpenTelemetry()
        .UseFunctionsWorkerDefaults()
        .UseAzureMonitorExporter();
}

builder.Build().Run();
