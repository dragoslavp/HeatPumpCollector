using HeatPumpCollector;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "HeatPumpCollector");

builder.Services.Configure<CollectorSettings>(
    builder.Configuration.GetSection("Collector"));

var connectionString = builder.Configuration.GetConnectionString("HeatPump");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Missing ConnectionStrings:HeatPump. Set ConnectionStrings__HeatPump " +
        "as an environment variable or in a protected, untracked local configuration file.");
}

builder.Services.AddSingleton(new TelemetryRepository(connectionString));
builder.Services.AddSingleton<ModbusReader>();
builder.Services.AddSingleton<LocalSpool>();
builder.Services.AddHostedService<CollectorWorker>();
await builder.Build().RunAsync();
