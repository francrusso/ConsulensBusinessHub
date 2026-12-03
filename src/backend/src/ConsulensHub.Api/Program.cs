using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();          // errors as RFC 9457 (docs/API_SPECIFICATION.md)
builder.Services.AddHealthChecks();
builder.Services.AddHubCore(builder.Configuration);

var app = builder.Build();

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

app.MapHealthChecks("/health");

var api = app.MapGroup("/api/v1");
api.MapGet("/ping", () => Results.Ok(new { status = "ok" }));

// Unknown /api paths return 404; every other path serves the SPA.
app.MapFallback("/api/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
