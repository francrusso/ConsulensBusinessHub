using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Email;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Email;

/// <summary>Email (base of phase 6, REQ-EML-001…004): Gmail 1:1 and bulk email with Brevo. All data is fictitious.</summary>
public sealed class EmailApiTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);
    public EmailApiTests() => _factory.Clock.SetUtcNow(Now);
    public void Dispose() => _factory.Dispose();

    private async Task<(HttpClient Client, Guid Id)> StaffAsync(string email, bool superAdmin = false, string name = "Mario Rossi")
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var staff = await _factory.AddStaffAsync(email, superAdmin, name);
        var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return (client, staff.Id);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage With(HttpMethod method, string url, object body, int version)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return request;
    }

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    private static async Task<JsonElement> LeadAsync(HttpClient client, string email, bool consent, string name = "Luca") =>
        await Json(await client.PostAsJsonAsync("/api/v1/opportunities",
            new { email, firstName = name, lastName = "Bianchi", taxRegime = "Forfettario", marketingConsent = consent }));

    [Fact]
    public async Task A_person_connects_Gmail_sends_from_the_customer_page_and_sees_the_reply()
    {
        var (client, me) = await StaffAsync("mario@consulens.test");
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9101, FirstName = "Giulia", LastName = "Verdi", Email = "giulia@esempio.it" }));

        var notConnected = await client.PostAsJsonAsync("/api/v1/direct-emails", new { customerId = 101, to = "giulia@esempio.it", subject = "Documenti", body = "Ciao" });
        Assert.Equal(HttpStatusCode.Conflict, notConnected.StatusCode);

        // Another account is refused and its token revoked at once.
        var url = (await Json(await client.PostAsync("/api/v1/me/gmail/connect", null))).GetProperty("url").GetString()!;
        Assert.Contains("gmail.readonly", Uri.UnescapeDataString(url));
        var state = Uri.UnescapeDataString(url.Split("state=")[1]);
        _factory.Gmail.AccountEmail = "privato@gmail.test";
        var wrong = await client.GetAsync($"/api/v1/me/gmail/callback?state={Uri.EscapeDataString(state)}&code=abc");
        Assert.Equal("/email?gmail=errore", wrong.Headers.Location?.ToString());
        Assert.Contains("refresh-abc", _factory.Gmail.Revoked);

        _factory.Gmail.AccountEmail = "mario@consulens.test";
        var ok = await client.GetAsync($"/api/v1/me/gmail/callback?state={Uri.EscapeDataString(state)}&code=def");
        Assert.Equal("/email?gmail=collegato", ok.Headers.Location?.ToString());
        Assert.True((await Json(await client.GetAsync("/api/v1/me/gmail"))).GetProperty("connected").GetBoolean());

        var sent = await Json(await client.PostAsJsonAsync("/api/v1/direct-emails",
            new { customerId = 101, to = "Giulia@Esempio.it", subject = "Documenti per la dichiarazione", body = "Ciao Giulia,\nmi mandi la CU?" }));
        Assert.Equal("Sent", sent.GetProperty("status").GetString());
        Assert.Contains("mi mandi la CU?", Encoding.UTF8.GetString(_factory.Gmail.Sent.Single()));

        // The reply arrives in the same thread: the Worker reads only that thread.
        _factory.Gmail.Archive.Single(t => t.ThreadId == "thr1").Messages.Add(("r1", Encoding.UTF8.GetBytes(
            "From: Giulia Verdi <giulia@esempio.it>\r\nTo: mario@consulens.test\r\nSubject: Re: Documenti per la dichiarazione\r\nDate: Wed, 16 Dec 2026 11:00:00 +0100\r\n\r\nEccola in allegato.\r\n")));
        Assert.Equal(1, await InScopeAsync(sp => sp.GetRequiredService<DirectEmailService>().CollectRepliesAsync(60, CancellationToken.None)));
        Assert.Equal(0, await InScopeAsync(sp => sp.GetRequiredService<DirectEmailService>().CollectRepliesAsync(60, CancellationToken.None)));
        var list = await Json(await client.GetAsync("/api/v1/direct-emails?customerId=101"));
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal(("In", "Eccola in allegato."), (list[0].GetProperty("direction").GetString(), list[0].GetProperty("bodyText").GetString()!.Trim()));

        // The person is deactivated: the consent is revoked by the Worker.
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true, name: "Anna Admin");
        var staff = await Json(await admin.GetAsync($"/api/v1/staff/{me}"));
        await Json(await admin.SendAsync(With(HttpMethod.Patch, $"/api/v1/staff/{me}", new { isActive = false }, staff.GetProperty("version").GetInt32())));
        Assert.Equal(1, await InScopeAsync(sp => sp.GetRequiredService<DirectEmailService>().RevokeRequestedAsync(CancellationToken.None)));
        Assert.Contains("refresh-def", _factory.Gmail.Revoked);
    }

    [Fact]
    public async Task An_offer_goes_only_to_consenting_leads_after_a_test_and_the_exact_count()
    {
        var (admin, _) = await StaffAsync("anna@consulens.test", superAdmin: true, name: "Anna Admin");
        await LeadAsync(admin, "si1@esempio.it", consent: true, name: "Paola");
        await LeadAsync(admin, "si2@esempio.it", consent: true);
        await LeadAsync(admin, "si3@esempio.it", consent: true);
        await LeadAsync(admin, "no@esempio.it", consent: false);
        await Json(await admin.PostAsJsonAsync("/api/v1/email-suppressions", new { email = "si3@esempio.it", scope = "All" }));

        var campaign = await Json(await admin.PostAsJsonAsync("/api/v1/campaigns", new
        {
            name = "Forfettario 2027", kind = "Marketing", audience = "Leads", subject = "Ciao {{nome}}", body = "Ciao {{nome}},\n\n**Novità**: https://consulens.test/offerta",
            fromName = "Consulens", fromEmail = "news@consulens.test",
        }));
        var id = campaign.GetProperty("id").GetInt64();
        var preview = await Json(await admin.PostAsync($"/api/v1/campaigns/{id}/preview-recipients", null));
        Assert.Equal((2, 2), (preview.GetProperty("count").GetInt32(), preview.GetProperty("skipped").GetInt32()));

        // No send before a test; the test only to internal addresses.
        var version = campaign.GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.SendAsync(With(HttpMethod.Post, $"/api/v1/campaigns/{id}/send", new { confirmRecipientCount = 2 }, version))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.SendAsync(With(HttpMethod.Post, $"/api/v1/campaigns/{id}/test", new { to = new[] { "fuori@gmail.test" } }, version))).StatusCode);
        var tested = await Json(await admin.SendAsync(With(HttpMethod.Post, $"/api/v1/campaigns/{id}/test", new { to = new[] { "anna@consulens.test" } }, version)));
        Assert.Equal("Tested", tested.GetProperty("status").GetString());
        Assert.StartsWith("[PROVA] Ciao Anna", _factory.Bulk.Sent.Single().Subject);

        version = tested.GetProperty("version").GetInt32();
        var wrongCount = await admin.SendAsync(With(HttpMethod.Post, $"/api/v1/campaigns/{id}/send", new { confirmRecipientCount = 3 }, version));
        Assert.Equal(HttpStatusCode.Conflict, wrongCount.StatusCode);
        Assert.Contains("sono 2", await wrongCount.Content.ReadAsStringAsync());
        var sending = await Json(await admin.SendAsync(With(HttpMethod.Post, $"/api/v1/campaigns/{id}/send", new { confirmRecipientCount = 2 }, version)));
        Assert.Equal("Sending", sending.GetProperty("status").GetString());

        Assert.Equal(2, await InScopeAsync(sp => sp.GetRequiredService<CampaignService>().SendBatchAsync(CancellationToken.None)));
        Assert.Equal(0, await InScopeAsync(sp => sp.GetRequiredService<CampaignService>().SendBatchAsync(CancellationToken.None)));
        Assert.Equal("Sent", (await Json(await admin.GetAsync($"/api/v1/campaigns/{id}"))).GetProperty("status").GetString());
        var toPaola = _factory.Bulk.Sent.Single(e => e.To == "si1@esempio.it");
        Assert.Equal("Ciao Paola", toPaola.Subject);
        Assert.Contains("<strong>Novità</strong>", toPaola.Html);
        Assert.StartsWith("https://hub.consulens.test/u/", toPaola.UnsubscribeUrl);
        Assert.DoesNotContain("si1", toPaola.UnsubscribeUrl);

        // Brevo: a hard bounce excludes the address from everything; the same event twice counts once.
        var bounce = JsonContent.Create(new Dictionary<string, object> { ["event"] = "hard_bounce", ["email"] = "si2@esempio.it",
            ["message-id"] = "<brevo-3@smtp-relay.test>", ["ts_event"] = 1797400000 }); // the second email of the campaign (the first was the test)
        var anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await anon.PostAsync("/api/public/v1/brevo/webhook/sbagliato", bounce)).StatusCode);
        (await anon.PostAsync("/api/public/v1/brevo/webhook/segreto-webhook-di-prova", bounce)).EnsureSuccessStatusCode();
        (await anon.PostAsync("/api/public/v1/brevo/webhook/segreto-webhook-di-prova", JsonContent.Create(new Dictionary<string, object> { ["event"] = "hard_bounce",
            ["email"] = "si2@esempio.it", ["message-id"] = "<brevo-3@smtp-relay.test>", ["ts_event"] = 1797400000 }))).EnsureSuccessStatusCode();
        var stats = await Json(await admin.GetAsync($"/api/v1/campaigns/{id}/stats"));
        Assert.Equal((2, 2, 1), (stats.GetProperty("recipients").GetInt32(), stats.GetProperty("skipped").GetInt32(), stats.GetProperty("hardBounces").GetInt32()));
        var suppressions = await Json(await admin.GetAsync("/api/v1/email-suppressions?q=si2"));
        Assert.Equal("HardBounce", suppressions[0].GetProperty("reason").GetString());

        // Unsubscribe link: GET only asks, POST unsubscribes and withdraws the consent.
        var path = new Uri(toPaola.UnsubscribeUrl!).AbsolutePath;
        Assert.Contains("Confermi", await (await anon.GetAsync(path)).Content.ReadAsStringAsync());
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<EmailSuppression>().CountAsync(s => s.Email == "si1@esempio.it")));
        (await anon.PostAsync(path, null)).EnsureSuccessStatusCode();
        Assert.False(await _factory.WithHubAsync(db => db.Set<Core.Modules.Crm.CrmContact>().Where(c => c.Email == "si1@esempio.it").Select(c => c.MarketingConsent).SingleAsync()));
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/u/token-falso")).StatusCode);
    }

    [Fact]
    public async Task Bulk_email_is_not_in_the_default_role_and_a_change_after_the_test_needs_a_new_test()
    {
        var (client, _) = await StaffAsync("operatore@consulens.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/campaigns")).StatusCode);

        var (admin, _) = await StaffAsync("anna@consulens.test", superAdmin: true, name: "Anna Admin");
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9101, FirstName = "Giulia", LastName = "Verdi", Email = "giulia@esempio.it" }));
        var campaign = await Json(await admin.PostAsJsonAsync("/api/v1/campaigns",
            new { name = "Chiusura uffici", kind = "Service", audience = "Customers", subject = "Chiusura per le feste", body = "Gli uffici sono chiusi dal 24 al 26." }));
        var id = campaign.GetProperty("id").GetInt64();
        var tested = await Json(await admin.SendAsync(With(HttpMethod.Post, $"/api/v1/campaigns/{id}/test", new { to = new[] { "anna@consulens.test" } },
            campaign.GetProperty("version").GetInt32())));
        Assert.Null(_factory.Bulk.Sent.Single().UnsubscribeUrl); // a service notice has no unsubscribe link
        var edited = await Json(await admin.SendAsync(With(HttpMethod.Patch, $"/api/v1/campaigns/{id}", new { subject = "Chiusura per le feste 2026" },
            tested.GetProperty("version").GetInt32())));
        Assert.Equal("Draft", edited.GetProperty("status").GetString());
    }

    [Fact]
    public void The_text_of_a_campaign_becomes_safe_html()
    {
        var html = CampaignText.Html("<script>alert(1)</script> **forte** [sito](https://esempio.it/a?b=1&c=2)\n\nVedi https://esempio.it/x. Fine", "https://hub.test/u/abc");
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("<strong>forte</strong>", html);
        Assert.Contains("<a href=\"https://esempio.it/a?b=1&amp;c=2\"", html);
        Assert.Contains("<a href=\"https://esempio.it/x\"", html);
        Assert.Contains("https://hub.test/u/abc", html);
        Assert.DoesNotContain("javascript:", CampaignText.Html("[x](javascript:alert(1))", null).Replace("[x](javascript:alert(1))", ""));
    }
}
