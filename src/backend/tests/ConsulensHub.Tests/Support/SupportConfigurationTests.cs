using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Support;

/// <summary>Canned responses, support settings and SLA (REQ-SUP-003, 009, 010; D-036, D-102). All data is fictitious.</summary>
public sealed class SupportConfigurationTests : IDisposable
{
    // Wednesday 16/12/2026 10:00 in Rome (office open), Sunday 20/12/2026 (closed), Monday 21/12/2026 9:00 in Rome.
    private static readonly DateTimeOffset Open = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Sunday = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset MondayOpening = new(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
    private const string FiscalCategoryId = "0193a7c0-0000-7000-8000-000000000104";

    private readonly HubApiFactory _factory = new(supportEnabled: true);
    public void Dispose() => _factory.Dispose();

    public SupportConfigurationTests() => _factory.Clock.SetUtcNow(Open);

    private async Task<(HttpClient Client, Guid Id)> StaffAsync(string email, bool superAdmin = false)
    {
        var staff = await _factory.AddStaffAsync(email, superAdmin);
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return (client, staff.Id);
    }

    private async Task<HttpClient> VisitorAsync(string name = "Laura Bianchi", string email = "visitatore@esempio.it")
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/support/v1/widget/sessions/visitor",
            new { name, email, consent = true, consentTextVersion = "2026-12", website = "" });
        response.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await Json(response)).GetProperty("token").GetString());
        return client;
    }

    private static async Task<long> AskAsync(HttpClient visitor)
    {
        var response = await visitor.PostAsJsonAsync("/api/support/v1/widget/conversations", new { body = "Ho una domanda", clientMessageId = Guid.NewGuid().ToString() });
        response.EnsureSuccessStatusCode();
        return (await Json(response)).GetProperty("conversationId").GetInt64();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body, int? version)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (version is not null) request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        return client.SendAsync(request);
    }

    private static async Task<JsonElement?> SlaAsync(HttpClient staff, long id)
    {
        var sla = (await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}"))).GetProperty("conversation").GetProperty("sla");
        return sla.ValueKind == JsonValueKind.Null ? null : sla;
    }

    // ---------- Calendar ----------

    private static SupportCalendar Calendar(params DateOnly[] holidays) => new(TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome"),
        Enumerable.Range(1, 5).Select(d => ((DayOfWeek)d, new TimeOnly(9, 0), new TimeOnly(17, 30))), holidays);

    [Fact]
    public void Working_time_counts_only_office_hours_of_working_days()
    {
        var friday1700 = new DateTimeOffset(2026, 12, 18, 16, 0, 0, TimeSpan.Zero);
        var monday0930 = new DateTimeOffset(2026, 12, 21, 8, 30, 0, TimeSpan.Zero);
        Assert.Equal(60, Calendar().WorkingMinutes(friday1700, monday0930));
        Assert.Equal(30, Calendar(new DateOnly(2026, 12, 21)).WorkingMinutes(friday1700, monday0930)); // Monday is a holiday
        Assert.Equal(0, Calendar().WorkingMinutes(Sunday, Sunday.AddHours(5)));
        Assert.Equal(510, Calendar().MinutesPerWorkingDay);
        Assert.Equal("lunedì–venerdì, 9:00–17:30", Calendar().Describe());
        Assert.True(Calendar().IsOpen(Open));
        Assert.False(Calendar(new DateOnly(2026, 12, 16)).IsOpen(Open));
    }

    // ---------- Canned responses ----------

    [Fact]
    public async Task Canned_responses_are_written_by_operators_and_fill_the_variables_they_can()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var id = await AskAsync(await VisitorAsync());

        var unknown = await staff.PostAsJsonAsync("/api/v1/support/canned-responses", new { title = "Saluto", body = "Ciao {nomee}" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Contains("{nomee}", await unknown.Content.ReadAsStringAsync());

        var created = await Json(await staff.PostAsJsonAsync("/api/v1/support/canned-responses",
            new { title = "Saluto", body = "Ciao {nome} {cognome}, ti segue {commercialista}. Piano: {abbonamento}." }));
        var cannedId = created.GetProperty("id").GetString();
        Assert.Equal("Mario Rossi", created.GetProperty("updatedByName").GetString());

        var rendered = await Json(await staff.PostAsync($"/api/v1/support/canned-responses/{cannedId}/render?conversationId={id}", null));
        Assert.Equal("Ciao Laura Bianchi, ti segue {commercialista}. Piano: {abbonamento}.", rendered.GetProperty("body").GetString());
        Assert.Equal(["commercialista", "abbonamento"], rendered.GetProperty("missing").EnumerateArray().Select(m => m.GetString()));

        Assert.Equal(HttpStatusCode.PreconditionRequired,
            (await Send(staff, HttpMethod.Patch, $"/api/v1/support/canned-responses/{cannedId}", new { title = "Benvenuto" }, null)).StatusCode);
        var updated = await Send(staff, HttpMethod.Patch, $"/api/v1/support/canned-responses/{cannedId}", new { title = "Benvenuto" }, 1);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed,
            (await Send(staff, HttpMethod.Delete, $"/api/v1/support/canned-responses/{cannedId}", null, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(staff, HttpMethod.Delete, $"/api/v1/support/canned-responses/{cannedId}", null, 2)).StatusCode);
        Assert.Empty((await Json(await staff.GetAsync("/api/v1/support/canned-responses"))).EnumerateArray());

        var actions = await _factory.WithHubAsync(db => db.AuditLog.Where(a => a.EntityType == "CannedResponse").Select(a => a.Action).ToListAsync());
        Assert.Equal(["support.canned_created", "support.canned_deleted", "support.canned_updated"], actions.Order());
    }

    [Fact]
    public async Task For_a_linked_customer_the_names_come_from_the_platform()
    {
        await _factory.SeedPlatformAsync(p =>
        {
            p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9001, FirstName = "Giulia", LastName = "De Santis", Email = "giulia@esempio.it" });
            p.Add(new PlatformAdvisor { AdvisorId = 7, FirstName = "Marco", LastName = "Conti", Email = "marco@esempio.it" });
            p.Add(new PlatformCustomerAdvisor { CustomerId = 101, AdvisorId = 7, AssignedAt = new DateTime(2026, 1, 15) });
        });
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var id = await AskAsync(await VisitorAsync("giulia", "giulia@esempio.it"));
        var cannedId = (await Json(await staff.PostAsJsonAsync("/api/v1/support/canned-responses",
            new { title = "Saluto", body = "Gentile {nome} {cognome}, il tuo commercialista è {commercialista}." }))).GetProperty("id").GetString();

        var rendered = await Json(await staff.PostAsync($"/api/v1/support/canned-responses/{cannedId}/render?conversationId={id}", null));
        Assert.Equal("Gentile Giulia De Santis, il tuo commercialista è Marco Conti.", rendered.GetProperty("body").GetString());
        Assert.Empty(rendered.GetProperty("missing").EnumerateArray());
    }

    // ---------- Links ----------

    [Fact]
    public async Task Delegations_of_the_linked_customer_are_linked_and_unlinked_with_history_audit_and_access_log()
    {
        await _factory.SeedPlatformAsync(p =>
        {
            p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9001, FirstName = "Giulia", LastName = "De Santis", Email = "giulia@esempio.it" });
            p.Add(new PlatformDelegation { CustomerId = 101, DelegationId = 1, DelegationType = "Cassetto fiscale", Status = "A", StatusDescription = "Attiva",
                StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2029, 12, 31), IsActive = true });
            p.Add(new PlatformDelegation { CustomerId = 102, DelegationId = 2, Status = "Attiva", StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2029, 12, 31), IsActive = true });
        });
        var (staff, staffId) = await StaffAsync("operatore@consulens.test");
        var id = await AskAsync(await VisitorAsync("Giulia", "giulia@esempio.it"));
        var url = $"/api/v1/support/conversations/{id}";

        var options = await Json(await staff.GetAsync($"{url}/link-options?type=delegation"));
        var option = Assert.Single(options.EnumerateArray());
        Assert.Equal("Delega Cassetto fiscale · Attiva · 01/01/2026–31/12/2029", option.GetProperty("label").GetString());
        Assert.False(option.GetProperty("linked").GetBoolean());
        Assert.Equal(1, await _factory.WithHubAsync(db => db.AccessLog.CountAsync(a => a.CustomerId == 101 && a.Section == "Delegations" && a.StaffUserId == staffId)));

        var added = await staff.PostAsJsonAsync($"{url}/links", new { targetType = "Delegation", targetId = "1" });
        added.EnsureSuccessStatusCode();
        var linkId = (await Json(added)).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.Conflict, (await staff.PostAsJsonAsync($"{url}/links", new { targetType = "Delegation", targetId = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await staff.PostAsJsonAsync($"{url}/links", new { targetType = "Delegation", targetId = "2" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await staff.PostAsJsonAsync($"{url}/links", new { targetType = "Subscription", targetId = "5" })).StatusCode);

        var detail = await Json(await staff.GetAsync(url));
        var link = Assert.Single(detail.GetProperty("links").EnumerateArray());
        Assert.Equal("Mario Rossi", link.GetProperty("createdBy").GetString());
        Assert.Contains(detail.GetProperty("events").EnumerateArray(), e => e.GetProperty("kind").GetString() == "LinkAdded");
        Assert.True((await Json(await staff.GetAsync($"{url}/link-options"))).EnumerateArray().Single().GetProperty("linked").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await staff.DeleteAsync($"{url}/links/{linkId}")).StatusCode);
        detail = await Json(await staff.GetAsync(url));
        Assert.Empty(detail.GetProperty("links").EnumerateArray());
        Assert.Contains(detail.GetProperty("events").EnumerateArray(), e => e.GetProperty("kind").GetString() == "LinkRemoved");
        var actions = await _factory.WithHubAsync(db => db.AuditLog.Where(a => a.Action.StartsWith("support.link")).Select(a => a.Action).ToListAsync());
        Assert.Equal(["support.link_added", "support.link_removed"], actions.Order());

        // A visitor not recognised as a customer has nothing to link.
        var other = await AskAsync(await VisitorAsync("Paolo", "paolo@esempio.it"));
        Assert.Empty((await Json(await staff.GetAsync($"/api/v1/support/conversations/{other}/link-options"))).EnumerateArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await staff.PostAsJsonAsync($"/api/v1/support/conversations/{other}/links", new { targetType = "Delegation", targetId = "1" })).StatusCode);
    }

    // ---------- Settings ----------

    [Fact]
    public async Task Only_a_super_administrator_changes_hours_holidays_closing_and_targets()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true);
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());

        var current = await Json(await staff.GetAsync("/api/v1/support/settings"));
        Assert.Equal(7, current.GetProperty("autoCloseDays").GetInt32());
        Assert.Equal(5, current.GetProperty("sla").GetProperty("chatFirstResponseMinutes").GetInt32());
        Assert.Equal("lunedì–venerdì, 9:00–17:30", current.GetProperty("hoursDescription").GetString());
        var revision = current.GetProperty("revision").GetInt32();

        var change = new
        {
            autoCloseDays = 10,
            sla = new { chatFirstResponseMinutes = 3, ticketFirstResponseHours = 6, fiscalResponseDays = 3 },
            hours = Enumerable.Range(1, 5).Select(d => new { dayOfWeek = ((DayOfWeek)d).ToString(), opensAt = "08:30", closesAt = "18:00" }),
            holidays = new[] { new { date = "2026-12-25", name = "Natale" } },
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(staff, HttpMethod.Put, "/api/v1/support/settings", change, revision)).StatusCode);
        var bad = new { change.autoCloseDays, change.sla, hours = new[] { new { dayOfWeek = "Monday", opensAt = "18:00", closesAt = "09:00" } }, change.holidays };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(admin, HttpMethod.Put, "/api/v1/support/settings", bad, revision)).StatusCode);

        var saved = await Send(admin, HttpMethod.Put, "/api/v1/support/settings", change, revision);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var after = await Json(saved);
        Assert.Equal(revision + 1, after.GetProperty("revision").GetInt32());
        Assert.Equal("lunedì–venerdì, 8:30–18:00", after.GetProperty("hoursDescription").GetString());
        Assert.Equal("Natale", after.GetProperty("holidays")[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Send(admin, HttpMethod.Put, "/api/v1/support/settings", change, revision)).StatusCode);

        // The new values are used at once: the closed message and the automatic closing.
        _factory.Clock.SetUtcNow(Sunday);
        var status = await Json(await (await VisitorAsync()).GetAsync("/api/support/v1/widget/status"));
        Assert.Contains("8:30–18:00", status.GetProperty("closedMessage").GetString());
        Assert.Equal("lunedì–venerdì, 8:30–18:00", status.GetProperty("hoursDescription").GetString());
        var id = await AskAsync(await VisitorAsync());
        (staff, _) = await StaffAsync("lettore@consulens.test"); // signed in now: the session does not last days
        var version = (await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}"))).GetProperty("conversation").GetProperty("version").GetInt32();
        var resolved = await Send(staff, HttpMethod.Patch, $"/api/v1/support/conversations/{id}", new { status = "resolved" }, version);
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        var detail = await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}"));
        Assert.Equal(Sunday.AddDays(10), detail.GetProperty("autoCloseAt").GetDateTimeOffset());

        Assert.True(await _factory.WithHubAsync(db => db.AuditLog.AnyAsync(a => a.Action == "support.settings_updated")));
    }

    [Fact]
    public async Task Categories_and_tags_are_configured_with_audit()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());

        var created = await Json(await staff.PostAsJsonAsync("/api/v1/support/categories", new { name = "Rimborsi", routeToCustomerMicroTeam = false }));
        Assert.Equal(6, created.GetProperty("sortOrder").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await staff.PostAsJsonAsync("/api/v1/support/categories", new { name = "Rimborsi" })).StatusCode);
        var renamed = await Send(staff, HttpMethod.Patch, $"/api/v1/support/categories/{created.GetProperty("id").GetString()}",
            new { name = "Rimborsi e resi", isActive = false }, 1);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.False((await Json(renamed)).GetProperty("isActive").GetBoolean());

        var tag = await Json(await staff.PostAsJsonAsync("/api/v1/support/tags", new { name = "urgente" }));
        var off = await Send(staff, HttpMethod.Patch, $"/api/v1/support/tags/{tag.GetProperty("id").GetString()}", new { isActive = false }, null);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Empty((await Json(await staff.GetAsync("/api/v1/support/tags"))).EnumerateArray());
        Assert.Single((await Json(await staff.GetAsync("/api/v1/support/tags?includeInactive=true"))).EnumerateArray());
        Assert.Equal(2, await _factory.WithHubAsync(db => db.AuditLog.CountAsync(a => a.Action == "support.category_created" || a.Action == "support.category_updated")));
    }

    // ---------- SLA ----------

    [Fact]
    public async Task Chat_first_response_is_measured_against_five_minutes()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var id = await AskAsync(await VisitorAsync());

        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var sla = (await SlaAsync(staff, id))!.Value;
        Assert.Equal("Chat", sla.GetProperty("kind").GetString());
        Assert.Equal(5, sla.GetProperty("targetMinutes").GetInt32());
        Assert.Equal("Ok", sla.GetProperty("state").GetString());
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("Warning", (await SlaAsync(staff, id))!.Value.GetProperty("state").GetString());
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var queue = (await Json(await staff.GetAsync("/api/v1/support/conversations?view=queue"))).GetProperty("items")[0];
        Assert.Equal("Breached", queue.GetProperty("sla").GetProperty("state").GetString());

        (await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages", new { kind = "reply", body = "Eccomi" })).EnsureSuccessStatusCode();
        Assert.Null(await SlaAsync(staff, id)); // answered, and now waiting for the customer
    }

    [Fact]
    public async Task A_ticket_outside_office_hours_alerts_the_support_team_once()
    {
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true);
        var member = await _factory.AddStaffAsync("supporto@consulens.test");
        var team = await Json(await admin.PostAsJsonAsync("/api/v1/teams", new { name = "Marketing e Supporto", kind = "MarketingSupport" }));
        (await Send(admin, HttpMethod.Put, $"/api/v1/teams/{team.GetProperty("id").GetString()}/members",
            new { staffUserIds = new[] { member.Id } }, team.GetProperty("version").GetInt32())).EnsureSuccessStatusCode();

        _factory.Clock.SetUtcNow(Sunday);
        var id = await AskAsync(await VisitorAsync());
        var (staff, _) = await StaffAsync("operatore@consulens.test"); // signed in now: the session does not last days
        var sla = (await SlaAsync(staff, id))!.Value;
        Assert.Equal("Ticket", sla.GetProperty("kind").GetString());
        Assert.Equal(0, sla.GetProperty("elapsedMinutes").GetInt32()); // Sunday does not count

        _factory.Clock.SetUtcNow(MondayOpening.AddHours(4));
        (staff, _) = await StaffAsync("lettore@consulens.test");
        Assert.Equal("Breached", (await SlaAsync(staff, id))!.Value.GetProperty("state").GetString());
        Assert.Equal(1, await AlertAsync());
        Assert.Equal(0, await AlertAsync());
        var notification = await _factory.WithHubAsync(db => db.Notifications.SingleAsync(n => n.Kind == NotificationKind.SupportSlaBreached));
        Assert.Equal(member.Id, notification.RecipientStaffUserId);
        Assert.Equal($"/assistenza/{id}", notification.LinkUrl);
    }

    [Fact]
    public async Task A_fiscal_question_has_two_working_days()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var id = await AskAsync(await VisitorAsync());
        var version = (await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}"))).GetProperty("conversation").GetProperty("version").GetInt32();
        (await Send(staff, HttpMethod.Patch, $"/api/v1/support/conversations/{id}",
            new { classification = new { categoryId = FiscalCategoryId } }, version)).EnsureSuccessStatusCode();

        var sla = (await SlaAsync(staff, id))!.Value;
        Assert.Equal("Fiscal", sla.GetProperty("kind").GetString());
        Assert.Equal(1020, sla.GetProperty("targetMinutes").GetInt32());
    }

    // ---------- Statistics ----------

    [Fact]
    public async Task Statistics_count_volumes_working_times_sla_and_ratings()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var fast = await VisitorAsync("Laura Bianchi", "laura@esempio.it");
        var fastId = await AskAsync(fast);
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        (await staff.PostAsJsonAsync($"/api/v1/support/conversations/{fastId}/messages", new { kind = "reply", body = "Eccomi" })).EnsureSuccessStatusCode();
        var slowId = await AskAsync(await VisitorAsync("Paolo Neri", "paolo@esempio.it"));
        _factory.Clock.Advance(TimeSpan.FromMinutes(10));
        (await staff.PostAsJsonAsync($"/api/v1/support/conversations/{slowId}/messages", new { kind = "reply", body = "Scusa l'attesa" })).EnsureSuccessStatusCode();
        await AskAsync(await VisitorAsync("Sara Gallo", "sara@esempio.it")); // still waiting

        var version = (await Json(await staff.GetAsync($"/api/v1/support/conversations/{fastId}"))).GetProperty("conversation").GetProperty("version").GetInt32();
        (await Send(staff, HttpMethod.Patch, $"/api/v1/support/conversations/{fastId}", new { status = "resolved" }, version)).EnsureSuccessStatusCode();
        (await fast.PostAsJsonAsync($"/api/support/v1/widget/conversations/{fastId}/rating", new { score = 4 })).EnsureSuccessStatusCode();

        var stats = await Json(await staff.GetAsync("/api/v1/support/stats?from=2026-12-16&to=2026-12-16"));
        Assert.Equal(3, stats.GetProperty("conversations").GetInt32());
        Assert.Equal(1, stats.GetProperty("resolved").GetInt32());
        Assert.Equal(3, stats.GetProperty("perDay")[0].GetProperty("count").GetInt32());
        Assert.Equal(3, stats.GetProperty("byChannel").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "WebsiteChat").GetProperty("count").GetInt32());
        var first = stats.GetProperty("firstResponse");
        Assert.Equal(2, first.GetProperty("count").GetInt32());
        Assert.Equal(6, first.GetProperty("medianMinutes").GetInt32()); // 2 and 10 minutes
        var sla = stats.GetProperty("sla");
        Assert.Equal(2, sla.GetProperty("measured").GetInt32());
        Assert.Equal(1, sla.GetProperty("met").GetInt32());
        Assert.Equal(4.0, stats.GetProperty("ratings").GetProperty("average").GetDouble());
        Assert.Equal([0, 0, 0, 1, 0], stats.GetProperty("ratings").GetProperty("distribution").EnumerateArray().Select(x => x.GetInt32()));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await staff.GetAsync("/api/v1/support/stats?from=2026-12-16&to=2026-12-01")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await staff.GetAsync("/api/v1/support/stats?from=2024-01-01&to=2026-12-16")).StatusCode);
    }

    private async Task<int> AlertAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SupportService>().AlertSlaBreachesAsync(CancellationToken.None);
    }
}
