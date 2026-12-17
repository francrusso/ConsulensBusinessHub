using ConsulensHub.Core;
using ConsulensHub.Worker;
using ConsulensHub.Worker.Automations;

// One-off command: import of the Tidio history (D-112), without starting the background jobs.
if (args.FirstOrDefault() == TidioImportCommand.Name) return await TidioImportCommand.RunAsync(args[1..]);
if (args.FirstOrDefault() == AcImportCommand.Name) return await AcImportCommand.RunAsync(args[1..]);
if (args.FirstOrDefault() == ClickUpImportCommand.Name) return await ClickUpImportCommand.RunAsync(args[1..]);

// Content root = the program folder: a Windows service starts in C:\Windows\system32, where appsettings.json is not.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });

// Working folder for files the Worker writes (Elsa keeps its lock files in App_Data\locks under the current folder): Worker:DataPath on the
// server, a folder the service account may write to (DEPLOYMENT.md); the program folder in development.
var dataPath = builder.Configuration["Worker:DataPath"];
if (!string.IsNullOrWhiteSpace(dataPath))
{
    Directory.CreateDirectory(dataPath);
    Directory.SetCurrentDirectory(dataPath);
}

// Runs as a Windows service on the server; as a console app during development (docs/ARCHITECTURE.md §4).
builder.Services.AddWindowsService(options => options.ServiceName = "ConsulensHub Worker");
builder.Services.AddHubCore(builder.Configuration);
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<SearchIndexRefresher>();
builder.Services.AddHostedService<PlatformSyncWorker>();
builder.Services.AddHostedService<PlatformCopyWorker>();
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
builder.Services.AddHostedService<SyncWorker>();
builder.Services.AddAutomationEngine(builder.Configuration);

var host = builder.Build();
host.Run();
return 0;
