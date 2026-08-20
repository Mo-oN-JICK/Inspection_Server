using InspectionAgent;
using InspectionAgent.Data;
using InspectionAgent.Logging;
using InspectionAgent.Models;
using InspectionAgent.Services;

if (args.Contains("--setup", StringComparer.OrdinalIgnoreCase))
{
    AgentSetup.Run(AppContext.BaseDirectory);
    return;
}

if (args.Contains("--check", StringComparer.OrdinalIgnoreCase))
{
    await AgentSetup.CheckAsync(AppContext.BaseDirectory);
    return;
}

if (args.Contains("--show-config", StringComparer.OrdinalIgnoreCase))
{
    AgentSetup.Show(AppContext.BaseDirectory);
    return;
}

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
var options = AgentOptions.Load(builder.Configuration);

builder.Services.AddSingleton(options);
builder.Services.AddWindowsService(service => service.ServiceName = "InspectionAgent");
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddProvider(new DailyFileLoggerProvider(Path.Combine(options.DataDirectory, "logs"), options.LogRetentionDays));
builder.Services.AddSingleton<SqliteQueue>();
builder.Services.AddSingleton<IInspectionDataGenerator, DemoDataGenerator>();
builder.Services.AddSingleton<ServerClient>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
await host.RunAsync();
