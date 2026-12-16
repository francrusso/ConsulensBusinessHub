using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Modules.Calendly;
using ConsulensHub.Core.Modules.Commerce;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Email;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Automations;

/// <summary>ActiveCampaign queue and webhook, Calendly webhook, renewal fields (REQ-AUT-006…008, 014). All data is fictitious.</summary>
public sealed class IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);
    public IntegrationTests() => _factory.Clock.SetUtcNow(Now);
    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> StaffAsync()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var staff = await _factory.AddStaffAsync("anna@consulens.test", isSuperAdmin: true, displayName: "Anna Admin");
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return client;
    }

    private async Task<T> With<TService, T>(Func<TService, Task<T>> work) where TService : notnull
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private Task<AcSendResult> SendAsync() => With<AcCommandSender, AcSendResult>(s => s.SendDueAsync(CancellationToken.None));

    /// <summary>Commands put in the queue as a block of an automation would: the contact first, then the action.</summary>
    private async Task QueueAsync(params (string Email, string Tag, bool Marketing)[] items)
    {
        using var scope = _factory.Services.CreateScope();
        var outbox = scope.ServiceProvider.GetRequiredService<AcOutbox>();
        foreach (var (email, tag, marketing) in items)
        {
            outbox.Upsert(email, null, null, null, marketing, null);
            outbox.Add(email, AcCommandKind.AddTag, tag, null, marketing, null);
        }
        await scope.ServiceProvider.GetRequiredService<ConsulensHub.Core.Persistence.HubDbContext>().SaveChangesAsync();
    }

    [Fact]
    public async Task Leads_reach_ActiveCampaign_and_marketing_needs_the_consent_when_sending()
    {
        var client = await StaffAsync();
        (await client.PostAsJsonAsync("/api/v1/opportunities", new { email = "sara@esempio.it", firstName = "Sara", lastName = "Neri" })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/v1/opportunities",
            new { email = "luca@esempio.it", firstName = "Luca", marketingConsent = true, consentSource = "Telefonata" })).EnsureSuccessStatusCode();

        var first = await SendAsync();
        Assert.Equal(2, first.Sent);
        Assert.Equal(["sync sara@esempio.it Sara", "sync luca@esempio.it Luca"], _factory.ActiveCampaign.Calls);

        // Marketing tag: Sara has no consent and is never sent; Luca has it. The contact goes first, unchanged data is not sent again.
        await QueueAsync(("sara@esempio.it", "7", true), ("luca@esempio.it", "7", true));
        _factory.ActiveCampaign.Calls.Clear();
        await SendAsync();
        Assert.Equal(["sync sara@esempio.it ", "sync luca@esempio.it ", "tag+ 1001 7"], _factory.ActiveCampaign.Calls);
        var skipped = await _factory.WithHubAsync(db => db.Set<AcCommand>().SingleAsync(c => c.Email == "sara@esempio.it" && c.Kind == AcCommandKind.AddTag));
        Assert.True(skipped.GaveUp);
        Assert.Contains("consenso", skipped.Error);
    }

    [Fact]
    public async Task A_failed_call_is_retried_later_and_holds_back_the_next_commands_of_the_same_email()
    {
        await StaffAsync();
        await QueueAsync(("giulia@esempio.it", "9", false));
        _factory.ActiveCampaign.FailWith = new HttpRequestException("503");
        var r = await SendAsync();
        Assert.Equal((0, 1), (r.Sent, r.Retrying));
        var waiting = await _factory.WithHubAsync(db => db.Set<AcCommand>().OrderBy(c => c.Id).ToListAsync());
        Assert.Equal((1, Now.AddSeconds(30)), (waiting[0].Attempts, waiting[0].NextAttemptAt));
        Assert.Equal(0, waiting[1].Attempts);

        _factory.ActiveCampaign.FailWith = null;
        Assert.Equal(0, (await SendAsync()).Sent); // not yet time
        _factory.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(2, (await SendAsync()).Sent);
        Assert.Equal(["sync giulia@esempio.it ", "tag+ 1000 9"], _factory.ActiveCampaign.Calls);
    }

    [Fact]
    public async Task ActiveCampaign_webhook_withdraws_the_consent_once_and_refuses_a_wrong_secret()
    {
        var client = await StaffAsync();
        (await client.PostAsJsonAsync("/api/v1/opportunities",
            new { email = "luca@esempio.it", marketingConsent = true, consentSource = "Telefonata" })).EnsureSuccessStatusCode();
        var hook = _factory.CreateClient();
        FormUrlEncodedContent Form(string type, string email, string? bounce = null) => new(new Dictionary<string, string>
        {
            ["type"] = type, ["contact[email]"] = email, ["bounce[type]"] = bounce ?? "",
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await hook.PostAsync("/api/public/v1/activecampaign/webhook/sbagliato", Form("unsubscribe", "luca@esempio.it"))).StatusCode);
        Assert.True(await _factory.WithHubAsync(db => db.Set<CrmContact>().Select(c => c.MarketingConsent).SingleAsync()));

        for (var i = 0; i < 2; i++)
            (await hook.PostAsync("/api/public/v1/activecampaign/webhook/segreto-ac-di-prova", Form("unsubscribe", "Luca@Esempio.it"))).EnsureSuccessStatusCode();
        var contact = await _factory.WithHubAsync(db => db.Set<CrmContact>().SingleAsync());
        Assert.False(contact.MarketingConsent);
        Assert.NotNull(contact.UnsubscribedAt);
        var suppression = await _factory.WithHubAsync(db => db.Set<EmailSuppression>().SingleAsync());
        Assert.Equal((SuppressionReason.Unsubscribed, SuppressionScope.Marketing), (suppression.Reason, suppression.Scope));

        // A soft bounce changes nothing, a hard one excludes the address from every bulk email.
        (await hook.PostAsync("/api/public/v1/activecampaign/webhook/segreto-ac-di-prova", Form("bounce", "luca@esempio.it", "soft"))).EnsureSuccessStatusCode();
        Assert.Equal(SuppressionScope.Marketing, await _factory.WithHubAsync(db => db.Set<EmailSuppression>().Select(s => s.Scope).SingleAsync()));
        (await hook.PostAsync("/api/public/v1/activecampaign/webhook/segreto-ac-di-prova", Form("bounce", "luca@esempio.it", "hard"))).EnsureSuccessStatusCode();
        Assert.Equal(SuppressionScope.All, await _factory.WithHubAsync(db => db.Set<EmailSuppression>().Select(s => s.Scope).SingleAsync()));
    }

    private static HttpRequestMessage Calendly(object body, DateTimeOffset at, string key = "chiave-calendly-di-prova")
    {
        var json = JsonSerializer.Serialize(body);
        var t = at.ToUnixTimeSeconds().ToString();
        var sig = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes($"{t}.{json}")));
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/public/v1/calendly/webhook") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        r.Headers.Add("Calendly-Webhook-Signature", $"t={t},v1={sig}");
        return r;
    }

    private static object Invitee(string evt, string invitee, bool rescheduled = false) => new
    {
        @event = evt,
        payload = new
        {
            uri = invitee, email = "giulia@esempio.it", name = "Giulia Verdi", status = evt == "invitee.canceled" ? "canceled" : "active", rescheduled,
            scheduled_event = new { name = "Call deleghe", event_type = "https://api.calendly.com/event_types/deleghe", start_time = "2026-12-18T10:00:00Z", end_time = "2026-12-18T10:30:00Z" },
            questions_and_answers = new[] { new { question = "Codice fiscale", answer = "non va salvato" } },
        },
    };

    [Fact]
    public async Task Calendly_bookings_raise_each_change_once_with_a_valid_signature()
    {
        var client = await StaffAsync();
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, FirstName = "Giulia", LastName = "Verdi", Email = "giulia@esempio.it" }));
        var hook = _factory.CreateClient();
        const string first = "https://api.calendly.com/scheduled_events/a/invitees/1";

        Assert.Equal(HttpStatusCode.Unauthorized, (await hook.SendAsync(Calendly(Invitee("invitee.created", first), Now, key: "altra"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await hook.SendAsync(Calendly(Invitee("invitee.created", first), Now.AddMinutes(-6)))).StatusCode);

        for (var i = 0; i < 2; i++) (await hook.SendAsync(Calendly(Invitee("invitee.created", first), Now))).EnsureSuccessStatusCode();
        var booked = await _factory.WithHubAsync(db => db.Set<AutomationEvent>().SingleAsync());
        Assert.Equal((AutomationEventKinds.CallBooked, 101), (booked.Kind, booked.CustomerId));
        Assert.Equal("https://api.calendly.com/event_types/deleghe", booked.Values()["eventTypeUri"].GetString());

        // Not held: once. Rescheduled: the old one is canceled without an event, the new one is booked.
        var noShow = new { @event = "invitee_no_show.created", payload = new { uri = "https://api.calendly.com/invitee_no_shows/x", invitee = first } };
        for (var i = 0; i < 2; i++) (await hook.SendAsync(Calendly(noShow, Now))).EnsureSuccessStatusCode();
        (await hook.SendAsync(Calendly(Invitee("invitee.canceled", first, rescheduled: true), Now))).EnsureSuccessStatusCode();
        (await hook.SendAsync(Calendly(Invitee("invitee.created", "https://api.calendly.com/scheduled_events/b/invitees/2"), Now))).EnsureSuccessStatusCode();
        var kinds = await _factory.WithHubAsync(db => db.Set<AutomationEvent>().OrderBy(e => e.Id).Select(e => e.Kind).ToListAsync());
        Assert.Equal([AutomationEventKinds.CallBooked, AutomationEventKinds.CallNoShow, AutomationEventKinds.CallBooked], kinds);

        var list = await (await client.GetAsync("/api/v1/calendly-bookings?customerId=101")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal(["Canceled", "Scheduled"], list.EnumerateArray().Select(b => b.GetProperty("state").GetString()!).Order().ToArray());
    }

    [Fact]
    public async Task Renewal_fields_follow_the_subscription_and_the_catalog_is_replaced()
    {
        await StaffAsync();
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9101, Email = "giulia@esempio.it" }));
        WooSubscriptionData Sub(string status, DateTimeOffset modified, DateTimeOffset next) =>
            new(80, 9101, "giulia@esempio.it", status, null, "Forfettario", 55, "year", 1, 390, "Carta", Now.AddMonths(-11), next, null, null, null, modified);
        _factory.Commerce.Subscriptions.Add(Sub("active", Now.AddDays(-20), new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero)));
        await With<CommerceSyncService, CommerceSyncResult>(s => s.SyncAsync(CancellationToken.None));
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<AcCommand>().CountAsync())); // history: nothing

        _factory.Commerce.Subscriptions.Add(Sub("active", Now.AddMinutes(-1), new DateTimeOffset(2028, 1, 10, 9, 0, 0, TimeSpan.Zero)));
        await With<CommerceSyncService, CommerceSyncResult>(s => s.SyncAsync(CancellationToken.None));
        await SendAsync();
        Assert.Equal(["sync giulia@esempio.it ", "field giulia@esempio.it 41=2028-01-10", "field giulia@esempio.it 42=active"], _factory.ActiveCampaign.Calls);

        _factory.ActiveCampaign.Lists["tags"] = [new AcNamedItem("7", "Lead caldo"), new AcNamedItem("8", "Cliente")];
        _factory.Calendly.EventTypes.Add(new CalendlyEventType("https://api.calendly.com/event_types/deleghe", "Call deleghe"));
        await With<ExternalCatalogSource, int>(async c => { await c.RefreshAsync(CancellationToken.None); return 0; });
        _factory.ActiveCampaign.Lists["tags"] = [new AcNamedItem("7", "Lead caldissimo")];
        await With<ExternalCatalogSource, int>(async c => { await c.RefreshAsync(CancellationToken.None); return 0; });
        var items = await _factory.WithHubAsync(db => db.Set<ExternalCatalogItem>().OrderBy(x => x.Kind).ThenBy(x => x.ExternalId).Select(x => x.Kind + ":" + x.Name).ToListAsync());
        Assert.Equal(["AcTag:Lead caldissimo", "CalendlyEventType:Call deleghe"], items);
    }
}
