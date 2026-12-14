using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Customers;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Api.Organization;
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

// Behind the reverse proxy (D-061): trust forwarded scheme/IP only from the configured proxies.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxy in builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
        options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
});

var app = builder.Build();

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
api.MapSearchEndpoints();
api.MapRoleEndpoints();

// Unknown /api paths return 404; every other path serves the SPA.
app.MapFallback("/api/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
