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

/// <summary>Attachments of chats and tickets (REQ-SUP-015, D-094, SECURITY §11.4). All data is fictitious.</summary>
public sealed class SupportAttachmentTests : IDisposable
{
    // Wednesday 16/12/2026 10:00 in Rome: office open.
    private static readonly DateTimeOffset Open = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3];

    private readonly HubApiFactory _factory = new(supportEnabled: true);
    public void Dispose() => _factory.Dispose();

    public SupportAttachmentTests() => _factory.Clock.SetUtcNow(Open);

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
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/support/v1/widget/sessions/visitor",
            new { name = "Laura Bianchi", email, consent = true, consentTextVersion = "2026-12", website = "" });
        response.EnsureSuccessStatusCode();
        var token = (await Json(response)).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, string url, byte[] bytes, string fileName, string type = "application/pdf")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return client.PostAsync(url, new MultipartFormDataContent { { content, "file", fileName } });
    }

    private static async Task<Guid> UploadOkAsync(HttpClient client, string url, byte[] bytes, string fileName)
    {
        var response = await UploadAsync(client, url, bytes, fileName);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    private const string WidgetUpload = "/api/support/v1/widget/attachments";
    private const string StaffUpload = "/api/v1/support/attachments";

    [Fact]
    public async Task A_visitor_sends_a_file_and_the_staff_downloads_it_as_a_logged_download()
    {
        var visitor = await VisitorAsync();
        var id = await UploadOkAsync(visitor, WidgetUpload, "%PDF-1.7 fattura"u8.ToArray(), "../../fattura novembre.pdf");

        var sent = await Json(await visitor.PostAsJsonAsync("/api/support/v1/widget/conversations",
            new { body = "", clientMessageId = "m1", attachmentIds = new[] { id } }));
        var conversationId = sent.GetProperty("conversationId").GetInt64();
        var file = sent.GetProperty("message").GetProperty("attachments").EnumerateArray().Single();
        Assert.Equal("fattura novembre.pdf", file.GetProperty("fileName").GetString()); // folders removed from the name

        var (staff, staffId) = await StaffAsync("operatore@consulens.test");
        var messages = await Json(await staff.GetAsync($"/api/v1/support/conversations/{conversationId}/messages"));
        Assert.Equal(id, messages.GetProperty("items")[0].GetProperty("attachments")[0].GetProperty("id").GetGuid());

        var download = await staff.GetAsync($"/api/v1/support/attachments/{id}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("%PDF-1.7 fattura"u8.ToArray(), await download.Content.ReadAsByteArrayAsync());

        var log = await _factory.WithHubAsync(db => db.AccessLog.SingleAsync());
        Assert.Equal(("Attachment", staffId, id.ToString()), (log.Section, log.StaffUserId, log.ResourceId));
    }

    [Fact]
    public async Task Only_real_images_get_a_preview_and_never_html_or_svg()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var png = await UploadOkAsync(staff, StaffUpload, Png, "schermata.png");
        var svg = await UploadOkAsync(staff, StaffUpload, "<svg onload=alert(1)>"u8.ToArray(), "trucco.png");

        var preview = await staff.GetAsync($"/api/v1/support/attachments/{png}?preview=true");
        Assert.Equal("image/png", preview.Content.Headers.ContentType!.MediaType);
        Assert.Contains("sandbox", preview.Headers.GetValues("Content-Security-Policy").Single());

        var disguised = await staff.GetAsync($"/api/v1/support/attachments/{svg}?preview=true");
        Assert.Equal("application/octet-stream", disguised.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Infected_or_unchecked_files_are_blocked_and_cannot_be_sent()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        _factory.Scanner.Result = AttachmentScanStatus.Infected;
        var infected = await UploadOkAsync(staff, StaffUpload, "X5O!P%@AP"u8.ToArray(), "virus.exe");
        _factory.Scanner.Result = AttachmentScanStatus.Failed;
        var unchecked_ = await UploadOkAsync(staff, StaffUpload, "dati"u8.ToArray(), "dati.zip");

        Assert.Equal(HttpStatusCode.Gone, (await staff.GetAsync($"/api/v1/support/attachments/{infected}")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await staff.GetAsync($"/api/v1/support/attachments/{unchecked_}")).StatusCode);
        Assert.False(File.Exists(Path.Combine(_factory.AttachmentsPath, $"{infected:N}.bin"))); // never kept on disk

        var visitor = await VisitorAsync();
        _factory.Scanner.Result = AttachmentScanStatus.Clean;
        var conversationId = (await Json(await visitor.PostAsJsonAsync("/api/support/v1/widget/conversations", new { body = "Ciao" })))
            .GetProperty("conversationId").GetInt64();
        var send = await staff.PostAsJsonAsync($"/api/v1/support/conversations/{conversationId}/messages",
            new { kind = "reply", body = "Ecco il file", attachmentIds = new[] { infected } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, send.StatusCode);
    }

    [Fact]
    public async Task Files_are_limited_to_25_MB_and_cannot_be_empty()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await UploadAsync(staff, StaffUpload, [], "vuoto.txt")).StatusCode);
        var tooBig = await UploadAsync(staff, StaffUpload, new byte[SupportAttachment.MaxBytes + 1], "grande.bin");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooBig.StatusCode);
        Assert.Empty(Directory.Exists(_factory.AttachmentsPath) ? Directory.GetFiles(_factory.AttachmentsPath) : []);
    }

    [Fact]
    public async Task Files_of_internal_notes_and_of_other_visitors_stay_hidden_from_the_widget()
    {
        var visitor = await VisitorAsync();
        var other = await VisitorAsync("altro@esempio.it");
        var conversationId = (await Json(await visitor.PostAsJsonAsync("/api/support/v1/widget/conversations", new { body = "Ciao" })))
            .GetProperty("conversationId").GetInt64();
        var (staff, _) = await StaffAsync("operatore@consulens.test");

        var noteFile = await UploadOkAsync(staff, StaffUpload, "riservato"u8.ToArray(), "appunti.txt");
        (await staff.PostAsJsonAsync($"/api/v1/support/conversations/{conversationId}/messages",
            new { kind = "note", body = "Solo per noi", attachmentIds = new[] { noteFile } })).EnsureSuccessStatusCode();
        var replyFile = await UploadOkAsync(staff, StaffUpload, "%PDF guida"u8.ToArray(), "guida.pdf");
        (await staff.PostAsJsonAsync($"/api/v1/support/conversations/{conversationId}/messages",
            new { kind = "reply", body = "Ecco la guida", attachmentIds = new[] { replyFile } })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{WidgetUpload}/{noteFile}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync($"{WidgetUpload}/{replyFile}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{WidgetUpload}/{replyFile}")).StatusCode);

        // Someone else's file cannot be attached to my message.
        var stranger = await UploadOkAsync(other, WidgetUpload, "x"u8.ToArray(), "x.txt");
        var steal = await visitor.PostAsJsonAsync($"/api/support/v1/widget/conversations/{conversationId}/messages",
            new { body = "Prendo il file", attachmentIds = new[] { stranger } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, steal.StatusCode);
    }

    [Fact]
    public async Task Files_never_sent_are_removed_after_a_day()
    {
        var visitor = await VisitorAsync();
        var id = await UploadOkAsync(visitor, WidgetUpload, "bozza"u8.ToArray(), "bozza.txt");
        var path = Path.Combine(_factory.AttachmentsPath, $"{id:N}.bin");
        Assert.True(File.Exists(path));

        _factory.Clock.Advance(TimeSpan.FromHours(23));
        Assert.Equal(0, await RemoveUnsentAsync());
        _factory.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await RemoveUnsentAsync());
        Assert.False(File.Exists(path));
    }

    private async Task<int> RemoveUnsentAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AttachmentService>().RemoveUnsentAsync(CancellationToken.None);
    }
}
