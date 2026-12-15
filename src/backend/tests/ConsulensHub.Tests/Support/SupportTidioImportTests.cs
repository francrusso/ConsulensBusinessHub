using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Modules.Support.Email;
using ConsulensHub.Core.Modules.Support.Import;
using ConsulensHub.Tests.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Support;

/// <summary>Import of the Tidio history (REQ-SUP-013, D-112): chat CSV and email threads. All data is fictitious.</summary>
public sealed class SupportTidioImportTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private const string Mailbox = "assistenza@consulens.test";
    private const string FileHost = "https://tidio-files-prod.s3.eu-west-1.amazonaws.com";
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    private readonly HubApiFactory _factory = new(supportEnabled: true);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tidio-csv-" + Guid.NewGuid().ToString("N"));

    public SupportTidioImportTests()
    {
        _factory.Clock.SetUtcNow(Now);
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        _factory.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private const string VisitorId = "0123456789abcdef0123456789abcdef";

    // Two sessions of the same visitor, three days apart; quoted multi-line text, an HTML entity, a Markdown link, a file and a Flow.
    private static readonly string Csv = $""""
        time,sender,content
        "30/06/26, 12:44",mario@esempio.it,"buongiorno"
        "30/06/26, 12:45",mario@esempio.it,"non trovo la sezione
        delle deleghe"
        "30/06/26, 12:50","Clara | Consulens","Vai su deleghe &gt; intermediari"
        "30/06/26, 12:51","Clara | Consulens",[https://supporto.esempio.it/guida/](https://supporto.esempio.it/guida/)
        "30/06/26, 12:52",mario@esempio.it,{FileHost}/abc/conversation/{VisitorId}/schermata.png
        "30/06/26, 12:53",mario@esempio.it,{FileHost}/abc/conversation/{VisitorId}/sparito.png
        "30/06/26, 13:30","Messaggio automatico","Grazie per l'attesa"
        "30/06/26, 13:31",Giuliana,"Chiudo, a presto"
        "30/06/26, 13:32","Conversazione contrassegnata come ""Risolta""",Risolta

        "03/07/26, 09:10",mario@esempio.it,"ciao di nuovo"
        "03/07/26, 09:12","Paolo | Consulens","Eccomi"

        """";

    private IReadOnlyList<TidioChatSession> Parse(string csv, string fileName = $"visitorID={VisitorId}.csv") =>
        TidioChatCsv.Parse(fileName, csv, Rome, ["Messaggio automatico", "Conversazione contrassegnata come*"], ["tidio-files-prod.s3.eu-west-1.amazonaws.com"], TimeSpan.FromHours(24));

    [Fact]
    public void The_csv_is_split_into_sessions_with_clean_text_and_rome_times()
    {
        var sessions = Parse(Csv);

        Assert.Equal(2, sessions.Count);
        var first = sessions[0];
        Assert.Equal($"chat:{VisitorId}:202606301044", first.ExternalId); // 12:44 in Rome (summer) = 10:44 UTC
        Assert.Equal("mario@esempio.it", first.VisitorEmail);
        Assert.Equal(new DateTimeOffset(2026, 6, 30, 10, 44, 0, TimeSpan.Zero), first.Lines[0].At);
        Assert.Equal("non trovo la sezione\ndelle deleghe", first.Lines[1].Text);
        Assert.Equal("Vai su deleghe > intermediari", first.Lines[2].Text);
        Assert.Equal("https://supporto.esempio.it/guida/", first.Lines[3].Text);
        Assert.Equal(TidioSenderKind.Operator, first.Lines[2].Kind);
        Assert.Equal("Clara", first.Lines[2].OperatorName);
        Assert.NotNull(first.Lines[4].FileUrl);
        Assert.Equal("", first.Lines[4].Text);
        Assert.Equal(TidioSenderKind.Automatic, first.Lines[6].Kind);
        Assert.Equal(TidioSenderKind.Operator, first.Lines[7].Kind); // operators also appear with the first name only
        Assert.Equal("Giuliana", first.Lines[7].OperatorName);
        Assert.Equal(TidioSenderKind.Automatic, first.Lines[8].Kind); // prefix pattern
        Assert.Equal(2, sessions[1].Lines.Count);
    }

    [Theory]
    [InlineData("time,sender\n\"30/06/26, 12:44\",a@esempio.it\n")]
    [InlineData("time,sender,content\n\"31/31/26, 12:44\",a@esempio.it,ciao\n")]
    [InlineData("time,sender,content\n\"30/06/26, 12:44\",a@esempio.it,\"non chiuso\n")]
    public void A_malformed_csv_is_refused(string csv) => Assert.Throws<FormatException>(() => Parse(csv));

    [Fact]
    public void Only_tidio_export_names_are_read_and_links_to_other_hosts_stay_text()
    {
        Assert.Throws<FormatException>(() => Parse(Csv, "chat.csv"));
        var line = Parse("time,sender,content\n\"30/06/26, 12:44\",a@esempio.it,https://altro.esempio.it/x.png\n")[0].Lines[0];
        Assert.Null(line.FileUrl);
        Assert.Equal("https://altro.esempio.it/x.png", line.Text);
    }

    private async Task<TidioImportReport> ImportChatsAsync(bool dryRun = false)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TidioImportService>().ImportChatsAsync(_folder, dryRun, default);
    }

    [Fact]
    public async Task Chats_are_imported_closed_linked_to_the_customer_and_only_once()
    {
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9001, FirstName = "Mario", LastName = "Neri", Email = "mario@esempio.it" }));
        var clara = await _factory.AddStaffAsync("clara.verdi@consulens.test", displayName: "Clara Verdi");
        _factory.TidioFiles.Files[$"{FileHost}/abc/conversation/{VisitorId}/schermata.png"] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2];
        await File.WriteAllTextAsync(Path.Combine(_folder, $"visitorID={VisitorId}.csv"), Csv);
        await File.WriteAllTextAsync(Path.Combine(_folder, "appunti.csv"), "non è un export");

        var report = await ImportChatsAsync();

        Assert.Equal(1, report.Sources);
        Assert.Equal(2, report.Imported);
        Assert.Equal(1, report.Attachments);
        Assert.Equal(1, report.AttachmentsNotRecovered);
        Assert.Equal(1, report.UnmatchedOperators["Paolo"]);
        Assert.Equal(1, report.UnmatchedOperators["Giuliana"]);
        Assert.Contains(report.Problems, p => p.Contains("appunti.csv"));

        var (conversations, messages, files) = await _factory.WithHubAsync(async db => (
            await db.Set<SupportConversation>().OrderBy(c => c.CreatedAt).ToListAsync(),
            await db.Set<SupportMessage>().OrderBy(m => m.Id).ToListAsync(),
            await db.Set<SupportAttachment>().ToListAsync()));
        Assert.Equal(2, conversations.Count);
        var chat = conversations[0];
        Assert.Equal(SupportSource.Tidio, chat.Source);
        Assert.Equal(ConversationStatus.Closed, chat.Status);
        Assert.Equal(101, chat.CustomerId);
        Assert.Null(chat.AwaitingReplySince);
        Assert.Null(chat.AutoCloseAt);
        Assert.Equal(new DateTimeOffset(2026, 6, 30, 10, 44, 0, TimeSpan.Zero), chat.CreatedAt);
        Assert.Equal(new DateTimeOffset(2026, 6, 30, 10, 50, 0, TimeSpan.Zero), chat.FirstResponseAt);
        Assert.Equal(new DateTimeOffset(2026, 6, 30, 11, 32, 0, TimeSpan.Zero), chat.ClosedAt);

        var first = messages.Where(m => m.ConversationId == chat.Id).ToList();
        Assert.Equal(9, first.Count);
        Assert.Equal(clara.Id, first[2].AuthorStaffUserId);
        Assert.Equal(SupportMessageKind.Agent, first[2].Kind);
        Assert.Equal(SupportMessageKind.System, first[6].Kind);
        Assert.Equal("[Giuliana] Chiudo, a presto", first[7].Body);
        Assert.Equal(SupportMessageKind.Agent, first[7].Kind);
        Assert.Equal(SupportMessageKind.System, first[8].Kind);
        Assert.Equal(first[4].Id, Assert.Single(files).MessageId);
        Assert.Contains("Allegato non recuperato", first[5].Body);
        var paolo = messages.Single(m => m.ConversationId == conversations[1].Id && m.Kind == SupportMessageKind.Agent);
        Assert.Null(paolo.AuthorStaffUserId);
        Assert.Equal("[Paolo] Eccomi", paolo.Body);

        var contact = await _factory.WithHubAsync(db => db.Set<SupportContact>().SingleAsync());
        Assert.Equal(ContactSource.Tidio, contact.Source);
        Assert.Equal(101, contact.CustomerId);

        var again = await ImportChatsAsync();
        Assert.Equal(0, again.Imported);
        Assert.Equal(2, again.AlreadyImported);
        Assert.Equal(2, await _factory.WithHubAsync(db => db.Set<SupportConversation>().CountAsync()));
        Assert.Equal(2, await _factory.WithHubAsync(db => db.AuditLog.CountAsync(a => a.Action == "support.tidio_import")));
    }

    [Fact]
    public async Task A_trial_run_writes_nothing_and_downloads_nothing()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, $"visitorID={VisitorId}.csv"), Csv);

        var report = await ImportChatsAsync(dryRun: true);

        Assert.True(report.DryRun);
        Assert.Equal(2, report.Imported);
        Assert.Equal(2, report.Attachments);
        Assert.Empty(_factory.TidioFiles.Requested);
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<SupportConversation>().CountAsync()));
    }

    [Fact]
    public async Task Imported_conversations_stay_out_of_the_statistics()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, $"visitorID={VisitorId}.csv"), Csv);
        await ImportChatsAsync();

        using var scope = _factory.Services.CreateScope();
        var stats = await scope.ServiceProvider.GetRequiredService<SupportStatsService>().GetAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 12, 16), default);
        Assert.Equal(0, stats.Conversations);
        Assert.Equal(0, stats.OpenNow);
    }

    // ------------------------------------------------------------------ email

    private async Task ConnectMailboxAsync()
    {
        var staff = await _factory.AddStaffAsync("admin@consulens.test", isSuperAdmin: true);
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        var created = await client.PostAsJsonAsync("/api/v1/support/mailboxes", new { address = Mailbox, displayName = "Assistenza" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var url = (await (await client.PostAsync($"/api/v1/support/mailboxes/{id}/authorize", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("url").GetString()!;
        var state = Uri.UnescapeDataString(url.Split("state=")[1]);
        var callback = await client.GetAsync($"/api/v1/support/mailboxes/callback?code=abc&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
    }

    private static string Email(string from, string date, string subject, string body, string id, string? inReplyTo = null) => $"""
        From: {from}
        To: {Mailbox}
        Date: {date}
        Subject: {subject}
        Message-ID: <{id}>
        {(inReplyTo is null ? "" : $"In-Reply-To: <{inReplyTo}>\n")}MIME-Version: 1.0
        Content-Type: text/plain; charset=utf-8

        {body}
        """;

    private async Task<TidioImportReport> ImportEmailsAsync(DateTimeOffset before, bool dryRun = false)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TidioImportService>().ImportEmailsAsync(Mailbox, before, dryRun, default);
    }

    [Fact]
    public async Task Email_threads_before_the_switch_become_closed_tickets_with_the_operator_replies()
    {
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 102, WordPressId = 9002, FirstName = "Anna", LastName = "Gialli", Email = "anna@esempio.it" }));
        await ConnectMailboxAsync();
        _factory.Gmail.Archived("t1",
            Email("Anna Gialli <anna@esempio.it>", "Tue, 15 Dec 2026 10:27:00 +0100", "Addebito non riuscito", "L'addebito è stato tentato.", "a1@esempio.it"),
            Email($"Giuliana <{Mailbox}>", "Tue, 15 Dec 2026 10:31:00 +0100", "Re: Addebito non riuscito",
                "Siamo in attesa dell'esito.\n\nIl giorno 15 dic Anna ha scritto:\n> L'addebito è stato tentato.", "r1@consulens.test", "a1@esempio.it"));
        _factory.Gmail.Archived("t2",
            Email("Luca <luca@esempio.it>", "Mon, 14 Dec 2026 09:00:00 +0100", "Domanda", "Una domanda", "a2@esempio.it"),
            Email("Luca <luca@esempio.it>", "Wed, 16 Dec 2026 09:00:00 +0100", "Re: Domanda", "Altra domanda", "a3@esempio.it", "a2@esempio.it"));
        _factory.Gmail.Archived("t3",
            Email($"Assistenza <{Mailbox}>", "Mon, 14 Dec 2026 09:00:00 +0100", "Promemoria interno", "solo noi", "i1@consulens.test"));
        var cutover = new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.FromHours(1));

        var report = await ImportEmailsAsync(cutover);

        Assert.Equal($"before:{cutover.ToUnixTimeSeconds()}", _factory.Gmail.LastThreadQuery);
        Assert.Equal(3, report.Sources);
        Assert.Equal(1, report.Imported);
        Assert.Equal(2, report.Skipped);
        var ticket = await _factory.WithHubAsync(db => db.Set<SupportConversation>().SingleAsync());
        Assert.Equal("gmail:t1", ticket.ExternalId);
        Assert.Equal(ConversationChannel.Email, ticket.Channel);
        Assert.Equal(ConversationStatus.Closed, ticket.Status);
        Assert.Equal(102, ticket.CustomerId);
        Assert.Equal("Addebito non riuscito", ticket.Subject);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 31, 0, TimeSpan.Zero), ticket.FirstResponseAt);
        var messages = await _factory.WithHubAsync(db => db.Set<SupportMessage>().OrderBy(m => m.Id).ToListAsync());
        Assert.Equal([SupportMessageKind.Customer, SupportMessageKind.Agent], messages.Select(m => m.Kind));
        Assert.Equal("Siamo in attesa dell'esito.", messages[1].Body); // quoted history removed

        var again = await ImportEmailsAsync(cutover);
        Assert.Equal(1, again.AlreadyImported);
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Set<SupportConversation>().CountAsync()));
    }
}
