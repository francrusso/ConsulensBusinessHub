using ConsulensHub.Api.Sync;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Cases;
using ConsulensHub.Api.Crm;
using ConsulensHub.Api.Automations;
using ConsulensHub.Api.Commerce;
using ConsulensHub.Api.Integrations;
using ConsulensHub.Api.Email;
using ConsulensHub.Api.Tasks;
using ConsulensHub.Api.Customers;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Api.Organization;
using ConsulensHub.Api.Projects;
using ConsulensHub.Api.Support;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();          // errors as RFC 9457 (docs/API_SPECIFICATION.md)
builder.Services.AddExceptionHandler<HubExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddHealthChecks();
builder.Services.AddHubCore(builder.Configuration);
builder.Services.AddHubAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddHubAntiforgery(builder.Environment);
builder.Services.AddSignalR();
builder.Services.AddWidgetRateLimits();
builder.Services.AddLeadFormRateLimit();
builder.Services.AddSingleton<ISupportRealtime, SignalRSupportRealtime>();
builder.Services.AddSingleton<ConsulensHub.Core.Modules.Chat.IChatRealtime, ConsulensHub.Api.Chat.SignalRChatRealtime>();

// Behind the reverse proxy (D-061): trust forwarded scheme/IP only from the configured proxies.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxy in builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
        options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
});

var app = builder.Build();

// Attachments are never downloadable without the antivirus check (D-094): "None" only on a developer machine.
if (!app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>($"{SupportOptions.SectionName}:Enabled")
    && string.Equals(app.Configuration[$"{SupportOptions.SectionName}:Antivirus"], "None", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Modules:Support:Antivirus = None è ammesso solo in sviluppo: gli allegati vanno controllati con Microsoft Defender.");

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseMiddleware<SecurityHeadersMiddleware>();

// The built React app (src/frontend/dist) is copied to wwwroot at publish time.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseHubAntiforgery();

app.MapHealthChecks("/health");

// Every API endpoint requires a signed-in staff member unless marked AllowAnonymous.
var api = app.MapGroup("/api/v1").RequireAuthorization();
api.MapGet("/ping", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapAuthEndpoints(api);
api.MapOrganizationEndpoints();
api.MapAuditEndpoints();
api.MapCustomerEndpoints();
api.MapNoteEndpoints();
api.MapNotificationEndpoints();
api.MapPresenceEndpoints();
api.MapSearchEndpoints();
api.MapRoleEndpoints();
api.MapCaseEndpoints();
api.MapTaskEndpoints();
api.MapPlanningEndpoints();
ConsulensHub.Api.Chat.ChatEndpoints.MapChatEndpoints(api);
ConsulensHub.Api.Projects.GoalEndpoints.MapGoalEndpoints(api);
api.MapWorkAttachmentEndpoints();
api.MapCrmEndpoints();
api.MapProjectEndpoints();
api.MapProjectFeatureEndpoints();
api.MapEmailEndpoints();
api.MapCommerceEndpoints();
api.MapAutomationEndpoints();
api.MapIntegrationEndpoints();
api.MapSyncEndpoints();
app.MapLeadFormEndpoints();
app.MapPublicEmailEndpoints();
app.MapPublicCommerceEndpoints();
app.MapPublicIntegrationEndpoints();
app.MapPlatformEventEndpoints();

// Support (Fase 2) exists only where the deploy turns it on (D-003, D-040): otherwise its paths are unknown (404).
if (app.Configuration.GetValue<bool>($"{SupportOptions.SectionName}:Enabled"))
{
    api.MapSupportEndpoints();
    app.MapWidgetEndpoints();
    app.MapHub<SupportHub>("/hubs/support").RequireAuthorization();
    app.MapHub<WidgetHub>("/hubs/widget");
    app.MapHub<ConsulensHub.Api.Chat.ChatHub>("/hubs/chat").RequireAuthorization();
}

// Unknown /api paths return 404; every other path serves the SPA.
app.MapFallback("/api/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
