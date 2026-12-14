using ConsulensHub.Core;
using ConsulensHub.Worker;

var builder = Host.CreateApplicationBuilder(args);

// Runs as a Windows service on the server; as a console app during development (docs/ARCHITECTURE.md §4).
builder.Services.AddWindowsService(options => options.ServiceName = "ConsulensHub Worker");
builder.Services.AddHubCore(builder.Configuration);
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<SearchIndexRefresher>();
builder.Services.AddHostedService<PlatformSyncWorker>();
builder.Services.AddHostedService<SupportAutoCloser>();

var host = builder.Build();
host.Run();
