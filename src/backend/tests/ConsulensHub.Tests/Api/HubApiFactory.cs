using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace ConsulensHub.Tests.Api;

/// <summary>
/// The API with an in-memory database, a controllable clock and a test-only sign-in endpoint
/// (Google cannot be reached from tests: the session cookie is issued exactly as after a Google sign-in).
/// </summary>
public sealed class HubApiFactory(bool supportEnabled = false) : WebApplicationFactory<Program>
{
    // Starts at the real time; tests may move it anywhere (cookies are made session cookies, see below).
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
    private readonly string _databaseName = Guid.NewGuid().ToString();

    /// <summary>Antivirus answer for the next uploads (Defender cannot run in tests).</summary>
    public TestScanner Scanner { get; } = new();

    /// <summary>Attachments folder of this test run, removed at the end.</summary>
    public string AttachmentsPath { get; } = Path.Combine(Path.GetTempPath(), "hub-tests-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Modules:Support:Enabled", supportEnabled ? "true" : "false");
        builder.UseSetting("Modules:Support:AttachmentsPath", AttachmentsPath);
        builder.ConfigureServices(services =>
        {
            services.AddDbContext<HubDbContext>(o => o.UseInMemoryDatabase(_databaseName));
            services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(_databaseName + "-platform"));
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IAttachmentScanner>(Scanner);
            services.AddSingleton<IStartupFilter, TestSignInStartupFilter>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(AttachmentsPath)) Directory.Delete(AttachmentsPath, recursive: true);
    }

    public sealed class TestScanner : IAttachmentScanner
    {
        public AttachmentScanStatus Result { get; set; } = AttachmentScanStatus.Clean;
        public Task<AttachmentScanStatus> ScanAsync(string fullPath, CancellationToken ct) => Task.FromResult(Result);
    }

    public async Task<StaffUser> AddStaffAsync(string email, bool isSuperAdmin = false)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HubDbContext>();
        await db.Database.EnsureCreatedAsync(); // applies seed data (default role "Personale") as the migrations do
        var staff = StaffUser.Create(email, "Mario Rossi", isSuperAdmin);
        db.StaffUsers.Add(staff);
        await db.SaveChangesAsync();
        return staff;
    }

    /// <summary>Platform view rows (fictitious), as if read from `hub.*`.</summary>
    public async Task SeedPlatformAsync(Action<PlatformDbContext> seed)
    {
        using var scope = Services.CreateScope();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        seed(platform);
        await platform.SeedAsync();
    }

    public async Task<T> WithHubAsync<T>(Func<HubDbContext, Task<T>> read)
    {
        using var scope = Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<HubDbContext>());
    }

    public async Task DeactivateAsync(Guid staffId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HubDbContext>();
        (await db.StaffUsers.SingleAsync(s => s.Id == staffId)).Deactivate(Clock.GetUtcNow());
        await db.SaveChangesAsync();
        ((MemoryCache)Services.GetRequiredService<IMemoryCache>()).Clear(); // as if the 1-minute cache had expired
    }

    private sealed class TestSignInStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            // The test HttpClient drops cookies that expired by the real clock, while the server uses the fake clock (often a fixed
            // date): in tests every cookie is a session cookie, so tests do not depend on today's date. The server still checks
            // the expiry inside the ticket with the fake clock.
            app.Use(async (context, nextMiddleware) =>
            {
                context.Response.OnStarting(() =>
                {
                    var cookies = context.Response.Headers.SetCookie;
                    if (cookies.Count > 0)
                        context.Response.Headers.SetCookie = cookies.Select(c => (c ?? "").Contains("1970") ? c : string.Join(';', (c ?? "").Split(';')
                            .Where(part => !part.TrimStart().StartsWith("expires=", StringComparison.OrdinalIgnoreCase)
                                && !part.TrimStart().StartsWith("max-age=", StringComparison.OrdinalIgnoreCase)))).ToArray();
                    return Task.CompletedTask;
                });
                await nextMiddleware();
            });
            app.Map("/__test/sign-in", branch => branch.Run(async context =>
            {
                var staffId = Guid.Parse(context.Request.Query["staffId"]!);
                var db = context.RequestServices.GetRequiredService<HubDbContext>();
                var staff = await db.StaffUsers.SingleAsync(s => s.Id == staffId);
                var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
                await context.SignInAsync(HubAuthentication.CookieScheme, HubAuthentication.CreatePrincipal(staff, now));
            }));
            next(app);
        };
    }
}
