using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Modules.Support.Email;
using ConsulensHub.Tests.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace ConsulensHub.Tests.Support;

/// <summary>Tickets by email (API_SPECIFICATION §6, D-093, D-097, D-100, SECURITY §11.5–11.6). Gmail is simulated; all data is fictitious.</summary>
public sealed class SupportEmailTests : IDisposable
{
    // Wednesday 16/12/2026 10:00 in Rome: office open.
    private static readonly DateTimeOffset Open = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private const string Mailbox = "assistenza@consulens.test";
    private const string Customer = "giulia@esempio.it";

    private readonly HubApiFactory _factory = new(supportEnabled: true);
    public void Dispose() => _factory.Dispose();

    public SupportEmailTests() => _factory.Clock.SetUtcNow(Open);

    private async Task<(HttpClient Client, Guid Id)> StaffAsync(string email, bool superAdmin = false)
    {
        var staff = await _factory.AddStaffAsync(email, superAdmin);
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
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

    /// <summary>Adds the mailbox and goes through the Google consent as the given account. Returns the redirect of the callback.</summary>
    private async Task<(Guid Id, string Redirect)> ConnectAsync(HttpClient admin, string account = Mailbox)
    {
        var id = (await Json(await admin.PostAsJsonAsync("/api/v1/support/mailboxes", new { address = Mailbox, displayName = "Assistenza Consulens" })))
            .GetProperty("id").GetGuid();
        var url = (await Json(await admin.PostAsync($"/api/v1/support/mailboxes/{id}/authorize", null))).GetProperty("url").GetString()!;
        var state = Uri.UnescapeDataString(url.Split("state=")[1]);
        _factory.Gmail.AccountEmail = account;
        var callback = await admin.GetAsync($"/api/v1/support/mailboxes/callback?code=abc&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        return (id, callback.Headers.Location!.ToString());
    }

    private async Task<HttpClient> ConnectedAsync()
    {
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true);
        var (_, redirect) = await ConnectAsync(admin);
        Assert.EndsWith("casella=autorizzata", redirect);
        return admin;
    }

    private async Task PollAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<InboundEmailService>().PollAllAsync(default);
    }

    private async Task DispatchAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OutboundEmailService>().DispatchDueAsync(20, default);
    }

    private static string Email(string from, string subject, string body, string messageId, string? inReplyTo = null, string extraHeaders = "") =>
        $"""
        From: {from}
        To: {Mailbox}
        Subject: {subject}
        Message-ID: <{messageId}>
        {(inReplyTo is null ? "" : $"In-Reply-To: <{inReplyTo}>\n")}{extraHeaders}MIME-Version: 1.0
        Content-Type: text/plain; charset=utf-8

        {body}
        """;

    private static MimeMessage Parse(byte[] raw) => MimeMessage.Load(new MemoryStream(raw));

    [Fact]
    public async Task Only_a_super_admin_connects_a_mailbox_and_only_with_the_mailbox_own_account()
    {
        var (operatore, _) = await StaffAsync("operatore@consulens.test");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await operatore.PostAsJsonAsync("/api/v1/support/mailboxes", new { address = Mailbox })).StatusCode);

        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true);
        var (id, redirect) = await ConnectAsync(admin, account: "privato@esempio.it");
        Assert.EndsWith("casella=errore", redirect);
        Assert.DoesNotContain("privato", redirect); // the outcome is never in the address
        Assert.Contains("refresh-abc", _factory.Gmail.Revoked); // the token of the wrong account is revoked at once
        var refused = await _factory.WithHubAsync(db => db.Set<SupportMailbox>().SingleAsync());
        Assert.False(refused.IsAuthorized);
        Assert.Contains("privato@esempio.it", refused.LastError);

        // A state made for another person is not accepted.
        var url = (await Json(await admin.PostAsync($"/api/v1/support/mailboxes/{id}/authorize", null))).GetProperty("url").GetString()!;
        var (other, _) = await StaffAsync("admin2@consulens.test", superAdmin: true);
        _factory.Gmail.AccountEmail = Mailbox;
        var stolen = await other.GetAsync($"/api/v1/support/mailboxes/callback?code=abc&state={url.Split("state=")[1]}");
        Assert.EndsWith("casella=errore", stolen.Headers.Location!.ToString());

        var ok = await admin.GetAsync($"/api/v1/support/mailboxes/callback?code=xyz&state={url.Split("state=")[1]}");
        Assert.EndsWith("casella=autorizzata", ok.Headers.Location!.ToString());
        var mailbox = await _factory.WithHubAsync(db => db.Set<SupportMailbox>().SingleAsync());
        Assert.True(mailbox.IsAuthorized && mailbox.IsDefault);
        Assert.DoesNotContain("refresh-xyz", mailbox.RefreshTokenProtected); // encrypted, never in clear
        var list = await Json(await operatore.GetAsync("/api/v1/support/mailboxes"));
        Assert.DoesNotContain("refresh", list.GetRawText());
        var audits = await _factory.WithHubAsync(db => db.AuditLog.Where(a => a.Action.StartsWith("support.mailbox")).Select(a => a.Action).ToListAsync());
        Assert.Contains("support.mailbox_authorized", audits);
    }

    [Fact]
    public async Task A_new_email_becomes_a_ticket_with_the_original_and_its_files_read_once()
    {
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9001, FirstName = "Giulia", LastName = "De Santis", Email = Customer }));
        await ConnectedAsync();
        _factory.Gmail.Deliver($"""
            From: Giulia De Santis <{Customer}>
            To: {Mailbox}
            Subject: Problema con l'F24
            Message-ID: <prima@esempio.it>
            MIME-Version: 1.0
            Content-Type: multipart/mixed; boundary="b"

            --b
            Content-Type: text/plain; charset=utf-8

            Buongiorno, non riesco a pagare l'F24.

            Il giorno mar 15 dic 2026 alle 10:00 Consulens
            <{Mailbox}> ha scritto:
            > testo precedente
            --b
            Content-Type: application/pdf
            Content-Disposition: attachment; filename="f24.pdf"
            Content-Transfer-Encoding: base64

            JVBERi0xLjcgZjI0
            --b--
            """);

        await PollAsync();
        await PollAsync(); // the same email read again does nothing

        var (conversation, messages, files, inbound) = await _factory.WithHubAsync(async db => (
            await db.Set<SupportConversation>().SingleAsync(), await db.Set<SupportMessage>().ToListAsync(),
            await db.Set<SupportAttachment>().OrderBy(a => a.FileName).ToListAsync(), await db.Set<SupportInboundEmail>().SingleAsync()));
        Assert.Equal((ConversationChannel.Email, 101, false, "Problema con l'F24"), (conversation.Channel, conversation.CustomerId, conversation.IdentityVerified, conversation.Subject));
        Assert.NotNull(conversation.MailboxId);
        Assert.Equal("Buongiorno, non riesco a pagare l'F24.", Assert.Single(messages).Body); // quoted history removed
        Assert.Equal(["email-originale.eml", "f24.pdf"], files.Select(f => f.FileName));
        Assert.All(files, f => Assert.Equal(messages[0].Id, f.MessageId));
        Assert.Equal((InboundEmailOutcome.NewConversation, "prima@esempio.it"), (inbound.Outcome, inbound.RfcMessageId));
    }

    [Fact]
    public async Task Automatic_answers_and_emails_from_the_hub_own_mailboxes_never_become_tickets()
    {
        await ConnectedAsync();
        _factory.Gmail.Deliver(Email(Customer, "Fuori sede: Problema", "Sono fuori sede fino a lunedì.", "a1@esempio.it", extraHeaders: "Auto-Submitted: auto-replied\n"));
        _factory.Gmail.Deliver(Email("MAILER-DAEMON@esempio.it", "Undelivered Mail", "Non consegnata", "a2@esempio.it"));
        _factory.Gmail.Deliver(Email(Mailbox, "Prova", "Inviata da noi", "a3@esempio.it"));

        await PollAsync();

        var outcomes = await _factory.WithHubAsync(db => db.Set<SupportInboundEmail>().OrderBy(e => e.GmailMessageId).Select(e => e.Outcome).ToListAsync());
        Assert.Equal([InboundEmailOutcome.IgnoredAutoReply, InboundEmailOutcome.IgnoredAutoReply, InboundEmailOutcome.IgnoredLoop], outcomes);
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<SupportConversation>().CountAsync()));
    }

    [Fact]
    public async Task A_reply_goes_out_from_the_mailbox_and_the_customer_answer_comes_back_to_the_same_ticket()
    {
        await ConnectedAsync();
        _factory.Gmail.Deliver(Email($"Giulia <{Customer}>", "Domanda sul forfettario", "Posso passare al forfettario?", "q1@esempio.it"));
        await PollAsync();
        var id = await _factory.WithHubAsync(db => db.Set<SupportConversation>().Select(c => c.Id).SingleAsync());
        var (staff, _) = await StaffAsync("operatore@consulens.test");

        await Json(await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages", new { kind = "note", body = "Da verificare il fatturato" }));
        var reply = await Json(await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages", new { kind = "reply", body = "Sì, se rispetti i requisiti." }));
        Assert.Equal("Pending", reply.GetProperty("email").GetProperty("status").GetString());
        await DispatchAsync();

        var sent = Parse(Assert.Single(_factory.Gmail.Sent)); // the internal note never goes out
        Assert.Equal(Mailbox, sent.From.Mailboxes.Single().Address);
        Assert.Equal(Customer, sent.To.Mailboxes.Single().Address);
        Assert.Equal($"Re: Domanda sul forfettario [#{id}]", sent.Subject);
        Assert.Equal("q1@esempio.it", sent.InReplyTo);
        Assert.Contains("Sì, se rispetti i requisiti.", sent.TextBody);
        Assert.DoesNotContain("fatturato", sent.TextBody);
        Assert.True(sent.Headers.Contains(InboundEmailService.HubHeader));
        var messages = await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}/messages"));
        Assert.Equal("Sent", messages.GetProperty("items")[2].GetProperty("email").GetProperty("status").GetString());

        // The customer answers: back to the same ticket, which waits for the staff again.
        _factory.Gmail.Deliver(Email(Customer, sent.Subject, "Grazie, procedo.", "q2@esempio.it", inReplyTo: sent.MessageId));
        // Someone else writes with the ticket number in the subject: a new ticket, not this one.
        _factory.Gmail.Deliver(Email("estraneo@esempio.it", $"Re: [#{id}]", "Leggo anch'io?", "q3@esempio.it"));
        await PollAsync();

        var (conversations, answer) = await _factory.WithHubAsync(async db => (
            await db.Set<SupportConversation>().OrderBy(c => c.Id).ToListAsync(),
            await db.Set<SupportMessage>().Where(m => m.ConversationId == id).OrderBy(m => m.Id).Select(m => m.Body).LastAsync()));
        Assert.Equal("Grazie, procedo.", answer);
        Assert.Equal(ConversationStatus.Assigned, conversations[0].Status);
        Assert.Equal("estraneo@esempio.it", conversations[1].RequesterEmail);
    }

    [Fact]
    public async Task An_email_on_a_closed_ticket_opens_a_new_linked_one()
    {
        await ConnectedAsync();
        _factory.Gmail.Deliver(Email(Customer, "Fattura", "Mi serve la fattura.", "c1@esempio.it"));
        await PollAsync();
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var id = await _factory.WithHubAsync(db => db.Set<SupportConversation>().Select(c => c.Id).SingleAsync());
        var version = (await Json(await staff.GetAsync($"/api/v1/support/conversations/{id}"))).GetProperty("conversation").GetProperty("version").GetInt32();
        var resolve = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/support/conversations/{id}") { Content = JsonContent.Create(new { status = "resolved" }) };
        resolve.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        await Json(await staff.SendAsync(resolve));
        _factory.Clock.Advance(TimeSpan.FromDays(8));
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SupportService>().CloseResolvedAsync(default);

        _factory.Gmail.Deliver(Email(Customer, $"Re: Fattura [#{id}]", "E quella di dicembre?", "c2@esempio.it", inReplyTo: "c1@esempio.it"));
        await PollAsync();

        var newest = await _factory.WithHubAsync(db => db.Set<SupportConversation>().OrderByDescending(c => c.Id).FirstAsync());
        Assert.NotEqual(id, newest.Id);
        Assert.Equal(id, newest.PreviousConversationId);
    }

    [Fact]
    public async Task A_chat_reply_goes_by_email_only_if_not_read_in_the_widget_within_2_minutes()
    {
        await ConnectedAsync();
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var visitor = _factory.CreateClient();
        var token = (await Json(await visitor.PostAsJsonAsync("/api/support/v1/widget/sessions/visitor",
            new { name = "Laura Bianchi", email = "laura@esempio.it", consent = true, consentTextVersion = "2026-12", website = "" }))).GetProperty("token").GetString();
        visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var first = (await Json(await visitor.PostAsJsonAsync("/api/support/v1/widget/conversations", new { body = "Quanto costa?" }))).GetProperty("conversationId").GetInt64();

        await Json(await staff.PostAsJsonAsync($"/api/v1/support/conversations/{first}/messages", new { kind = "reply", body = "Il piano costa 30 euro al mese." }));
        await DispatchAsync();
        Assert.Empty(_factory.Gmail.Sent); // not before 2 minutes
        _factory.Clock.Advance(TimeSpan.FromMinutes(3));
        await DispatchAsync();
        var sent = Parse(Assert.Single(_factory.Gmail.Sent));
        Assert.Contains("Il piano costa 30 euro al mese.", sent.TextBody);
        Assert.Contains("https://sito.esempio.it", sent.TextBody);

        // Second reply, read in the open chat: no email.
        var reply = await Json(await staff.PostAsJsonAsync($"/api/v1/support/conversations/{first}/messages", new { kind = "reply", body = "Ti serve altro?" }));
        var read = await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{first}/read", new { messageId = reply.GetProperty("id").GetInt64() });
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
        _factory.Clock.Advance(TimeSpan.FromMinutes(3));
        await DispatchAsync();
        Assert.Single(_factory.Gmail.Sent);
        var cancelled = await _factory.WithHubAsync(db => db.Set<SupportOutboundEmail>().OrderBy(e => e.CreatedAt).LastAsync());
        Assert.Equal(OutboundEmailStatus.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task An_email_that_cannot_be_sent_is_retried_then_reported_to_whoever_has_the_ticket()
    {
        await ConnectedAsync();
        _factory.Gmail.Deliver(Email(Customer, "Domanda", "Ciao", "f1@esempio.it"));
        await PollAsync();
        var id = await _factory.WithHubAsync(db => db.Set<SupportConversation>().Select(c => c.Id).SingleAsync());
        var (staff, staffId) = await StaffAsync("operatore@consulens.test");
        await Json(await staff.PostAsJsonAsync($"/api/v1/support/conversations/{id}/messages", new { kind = "reply", body = "Risposta" }));

        _factory.Gmail.SendError = new GmailException(GmailErrorKind.Transient, "Gmail 503 Service Unavailable");
        await DispatchAsync();
        var retried = await _factory.WithHubAsync(db => db.Set<SupportOutboundEmail>().SingleAsync());
        Assert.Equal((OutboundEmailStatus.Pending, 1), (retried.Status, retried.Attempts));

        _factory.Gmail.SendError = new GmailException(GmailErrorKind.Permanent, "Gmail 400 Invalid To header");
        _factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await DispatchAsync();
        var failed = await _factory.WithHubAsync(db => db.Set<SupportOutboundEmail>().SingleAsync());
        Assert.Equal(OutboundEmailStatus.Failed, failed.Status);
        var notice = await _factory.WithHubAsync(db => db.Notifications.SingleAsync(n => n.Kind == NotificationKind.SupportEmailError));
        Assert.Equal((staffId, $"/assistenza/{id}"), (notice.RecipientStaffUserId, notice.LinkUrl));
    }

    [Fact]
    public async Task The_staff_writes_a_new_ticket_by_email()
    {
        await ConnectedAsync();
        var (staff, staffId) = await StaffAsync("operatore@consulens.test");
        var created = await Json(await staff.PostAsJsonAsync("/api/v1/support/conversations",
            new { toEmail = "Mario.Rossi@Esempio.it", toName = "Mario Rossi", subject = "Documenti mancanti", body = "Ci manca il modello F24 di novembre." }));
        Assert.Equal(("Email", "WaitingOnCustomer"), (created.GetProperty("channel").GetString(), created.GetProperty("status").GetString()));
        Assert.Equal(staffId, created.GetProperty("assigneeStaffUserId").GetGuid());

        await DispatchAsync();
        var sent = Parse(Assert.Single(_factory.Gmail.Sent));
        Assert.Equal("mario.rossi@esempio.it", sent.To.Mailboxes.Single().Address);
        Assert.Equal($"Documenti mancanti [#{created.GetProperty("id").GetInt64()}]", sent.Subject);
    }
}
