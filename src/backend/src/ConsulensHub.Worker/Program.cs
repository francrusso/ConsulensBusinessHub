using ConsulensHub.Core;
using ConsulensHub.Worker;
using ConsulensHub.Worker.Automations;

// One-off command: import of the Tidio history (D-112), without starting the background jobs.
if (args.FirstOrDefault() == TidioImportCommand.Name) return await TidioImportCommand.RunAsync(args[1..]);
if (args.FirstOrDefault() == AcImportCommand.Name) return await AcImportCommand.RunAsync(args[1..]);
if (args.FirstOrDefault() == ClickUpImportCommand.Name) return await ClickUpImportCommand.RunAsync(args[1..]);

var builder = Host.CreateApplicationBuilder(args);

// Runs as a Windows service on the server; as a console app during development (docs/ARCHITECTURE.md §4).
builder.Services.AddWindowsService(options => options.ServiceName = "ConsulensHub Worker");
builder.Services.AddHubCore(builder.Configuration);
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<SearchIndexRefresher>();
builder.Services.AddHostedService<PlatformSyncWorker>();
builder.Services.AddHostedService<SupportAutoCloser>();
builder.Services.AddHostedService<SupportSlaMonitor>();
builder.Services.AddHostedService<SupportEmailWorker>();
builder.Services.AddHostedService<CaseOrderWorker>();
builder.Services.AddHostedService<CaseMonitor>();
builder.Services.AddHostedService<CrmMonitor>();
builder.Services.AddHostedService<ProjectFolderMonitor>();
builder.Services.AddHostedService<ForgottenTimerMonitor>();
builder.Services.AddHostedService<EmailWorker>();
builder.Services.AddHostedService<CommerceWorker>();
builder.Services.AddHostedService<ActiveCampaignWorker>();
builder.Services.AddAutomationEngine(builder.Configuration);

var host = builder.Build();
host.Run();
return 0;
