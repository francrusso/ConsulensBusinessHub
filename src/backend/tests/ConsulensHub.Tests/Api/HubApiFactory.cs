extern alias worker;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Modules.Support.Email;
using ConsulensHub.Core.Modules.Support.Import;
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
public sealed class HubApiFactory(bool supportEnabled = false, bool automationEngine = false, bool timeReport = false, bool chatAudit = false,
    bool syncEnabled = false) : WebApplicationFactory<Program>
{
    // Starts at a fixed date before every date the tests set, so a test written today still runs tomorrow (a fake clock cannot go back);
    // tests may move it forward anywhere (cookies are made session cookies, see below).
    public FakeAcReader AcReader { get; } = new();
    public FakeClickUpReader ClickUpReader { get; } = new();
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly string _databaseName = Guid.NewGuid().ToString();

    /// <summary>Antivirus answer for the next uploads (Defender cannot run in tests).</summary>
    public TestScanner Scanner { get; } = new();

    /// <summary>Gmail of the tests: mailboxes, inbox and sent emails in memory (Google cannot be reached from tests).</summary>
    public FakeGmail Gmail { get; } = new();

    /// <summary>Brevo of the tests: the bulk emails sent, in memory.</summary>
    public FakeBulkSender Bulk { get; } = new();
    public FakeCommerceFeed Commerce { get; } = new();

    /// <summary>ActiveCampaign and Calendly of the tests (their APIs cannot be reached from tests).</summary>
    public FakeActiveCampaign ActiveCampaign { get; } = new();
    public FakeCalendly Calendly { get; } = new();

    /// <summary>Files the Tidio chats link to (the Tidio storage cannot be reached from tests): address → content.</summary>
    public FakeTidioFiles TidioFiles { get; } = new();

    /// <summary>Attachments folder of this test run, removed at the end.</summary>
    public string AttachmentsPath { get; } = Path.Combine(Path.GetTempPath(), "hub-tests-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Modules:Support:Enabled", supportEnabled ? "true" : "false");
        builder.UseSetting("Modules:Support:AttachmentsPath", AttachmentsPath);
        builder.UseSetting("Modules:Support:Email:ClientId", "client-di-prova");
        builder.UseSetting("Modules:Support:Email:ClientSecret", "segreto-di-prova");
        builder.UseSetting("Modules:Support:Email:PlatformChatUrl", "https://piattaforma.esempio.it");
        builder.UseSetting("Modules:Support:Email:WebsiteChatUrl", "https://sito.esempio.it");
        builder.UseSetting("Modules:Support:TidioImport:AutomaticSenders:0", "Messaggio automatico");
        builder.UseSetting("Modules:Support:TidioImport:GmailPauseMilliseconds", "0");
        builder.UseSetting("Modules:Crm:IpHashSalt", "sale-solo-per-i-test");
        builder.UseSetting("Modules:Crm:LeadFormAllowedOrigins:0", "https://sito.esempio.it");
        builder.UseSetting("Modules:Email:BrevoApiKey", "chiave-di-prova");
        builder.UseSetting("Modules:Email:BrevoWebhookSecret", "segreto-webhook-di-prova");
        builder.UseSetting("Modules:Email:AllowedSenders:0", "news@consulens.test");
        builder.UseSetting("Modules:Email:PublicBaseUrl", "https://hub.consulens.test");
        builder.UseSetting("Modules:Email:BatchSize", "2");
        builder.UseSetting("Modules:Commerce:WooWebhookSecret", "segreto-woo-di-prova");
        builder.UseSetting("Modules:ActiveCampaign:BaseUrl", "https://prova.api-us1.com");
        builder.UseSetting("Modules:ActiveCampaign:ApiToken", "chiave-ac-di-prova");
        builder.UseSetting("Modules:ActiveCampaign:SendCommands", "true");
        builder.UseSetting("Modules:ActiveCampaign:WebhookSecret", "segreto-ac-di-prova");
        builder.UseSetting("Modules:ActiveCampaign:RenewalDateFieldId", "41");
        builder.UseSetting("Modules:ActiveCampaign:SubscriptionStatusFieldId", "42");
        builder.UseSetting("Modules:Calendly:WebhookSigningKey", "chiave-calendly-di-prova");
        builder.UseSetting("Modules:Projects:TimeReportEnabled", timeReport ? "true" : "false");
        builder.UseSetting("Modules:Chat:AuditEnabled", chatAudit ? "true" : "false");
        builder.UseSetting("Modules:Sync:ActiveCampaign:Enabled", syncEnabled ? "true" : "false");
        builder.UseSetting("Modules:Sync:ClickUp:Enabled", syncEnabled ? "true" : "false");
        builder.ConfigureServices(services =>
        {
            services.AddDbContext<HubDbContext>(o => o.UseInMemoryDatabase(_databaseName));
            services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(_databaseName + "-platform"));
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IAttachmentScanner>(Scanner);
            services.AddSingleton<IGmailClient>(Gmail);
            services.AddSingleton<ConsulensHub.Core.Modules.Email.IBulkEmailSender>(Bulk);
            services.AddSingleton<ConsulensHub.Core.Modules.Commerce.ICommerceFeed>(Commerce);
            services.AddSingleton<ITidioFileSource>(TidioFiles);
            services.AddSingleton<ConsulensHub.Core.Modules.ActiveCampaign.IActiveCampaignClient>(ActiveCampaign);
            services.AddSingleton<ConsulensHub.Core.Modules.ActiveCampaign.IAcReader>(AcReader);
            services.AddSingleton<ConsulensHub.Core.Modules.Sync.IClickUpReader>(ClickUpReader);
            services.AddSingleton<ConsulensHub.Core.Modules.Calendly.ICalendlyClient>(Calendly);
            services.AddSingleton<IStartupFilter, TestSignInStartupFilter>();
            // Elsa runs only in the Worker; tests that need it add it here, in memory.
            if (automationEngine) worker::ConsulensHub.Worker.Automations.AutomationElsa.AddAutomationEngine(services, null, runDispatcher: false);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(AttachmentsPath)) Directory.Delete(AttachmentsPath, recursive: true);
    }

    /// <summary>ActiveCampaign in memory: contacts by email, the calls made, and a switch that makes the next calls fail.</summary>
    public sealed class FakeActiveCampaign : ConsulensHub.Core.Modules.ActiveCampaign.IActiveCampaignClient
    {
        public Dictionary<string, long> Contacts { get; } = [];
        public Dictionary<long, HashSet<string>> Tags { get; } = [];
        public List<string> Calls { get; } = [];
        public Dictionary<string, List<ConsulensHub.Core.Modules.ActiveCampaign.AcNamedItem>> Lists { get; } = [];
        /// <summary>Set: every call throws it (e.g. a 503 to test the retries).</summary>
        public Exception? FailWith { get; set; }
        public bool IsConfigured => true;

        private void Call(string text) { if (FailWith is { } e) throw e; Calls.Add(text); }
        private long Id(string email) => Contacts.TryGetValue(email, out var id) ? id : Contacts[email] = 1000 + Contacts.Count;

        public Task<long> SyncContactAsync(string email, ConsulensHub.Core.Modules.ActiveCampaign.AcContactData? data, CancellationToken ct)
        { Call($"sync {email} {data?.FirstName}"); return Task.FromResult(Id(email)); }
        public Task SetFieldAsync(string email, string fieldId, string value, CancellationToken ct) { Call($"field {email} {fieldId}={value}"); Id(email); return Task.CompletedTask; }
        public Task AddTagAsync(long contactId, string tagId, CancellationToken ct)
        { Call($"tag+ {contactId} {tagId}"); (Tags.TryGetValue(contactId, out var t) ? t : Tags[contactId] = []).Add(tagId); return Task.CompletedTask; }
        public Task RemoveTagAsync(long contactId, string tagId, CancellationToken ct)
        { Call($"tag- {contactId} {tagId}"); if (Tags.TryGetValue(contactId, out var t)) t.Remove(tagId); return Task.CompletedTask; }
        public Task<bool> HasTagAsync(long contactId, string tagId, CancellationToken ct) =>
            Task.FromResult(Tags.TryGetValue(contactId, out var t) && t.Contains(tagId));
        public Task SetListStatusAsync(long contactId, string listId, bool subscribed, CancellationToken ct) { Call($"list {contactId} {listId} {subscribed}"); return Task.CompletedTask; }
        public Task AddToAutomationAsync(long contactId, string automationId, CancellationToken ct) { Call($"automation {contactId} {automationId}"); return Task.CompletedTask; }
        public Task<long?> FindContactAsync(string email, CancellationToken ct) => Task.FromResult(Contacts.TryGetValue(email, out var id) ? id : (long?)null);
        public Task<IReadOnlyList<ConsulensHub.Core.Modules.ActiveCampaign.AcNamedItem>> ListAsync(string resource, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ConsulensHub.Core.Modules.ActiveCampaign.AcNamedItem>>(Lists.TryGetValue(resource, out var l) ? l : []);
    }

    /// <summary>
    /// ActiveCampaign read through its API, in memory: items by resource. Paging and the status of deals are honoured, the "updated after"
    /// filters are not (the alignment must be idempotent anyway); notes asked newest first come newest first.
    /// </summary>
    public sealed class FakeAcReader : ConsulensHub.Core.Modules.ActiveCampaign.IAcReader
    {
        public Dictionary<string, List<System.Text.Json.Nodes.JsonObject>> Data { get; } = [];
        public List<string> Calls { get; } = [];
        public bool IsConfigured => true;

        public void Set(string resource, params object[] items) =>
            Data[resource] = items.Select(i => (System.Text.Json.Nodes.JsonObject)System.Text.Json.JsonSerializer.SerializeToNode(i)!).ToList();

        public Task<System.Text.Json.Nodes.JsonNode?> GetAsync(string pathAndQuery, CancellationToken ct)
        {
            Calls.Add(pathAndQuery);
            var parts = pathAndQuery.Split('?', 2);
            var query = (parts.Length > 1 ? parts[1] : "").Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(q => q.Split('=', 2)).ToDictionary(q => Uri.UnescapeDataString(q[0]), q => q.Length > 1 ? Uri.UnescapeDataString(q[1]) : "");
            var path = parts[0].Split('/');
            var items = Data.GetValueOrDefault(path[0]) ?? [];
            if (path.Length > 1)
            {
                var one = items.FirstOrDefault(i => i["id"]?.ToString() == path[1]);
                return Task.FromResult<System.Text.Json.Nodes.JsonNode?>(one is null ? null : new System.Text.Json.Nodes.JsonObject { [path[0].TrimEnd('s')] = one.DeepClone() });
            }
            IEnumerable<System.Text.Json.Nodes.JsonObject> list = items;
            if (query.TryGetValue("filters[status]", out var status)) list = list.Where(i => i["status"]?.ToString() == status);
            if (query.GetValueOrDefault("orders[cdate]") == "DESC") list = list.OrderByDescending(i => DateTimeOffset.Parse(i["cdate"]!.ToString()));
            var offset = int.Parse(query.GetValueOrDefault("offset", "0"));
            var limit = int.Parse(query.GetValueOrDefault("limit", "100"));
            var page = new System.Text.Json.Nodes.JsonArray(list.Skip(offset).Take(limit).Select(i => (System.Text.Json.Nodes.JsonNode)i.DeepClone()).ToArray());
            return Task.FromResult<System.Text.Json.Nodes.JsonNode?>(new System.Text.Json.Nodes.JsonObject { [path[0]] = page });
        }
    }

    /// <summary>ClickUp read through its API, in memory: the answer of each path (without the query), and the calls made.</summary>
    public sealed class FakeClickUpReader : ConsulensHub.Core.Modules.Sync.IClickUpReader
    {
        public Dictionary<string, Func<IReadOnlyDictionary<string, string>, object?>> Routes { get; } = [];
        public List<string> Calls { get; } = [];
        public bool IsConfigured => true;
        public string TeamId => "900";
        /// <summary>Set to make every call fail, as when ClickUp is down.</summary>
        public Exception? FailWith { get; set; }

        public Task<System.Text.Json.Nodes.JsonNode?> GetAsync(string pathAndQuery, CancellationToken ct)
        {
            Calls.Add(pathAndQuery);
            if (FailWith is not null) throw FailWith;
            var parts = pathAndQuery.Split('?', 2);
            var query = (parts.Length > 1 ? parts[1] : "").Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(q => q.Split('=', 2)).GroupBy(q => Uri.UnescapeDataString(q[0])).ToDictionary(g => g.Key, g => g.Last().Length > 1 ? Uri.UnescapeDataString(g.Last()[1]) : "");
            var answer = Routes.TryGetValue(parts[0], out var route) ? route(query) : null;
            return Task.FromResult(answer is null ? null : System.Text.Json.JsonSerializer.SerializeToNode(answer));
        }
    }

    public sealed class FakeCalendly : ConsulensHub.Core.Modules.Calendly.ICalendlyClient
    {
        public List<ConsulensHub.Core.Modules.Calendly.CalendlyEventType> EventTypes { get; } = [];
        public bool IsConfigured => EventTypes.Count > 0;
        public Task<IReadOnlyList<ConsulensHub.Core.Modules.Calendly.CalendlyEventType>> EventTypesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ConsulensHub.Core.Modules.Calendly.CalendlyEventType>>(EventTypes);
    }

    /// <summary>WooCommerce in memory: the "modified after" pages are computed from the lists, as the REST API does.</summary>
    public sealed class FakeCommerceFeed : ConsulensHub.Core.Modules.Commerce.ICommerceFeed
    {
        public List<ConsulensHub.Core.Modules.Commerce.WooOrderData> Orders { get; } = [];
        public List<ConsulensHub.Core.Modules.Commerce.WooSubscriptionData> Subscriptions { get; } = [];
        public bool IsConfigured => true;

        public Task<ConsulensHub.Core.Modules.Commerce.FeedPage<ConsulensHub.Core.Modules.Commerce.WooOrderData>> OrdersModifiedAfterAsync(DateTimeOffset after, int page, CancellationToken ct) =>
            Task.FromResult(new ConsulensHub.Core.Modules.Commerce.FeedPage<ConsulensHub.Core.Modules.Commerce.WooOrderData>(
                Orders.Where(o => o.ModifiedAt > after).OrderBy(o => o.ModifiedAt).Skip((page - 1) * 100).Take(100).ToList(), false));

        public Task<ConsulensHub.Core.Modules.Commerce.FeedPage<ConsulensHub.Core.Modules.Commerce.WooSubscriptionData>> SubscriptionsModifiedAfterAsync(DateTimeOffset after, int page, CancellationToken ct) =>
            Task.FromResult(new ConsulensHub.Core.Modules.Commerce.FeedPage<ConsulensHub.Core.Modules.Commerce.WooSubscriptionData>(
                Subscriptions.Where(o => o.ModifiedAt > after).OrderBy(o => o.ModifiedAt).Skip((page - 1) * 100).Take(100).ToList(), false));

        public Task<ConsulensHub.Core.Modules.Commerce.WooOrderData?> OrderAsync(long id, CancellationToken ct) =>
            Task.FromResult(Orders.LastOrDefault(o => o.Id == id));

        public Task<ConsulensHub.Core.Modules.Commerce.WooSubscriptionData?> SubscriptionAsync(long id, CancellationToken ct) =>
            Task.FromResult(Subscriptions.LastOrDefault(o => o.Id == id));
    }

    public sealed class FakeBulkSender : ConsulensHub.Core.Modules.Email.IBulkEmailSender
    {
        public List<ConsulensHub.Core.Modules.Email.BulkEmail> Sent { get; } = [];
        public ConsulensHub.Core.Modules.Email.BulkEmailException? Error { get; set; }

        public Task<string> SendAsync(ConsulensHub.Core.Modules.Email.BulkEmail email, CancellationToken ct)
        {
            if (Error is { } error) return Task.FromException<string>(error);
            Sent.Add(email);
            return Task.FromResult($"<brevo-{Sent.Count}@smtp-relay.test>");
        }
    }

    public sealed class FakeGmail : IGmailClient
    {
        private int _history = 100;
        public string AccountEmail { get; set; } = "assistenza@consulens.test";
        public List<(string Id, byte[] Raw)> Inbox { get; } = [];
        public List<byte[]> Sent { get; } = [];
        public List<string> Revoked { get; } = [];
        public GmailException? SendError { get; set; }
        public GmailException? HistoryError { get; set; }

        /// <summary>An email arrives in the inbox.</summary>
        public void Deliver(string raw)
        {
            Inbox.Add(($"g{Inbox.Count + 1}", System.Text.Encoding.UTF8.GetBytes(raw.ReplaceLineEndings("\r\n"))));
            _history++;
        }

        public string AuthorizationUrl(string redirectUri, string state, string loginHint) =>
            $"https://accounts.google.test/auth?redirect_uri={Uri.EscapeDataString(redirectUri)}&login_hint={Uri.EscapeDataString(loginHint)}&state={Uri.EscapeDataString(state)}";
        public Task<GmailAuthorization> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct) =>
            Task.FromResult(new GmailAuthorization($"refresh-{code}", AccountEmail, _history.ToString()));
        public Task<GmailProfile> GetProfileAsync(string refreshToken, CancellationToken ct) => Task.FromResult(new GmailProfile(AccountEmail, _history.ToString()));
        public Task<GmailHistory> ListNewInboxMessagesAsync(string refreshToken, string startHistoryId, CancellationToken ct) =>
            HistoryError is { } error ? Task.FromException<GmailHistory>(error) : Task.FromResult(new GmailHistory(Inbox.Select(m => m.Id).ToList(), _history.ToString()));
        public Task<byte[]> GetRawAsync(string refreshToken, string messageId, CancellationToken ct) =>
            Task.FromResult(Inbox.Concat(Archive.SelectMany(t => t.Messages)).First(m => m.Id == messageId).Raw);

        /// <summary>Older threads of the mailbox (history before the Hub), read by the Tidio import.</summary>
        public List<(string ThreadId, List<(string Id, byte[] Raw)> Messages)> Archive { get; } = [];
        public string? LastThreadQuery { get; private set; }

        public void Archived(string threadId, params string[] raws) =>
            Archive.Add((threadId, raws.Select((r, i) => ($"{threadId}-m{i + 1}", System.Text.Encoding.UTF8.GetBytes(r.ReplaceLineEndings("\r\n")))).ToList()));

        public Task<IReadOnlyList<string>> ListThreadIdsAsync(string refreshToken, string query, CancellationToken ct)
        {
            LastThreadQuery = query;
            return Task.FromResult<IReadOnlyList<string>>(Archive.Select(t => t.ThreadId).ToList());
        }

        public Task<IReadOnlyList<string>> GetThreadMessageIdsAsync(string refreshToken, string threadId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<string>>(Archive.Single(t => t.ThreadId == threadId).Messages.Select(m => m.Id).ToList());
        public string AuthorizationUrlFor(string redirectUri, string state, string? loginHint, IReadOnlyList<string> scopes) =>
            $"https://accounts.google.test/auth?redirect_uri={Uri.EscapeDataString(redirectUri)}&scope={Uri.EscapeDataString(string.Join(' ', scopes))}&state={Uri.EscapeDataString(state)}";
        /// <summary>Sent in a thread: kept in the archive, so the thread can be read back (replies of email 1:1).</summary>
        public Task<(string Id, string ThreadId)> SendInThreadAsync(string refreshToken, byte[] raw, string? threadId, CancellationToken ct)
        {
            if (SendError is { } error) return Task.FromException<(string, string)>(error);
            Sent.Add(raw);
            var thread = threadId ?? $"thr{Sent.Count}";
            var id = $"sent{Sent.Count}";
            var existing = Archive.FindIndex(t => t.ThreadId == thread);
            if (existing < 0) Archive.Add((thread, [(id, raw)]));
            else Archive[existing].Messages.Add((id, raw));
            return Task.FromResult((id, thread));
        }
        public Task<string> SendAsync(string refreshToken, byte[] raw, CancellationToken ct)
        {
            if (SendError is { } error) return Task.FromException<string>(error);
            Sent.Add(raw);
            return Task.FromResult($"sent{Sent.Count}");
        }
        public Task RevokeAsync(string refreshToken, CancellationToken ct)
        {
            Revoked.Add(refreshToken);
            return Task.CompletedTask;
        }
    }

    public sealed class FakeTidioFiles : ITidioFileSource
    {
        public Dictionary<string, byte[]> Files { get; } = [];
        public List<string> Requested { get; } = [];

        public Task<Stream?> OpenAsync(string url, CancellationToken ct)
        {
            Requested.Add(url);
            return Task.FromResult<Stream?>(Files.TryGetValue(url, out var bytes) ? new MemoryStream(bytes) : null);
        }
    }

    public sealed class TestScanner : IAttachmentScanner
    {
        public AttachmentScanStatus Result { get; set; } = AttachmentScanStatus.Clean;
        public Task<AttachmentScanStatus> ScanAsync(string fullPath, CancellationToken ct) => Task.FromResult(Result);
    }

    public async Task<StaffUser> AddStaffAsync(string email, bool isSuperAdmin = false, string displayName = "Mario Rossi")
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HubDbContext>();
        await db.Database.EnsureCreatedAsync(); // applies seed data (default role "Personale") as the migrations do
        var staff = StaffUser.Create(email, displayName, isSuperAdmin);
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
