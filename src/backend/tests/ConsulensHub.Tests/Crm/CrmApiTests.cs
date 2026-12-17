using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Crm;

/// <summary>Sales (base of phase 4, REQ-CRM-001…009) through the API, the website form and the Worker jobs. All data is fictitious.</summary>
public sealed class CrmApiTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private const string Site = "https://sito.esempio.it";

    private readonly HubApiFactory _factory = new(supportEnabled: false);
    public CrmApiTests() => _factory.Clock.SetUtcNow(Now);
    public void Dispose() => _factory.Dispose();

    private async Task<(HttpClient Client, Guid Id)> StaffAsync(string email, bool superAdmin = false, string name = "Mario Rossi")
    {
        var staff = await _factory.AddStaffAsync(email, superAdmin, name);
        return (await SignInAsync(staff.Id), staff.Id);
    }

    /// <summary>A fresh session: after moving the clock by days the previous one has expired, as in real life.</summary>
    private async Task<HttpClient> SignInAsync(Guid staffId)
    {
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staffId}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage Patch(string url, object body, int version)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, url) { Content = JsonContent.Create(body) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return request;
    }

    private Task<T> Db<T>(Func<Core.Persistence.HubDbContext, Task<T>> read) => _factory.WithHubAsync(read);

    private async Task<JsonElement> CreateLeadAsync(HttpClient client, string email, object? extra = null)
    {
        var body = new Dictionary<string, object?> { ["email"] = email, ["firstName"] = "Luca", ["lastName"] = "Bianchi", ["taxRegime"] = "Forfettario" };
        if (extra is not null) foreach (var p in extra.GetType().GetProperties()) body[p.Name] = p.GetValue(extra);
        return await Json(await client.PostAsJsonAsync("/api/v1/opportunities", body));
    }

    [Fact]
    public async Task New_leads_go_round_robin_to_the_available_salespeople_who_are_notified()
    {
        var (admin, adminId) = await StaffAsync("admin@consulens.test", superAdmin: true, name: "Anna Admin");
        var anna = await _factory.AddStaffAsync("anna@consulens.test", displayName: "Anna Vendite");
        var bruno = await _factory.AddStaffAsync("bruno@consulens.test", displayName: "Bruno Vendite");
        var carla = await _factory.AddStaffAsync("carla@consulens.test", displayName: "Carla Ferie");
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        await Json(await admin.PutAsJsonAsync("/api/v1/crm/sales-reps", new object[]
        {
            new { staffUserId = anna.Id, isActive = true },
            new { staffUserId = carla.Id, isActive = true, awayFrom = today.AddDays(-1), awayTo = today.AddDays(5) },
            new { staffUserId = bruno.Id, isActive = true },
        }));

        var owners = new List<Guid>();
        for (var i = 0; i < 3; i++)
            owners.Add((await CreateLeadAsync(admin, $"lead{i}@esempio.it")).GetProperty("opportunity").GetProperty("owner").GetProperty("staffUserId").GetGuid());

        Assert.Equal([anna.Id, bruno.Id, anna.Id], owners); // Carla is away
        var notified = await Db(db => db.Notifications.Where(n => n.Kind == NotificationKind.LeadAssigned).Select(n => n.RecipientStaffUserId).ToListAsync());
        Assert.Equal(2, notified.Count(id => id == anna.Id));
        Assert.DoesNotContain(adminId, notified);

        // An explicit owner is kept; a person who is not staff is refused.
        var mine = await CreateLeadAsync(admin, "mio@esempio.it", new { ownerStaffUserId = adminId });
        Assert.Equal(adminId, mine.GetProperty("opportunity").GetProperty("owner").GetProperty("staffUserId").GetGuid());
        var bad = await admin.PostAsJsonAsync("/api/v1/opportunities", new { email = "x@esempio.it", ownerStaffUserId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
    }

    [Fact]
    public async Task Configuring_salespeople_needs_a_super_administrator()
    {
        var (client, me) = await StaffAsync("operatore@consulens.test");
        var r = await client.PutAsJsonAsync("/api/v1/crm/sales-reps", new[] { new { staffUserId = me, isActive = true } });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Stages_lost_needs_a_reason_won_links_the_customer_and_the_history_is_kept()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 501, WordPressId = 9501, FirstName = "Luca", LastName = "Bianchi", Email = "luca@esempio.it" }));
        var (client, me) = await StaffAsync("vendite@consulens.test");
        var created = await CreateLeadAsync(client, "Luca@Esempio.it", new { ownerStaffUserId = (Guid?)null, note = "Chiede del forfettario" });
        var o = created.GetProperty("opportunity");
        var id = o.GetProperty("id").GetInt64();
        Assert.Equal("ToContact", o.GetProperty("stage").GetString());
        Assert.Equal(501, created.GetProperty("contact").GetProperty("customerId").GetInt32()); // same email, case ignored

        var noReason = await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "Lost" }, o.GetProperty("version").GetInt32()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);
        var stale = await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "InContact" }, 99));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        var inContact = await Json(await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "InContact" }, o.GetProperty("version").GetInt32())));
        var won = await Json(await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "Won" },
            inContact.GetProperty("opportunity").GetProperty("version").GetInt32())));
        Assert.Equal("Won", won.GetProperty("opportunity").GetProperty("stage").GetString());
        Assert.Equal(501, won.GetProperty("opportunity").GetProperty("wonCustomerId").GetInt32());
        Assert.True(won.GetProperty("opportunity").TryGetProperty("closedAt", out var closed) && closed.ValueKind != JsonValueKind.Null);

        var events = await Json(await client.GetAsync($"/api/v1/opportunities/{id}/events"));
        Assert.Equal(["Won", "StageChanged", "Created"], events.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("kind").GetString()!).ToArray());
        var notes = await Json(await client.GetAsync($"/api/v1/crm-contacts/{created.GetProperty("contact").GetProperty("id").GetInt64()}/notes"));
        Assert.Equal("Chiede del forfettario", notes[0].GetProperty("body").GetString());
        Assert.Equal(id, notes[0].GetProperty("opportunityId").GetInt64());

        // Opening an opportunity of a customer goes in the access log like the customer page.
        await Json(await client.GetAsync($"/api/v1/opportunities/{id}"));
        Assert.True(await Db(db => db.AccessLog.AnyAsync(a => a.CustomerId == 501 && a.StaffUserId == me)));
        Assert.True(await Db(db => db.AuditLog.AnyAsync(a => a.Action == "opportunity.updated")));
    }

    [Fact]
    public async Task Notes_restart_the_inactivity_clock_which_warns_at_30_days_and_closes_at_90()
    {
        var (client, me) = await StaffAsync("vendite@consulens.test");
        var stale = (await CreateLeadAsync(client, "fermo@esempio.it", new { ownerStaffUserId = me })).GetProperty("opportunity").GetProperty("id").GetInt64();
        var active = await CreateLeadAsync(client, "attivo@esempio.it", new { ownerStaffUserId = me });
        var activeId = active.GetProperty("opportunity").GetProperty("id").GetInt64();

        _factory.Clock.Advance(TimeSpan.FromDays(31));
        client = await SignInAsync(me);
        await Json(await client.PostAsJsonAsync($"/api/v1/crm-contacts/{active.GetProperty("contact").GetProperty("id").GetInt64()}/notes", new { body = "Richiamato" }));
        var (warned, closed) = await Run(s => s.ApplyInactivityAsync(default));
        Assert.Equal((1, 0), (warned, closed));
        Assert.Equal((0, 0), await Run(s => s.ApplyInactivityAsync(default))); // one warning only
        Assert.Equal(1, await Db(db => db.Notifications.CountAsync(n => n.Kind == NotificationKind.LeadInactive && n.RecipientStaffUserId == me)));

        _factory.Clock.Advance(TimeSpan.FromDays(60));
        // The stale one is closed; the other, 60 days after its note, gets its own warning.
        Assert.Equal((1, 1), await Run(s => s.ApplyInactivityAsync(default)));
        var o = await Db(db => db.Set<Opportunity>().AsNoTracking().SingleAsync(x => x.Id == stale));
        Assert.Equal((OpportunityStage.Lost, LostReason.NoAnswer), (o.Stage, o.LostReason));
        Assert.True((await Db(db => db.Set<Opportunity>().AsNoTracking().SingleAsync(x => x.Id == activeId))).IsOpen);
    }

    [Fact]
    public async Task Mentions_in_notes_notify_and_only_the_author_edits()
    {
        var (client, _) = await StaffAsync("vendite@consulens.test");
        var (other, otherId) = await StaffAsync("collega@consulens.test", name: "Paola Collega");
        var lead = await CreateLeadAsync(client, "nota@esempio.it");
        var contactId = lead.GetProperty("contact").GetProperty("id").GetInt64();
        var note = await Json(await client.PostAsJsonAsync($"/api/v1/crm-contacts/{contactId}/notes", new { body = "Guarda tu", mentions = new[] { otherId } }));
        Assert.True(await Db(db => db.Notifications.AnyAsync(n => n.RecipientStaffUserId == otherId && n.Kind == NotificationKind.Mention)));
        var edit = await other.SendAsync(Patch($"/api/v1/crm-notes/{note.GetProperty("id").GetGuid()}", new { body = "Cambiata" }, note.GetProperty("version").GetInt32()));
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
    }

    [Fact]
    public async Task Website_form_accepts_only_the_site_drops_spam_silently_and_merges_the_same_email()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var form = _factory.CreateClient();
        HttpRequestMessage Post(object body, string origin = Site)
        {
            var r = new HttpRequestMessage(HttpMethod.Post, "/api/public/v1/leads") { Content = JsonContent.Create(body) };
            r.Headers.Add("Origin", origin);
            return r;
        }
        var lead = new
        {
            formKey = "apertura-piva", email = "nuovo@esempio.it", firstName = "Sara", lastName = "Neri", taxRegime = "Forfettario",
            message = "Vorrei aprire la partita IVA", marketingConsent = true, consentText = "Accetto le comunicazioni", utmSource = "facebook",
            utmCampaign = "Primavera", fillMs = 8000,
        };

        // Five a minute per IP (SECURITY §13.3): this test sends exactly five.
        var honeypot = await form.SendAsync(Post(new { lead.email, lead.formKey, fillMs = 8000, website = "http://spam" }));
        var tooFast = await form.SendAsync(Post(new { lead.email, lead.formKey, fillMs = 500 }));
        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Accepted], new[] { honeypot.StatusCode, tooFast.StatusCode });
        Assert.Equal(0, await Db(db => db.Set<Opportunity>().CountAsync()));

        var ok = await form.SendAsync(Post(lead));
        Assert.Equal(HttpStatusCode.Accepted, ok.StatusCode);
        Assert.Equal(Site, ok.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var o = await Db(db => db.Set<Opportunity>().Include(x => x.Contact).AsNoTracking().SingleAsync());
        Assert.Equal((LeadChannel.MetaAds, "Primavera", "apertura-piva"), (o.SourceChannel, o.SourceCampaign, o.SourceForm));
        Assert.True(o.Contact!.MarketingConsent);
        Assert.Contains("apertura-piva", o.Contact.MarketingConsentSource);

        _factory.Clock.Advance(TimeSpan.FromDays(3));
        var again = await form.SendAsync(Post(lead with { message = "Ho scritto di nuovo" }));
        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
        Assert.Equal(1, await Db(db => db.Set<Opportunity>().CountAsync()));
        Assert.Equal(2, await Db(db => db.Set<CrmNote>().CountAsync(n => n.Source == CrmNoteSource.WebsiteForm)));
        var invalid = await form.SendAsync(Post(new { email = "non-una-email", formKey = "apertura-piva", fillMs = 8000 }));
        Assert.Equal(HttpStatusCode.Accepted, invalid.StatusCode); // never says what went wrong

        var outcomes = await Db(db => db.Set<CrmFormSubmission>().AsNoTracking().OrderBy(s => s.ReceivedAt).Select(s => s.Outcome).ToListAsync());
        Assert.Equal([FormOutcome.Spam, FormOutcome.Spam, FormOutcome.Created, FormOutcome.Merged, FormOutcome.Rejected], outcomes);
        Assert.DoesNotContain(await Db(db => db.Set<CrmFormSubmission>().Select(s => s.PayloadJson).ToListAsync()), p => p.Contains("http://spam"));

        _factory.Clock.Advance(TimeSpan.FromDays(91));
        Assert.Equal(5, await RunForm(s => s.PurgeAsync(default)));
    }

    [Fact]
    public async Task Website_form_refuses_other_origins_and_limits_each_ip()
    {
        var form = _factory.CreateClient();
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/public/v1/leads") { Content = JsonContent.Create(new { email = "a@esempio.it", fillMs = 8000 }) };
        r.Headers.Add("Origin", "https://altro.esempio.it");
        Assert.Equal(HttpStatusCode.Forbidden, (await form.SendAsync(r)).StatusCode);
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            var post = new HttpRequestMessage(HttpMethod.Post, "/api/public/v1/leads") { Content = JsonContent.Create(new { email = "a@esempio.it", fillMs = 100 }) };
            post.Headers.Add("Origin", Site);
            statuses.Add((await form.SendAsync(post)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    [Fact]
    public async Task Contacts_follow_the_customer_with_the_same_email_and_appear_in_search()
    {
        var (client, _) = await StaffAsync("vendite@consulens.test");
        var lead = await CreateLeadAsync(client, "futuro@esempio.it");
        Assert.Equal(JsonValueKind.Null, lead.GetProperty("contact").GetProperty("customerId").ValueKind);
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 777, WordPressId = 9777, FirstName = "Luca", LastName = "Bianchi", Email = "futuro@esempio.it" }));
        Assert.Equal(1, await Run(s => s.MatchCustomersAsync(default)));
        Assert.Equal(777, await Db(db => db.Set<CrmContact>().Select(c => c.CustomerId).SingleAsync()));

        var search = await Json(await client.GetAsync("/api/v1/search?q=futuro"));
        var group = search.GetProperty("groups").EnumerateArray().Single(g => g.GetProperty("type").GetString() == "opportunity");
        Assert.StartsWith("OP-", group.GetProperty("items")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_completed_sales_task_is_activity_on_the_opportunity()
    {
        var (client, me) = await StaffAsync("vendite@consulens.test");
        var id = (await CreateLeadAsync(client, "task@esempio.it")).GetProperty("opportunity").GetProperty("id").GetInt64();
        var task = await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Richiamare", opportunityId = id, assigneeStaffUserId = me }));
        var mixed = await client.PostAsJsonAsync("/api/v1/tasks", new { title = "No", opportunityId = id, customerId = 1, assigneeStaffUserId = me });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mixed.StatusCode);
        var listed = await Json(await client.GetAsync($"/api/v1/tasks?opportunityId={id}"));
        Assert.Single(listed.GetProperty("items").EnumerateArray());

        _factory.Clock.Advance(TimeSpan.FromDays(10));
        client = await SignInAsync(me);
        var taskId = task.GetProperty("task").GetProperty("id").GetInt64();
        await Json(await client.SendAsync(Patch($"/api/v1/tasks/{taskId}", new { status = "Done" }, task.GetProperty("task").GetProperty("version").GetInt32())));
        var o = await Db(db => db.Set<Opportunity>().AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(_factory.Clock.GetUtcNow(), o.LastActivityAt);
    }

    [Fact]
    public async Task A_won_sale_opens_the_activation_of_the_customer_once()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 601, WordPressId = 9601, FirstName = "Anna", LastName = "Verdi", Email = "anna@esempio.it" }));
        var (client, _) = await StaffAsync("vendite@consulens.test");
        var o = (await CreateLeadAsync(client, "anna@esempio.it", new { taxRegime = (string?)null })).GetProperty("opportunity");
        var id = o.GetProperty("id").GetInt64();
        // D-162: the activation goes to the board of the regime, so without one the sale is not won.
        var refused = await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "Won" }, o.GetProperty("version").GetInt32()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var withRegime = await Json(await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { taxRegime = "Semplificato" }, o.GetProperty("version").GetInt32())));
        var won = await Json(await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "Won" }, withRegime.GetProperty("opportunity").GetProperty("version").GetInt32())));
        var caseId = won.GetProperty("opportunity").GetProperty("activationCaseId").GetInt64();

        var activation = await Json(await client.GetAsync($"/api/v1/cases/{caseId}"));
        Assert.Equal("Attivazione semplificato", activation.GetProperty("case").GetProperty("typeName").GetString());
        Assert.Equal("Affidamento", activation.GetProperty("case").GetProperty("stageName").GetString());
        Assert.Equal(601, activation.GetProperty("case").GetProperty("customer").GetProperty("customerId").GetInt32());
        Assert.Equal("Opportunity", activation.GetProperty("case").GetProperty("source").GetString());

        // Reopened and won again: still the same activation.
        var reopened = await Json(await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "InContact" }, won.GetProperty("opportunity").GetProperty("version").GetInt32())));
        var again = await Json(await client.SendAsync(Patch($"/api/v1/opportunities/{id}", new { stage = "Won" }, reopened.GetProperty("opportunity").GetProperty("version").GetInt32())));
        Assert.Equal(caseId, again.GetProperty("opportunity").GetProperty("activationCaseId").GetInt64());
        Assert.Equal(1, await Db(db => db.Set<Core.Modules.Cases.Case>().CountAsync(c => c.CaseTypeId == Core.Modules.Cases.CaseType.ActivationSemplificatoId)));
    }

    [Fact]
    public async Task A_sale_won_before_the_person_is_a_customer_opens_the_activation_when_the_email_matches()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var (client, _) = await StaffAsync("vendite@consulens.test");
        var o = (await CreateLeadAsync(client, "dopo@esempio.it")).GetProperty("opportunity");
        var won = await Json(await client.SendAsync(Patch($"/api/v1/opportunities/{o.GetProperty("id").GetInt64()}", new { stage = "Won" }, o.GetProperty("version").GetInt32())));
        Assert.Equal(JsonValueKind.Null, won.GetProperty("opportunity").GetProperty("activationCaseId").ValueKind);

        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 602, WordPressId = 9602, FirstName = "Dario", LastName = "Neri", Email = "dopo@esempio.it" }));
        await Run(s => s.MatchCustomersAsync(default));
        var stored = await Db(db => db.Set<Opportunity>().AsNoTracking().SingleAsync());
        Assert.Equal(602, stored.WonCustomerId);
        Assert.NotNull(stored.ActivationCaseId);
    }

    private async Task<T> Run<T>(Func<CrmService, Task<T>> job)
    {
        using var scope = _factory.Services.CreateScope();
        return await job(scope.ServiceProvider.GetRequiredService<CrmService>());
    }

    private async Task<T> RunForm<T>(Func<LeadFormService, Task<T>> job)
    {
        using var scope = _factory.Services.CreateScope();
        return await job(scope.ServiceProvider.GetRequiredService<LeadFormService>());
    }
}
