using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Support;

/// <summary>Support module (Fase 2) through the API: staff side and website widget. All data is fictitious.</summary>
public sealed class SupportApiTests : IDisposable
{
    // Wednesday 16/12/2026 10:00 in Rome (office open) and Sunday 20/12/2026 (closed): in the future, so cookies stay valid.
    private static readonly DateTimeOffset Open = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Sunday = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly HubApiFactory _factory = new(supportEnabled: true);
    public void Dispose() => _factory.Dispose();

    public SupportApiTests() => _factory.Clock.SetUtcNow(Open);

    private async Task<(HttpClient Client, Guid Id)> StaffAsync(string email)
    {
        var staff = await _factory.AddStaffAsync(email);
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return (client, staff.Id);
    }

    private async Task<HttpClient> VisitorAsync(string email = "visitatore@esempio.it")
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync()); // seed data (office hours) as the migrations do
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/support/v1/widget/sessions/visitor",
            new { name = "Laura Bianchi", email, consent = true, consentTextVersion = "2026-12", website = "" });
        response.EnsureSuccessStatusCode();
        var token = (await Json(response)).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<long> AskAsync(HttpClient visitor, string body = "Come si cambia il regime fiscale?")
    {
        var response = await visitor.PostAsJsonAsync("/api/support/v1/widget/conversations", new { body, clientMessageId = Guid.NewGuid().ToString() });
        response.EnsureSuccessStatusCode();
        return (await Json(response)).GetProperty("conversationId").GetInt64();
    }

    [Fact]
    public async Task With_the_module_off_nothing_exists()
    {
        using var off = new HubApiFactory();
        var staff = await off.AddStaffAsync("operatore@consulens.test");
        var client = off.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/support/conversations")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/support/v1/widget/status")).StatusCode);
        Assert.False((await Json(await client.GetAsync("/api/v1/me"))).GetProperty("modules").GetProperty("support").GetBoolean());
    }

    [Fact]
    public async Task Visitor_needs_details_and_consent_and_bots_are_refused()
    {
        var client = _factory.CreateClient();
        async Task<HttpStatusCode> Start(object body) => (await client.PostAsJsonAsync("/api/support/v1/widget/sessions/visitor", body)).StatusCode;

        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Start(new { name = "Laura", email = "laura@esempio.it", consent = false, consentTextVersion = "2026-12" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Start(new { name = "Laura", email = "non-una-email", consent = true, consentTextVersion = "2026-12" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Start(new { name = "Laura", email = "laura@esempio.it", consent = true, consentTextVersion = "2026-12", website = "http://spam" }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/support/v1/widget/conversations")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await Start(new { name = "Laura", email = "Laura@Esempio.it", consent = true, consentTextVersion = "2026-12" }));
        var contact = await _factory.WithHubAsync(db => db.Set<SupportContact>().SingleAsync());
        Assert.Equal("laura@esempio.it", contact.Email);
        Assert.NotNull(contact.ConsentAt);
    }

    [Fact]
    public async Task Queue_take_reply_and_internal_notes_stay_inside_the_hub()
    {
        var visitor = await VisitorAsync();
        var id = await AskAsync(visitor);
        var (staff, staffId) = await StaffAsync("operatore@consulens.test");
        var (colleague, colleagueId) = await StaffAsync("collega@consulens.test");

        var queue = await Json(await staff.GetAsync("/api/v1/support/conversations?view=queue"));
        var item = Assert.Single(queue.GetProperty("items").EnumerateArray());
        Assert.Equal(id, item.GetProperty("id").GetInt64());
        Assert.False(item.GetProperty("identityVerified").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsync($"/api/v1/support/conversations/{id}/take", null)).StatusCode);
        var conflict = await colleague.PostAsync($"/api/v1/support/conversations/{id}/take", null);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("Mario Rossi", (await conflict.Content.ReadAsStringAsync()));

        var reply = await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages", new { kind = "reply", body = "Ciao Laura, ti spiego subito." });
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        var note = await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages",
            new { kind = "note", body = "Chiedo al commercialista", mentions = new[] { colleagueId } });
        Assert.Equal(HttpStatusCode.OK, note.StatusCode);

        // The widget sees question and reply, never the note; the operator appears by first name only.
        var seen = (await Json(await visitor.GetAsync($"/api/support/v1/widget/conversations/{id}/messages"))).EnumerateArray().ToList();
        Assert.Equal(["customer", "agent"], seen.Select(m => m.GetProperty("kind").GetString()));
        Assert.Equal("Mario", seen[1].GetProperty("authorName").GetString());
        Assert.DoesNotContain(seen, m => m.GetProperty("body").GetString()!.Contains("commercialista"));
        var list = (await Json(await visitor.GetAsync("/api/support/v1/widget/conversations"))).EnumerateArray().Single();
        Assert.Equal("Ciao Laura, ti spiego subito.", list.GetProperty("lastMessagePreview").GetString());

        var detail = await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}"));
        Assert.Equal("WaitingOnCustomer", detail.GetProperty("conversation").GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("conversation").GetProperty("firstResponseAt").ValueKind);
        Assert.True(await _factory.WithHubAsync(db => db.Notifications.AnyAsync(n => n.RecipientStaffUserId == colleagueId)));
        Assert.NotEqual(staffId, colleagueId);
    }

    [Fact]
    public async Task A_visitor_sees_only_conversations_started_in_their_own_session()
    {
        var first = await VisitorAsync();
        var id = await AskAsync(first);
        var second = await VisitorAsync(); // same email, other device: the email is not verified

        Assert.Empty((await Json(await second.GetAsync("/api/support/v1/widget/conversations"))).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync($"/api/support/v1/widget/conversations/{id}/messages")).StatusCode);
        var post = await second.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/messages", new { body = "Ciao" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public async Task The_same_send_repeated_creates_one_message()
    {
        var visitor = await VisitorAsync();
        var id = await AskAsync(visitor);
        var body = new { body = "Aggiungo un dettaglio", clientMessageId = "abc-123" };

        var a = await Json(await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/messages", body));
        var b = await Json(await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/messages", body));

        Assert.Equal(a.GetProperty("message").GetProperty("id").GetInt64(), b.GetProperty("message").GetProperty("id").GetInt64());
        Assert.Equal(2, await _factory.WithHubAsync(db => db.Set<SupportMessage>().CountAsync(m => m.ConversationId == id)));
    }

    [Fact]
    public async Task Resolve_rate_reopen_auto_close_and_a_new_linked_ticket()
    {
        var visitor = await VisitorAsync();
        var id = await AskAsync(visitor);
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages", new { kind = "reply", body = "Fatto!" });

        async Task<HttpResponseMessage> Resolve()
        {
            var detail = await staff.GetAsync($"/api/v1/support/conversations/{id}");
            Assert.True(detail.IsSuccessStatusCode, await detail.Content.ReadAsStringAsync());
            var version = (await Json(detail)).GetProperty("conversation").GetProperty("version").GetInt32();
            var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/support/conversations/{id}") { Content = JsonContent.Create(new { status = "resolved" }) };
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
            return await staff.SendAsync(request);
        }

        // Rating only once resolved, only once.
        Assert.Equal(HttpStatusCode.Conflict, (await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/rating", new { score = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Resolve()).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/rating", new { score = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/rating", new { score = 4, comment = "Gentili" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/rating", new { score = 5 })).StatusCode);

        // A customer message before the closing reopens it.
        await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/messages", new { body = "Un'ultima cosa" });
        var reopened = await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}"));
        Assert.Equal("Assigned", reopened.GetProperty("conversation").GetProperty("status").GetString());

        // Resolved and silent for 7 days: closed by the Worker.
        await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages", new { kind = "reply", body = "Risolto anche questo." });
        Assert.Equal(HttpStatusCode.OK, (await Resolve()).StatusCode);
        _factory.Clock.Advance(TimeSpan.FromDays(6));
        Assert.Equal(0, await CloseAsync());
        _factory.Clock.Advance(TimeSpan.FromDays(1.1));
        Assert.Equal(1, await CloseAsync());

        // Writing after the closing opens a new ticket linked to the old one.
        var after = await Json(await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{id}/messages", new { body = "Ho un'altra domanda" }));
        var newId = after.GetProperty("conversationId").GetInt64();
        Assert.NotEqual(id, newId);
        Assert.True(after.GetProperty("startedNewConversation").GetBoolean());
        Assert.Equal(id, await _factory.WithHubAsync(db => db.Set<SupportConversation>().Where(c => c.Id == newId).Select(c => c.PreviousConversationId).SingleAsync()));
    }

    [Fact]
    public async Task Outside_office_hours_the_customer_gets_the_automatic_answer()
    {
        _factory.Clock.SetUtcNow(Sunday);
        var visitor = await VisitorAsync();

        var status = await Json(await visitor.GetAsync("/api/support/v1/widget/status"));
        Assert.False(status.GetProperty("open").GetBoolean());
        var id = await AskAsync(visitor);
        var messages = (await Json(await visitor.GetAsync($"/api/support/v1/widget/conversations/{id}/messages"))).EnumerateArray().ToList();
        Assert.Equal(["customer", "system"], messages.Select(m => m.GetProperty("kind").GetString()));
    }

    private async Task<int> CloseAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SupportService>().CloseResolvedAsync(CancellationToken.None);
    }
}
