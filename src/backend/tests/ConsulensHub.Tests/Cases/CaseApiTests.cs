using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Modules.Search;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Cases;

/// <summary>Cases (Fase 3, REQ-PRA-001…011) through the API and the Worker jobs. All data is fictitious.</summary>
public sealed class CaseApiTests : IDisposable
{
    // Wednesday 16/12/2026 10:00 in Rome (office open): in the future, so cookies stay valid.
    private static readonly DateTimeOffset Open = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private const string PlatformKey = "chiave-della-piattaforma-solo-per-i-test";

    private readonly HubApiFactory _factory;
    public void Dispose() => _factory.Dispose();

    static CaseApiTests()
    {
        // The server keeps only the hash of the Platform key (API §7): the same value for every test, so setting it once is enough.
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PlatformKey)));
        Environment.SetEnvironmentVariable("PlatformInbound__KeyHashes__0", hash);
    }

    public CaseApiTests() : this(supportEnabled: false) { }

    private CaseApiTests(bool supportEnabled)
    {
        _factory = new HubApiFactory(supportEnabled);
        _factory.Clock.SetUtcNow(Open);
    }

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

    private async Task SeedCustomerAsync(int id = 101, int? advisorId = null)
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync()); // seed data (case types, office hours) as the migrations do
        await _factory.SeedPlatformAsync(p =>
        {
            p.Add(new PlatformCustomer { CustomerId = id, WordPressId = 9000 + id, FirstName = "Giulia", LastName = "De Santis", Email = $"cliente{id}@esempio.it" });
            if (advisorId is { } a) p.Add(new PlatformCustomerAdvisor { CustomerId = id, AdvisorId = a, AssignedAt = new DateTime(2026, 1, 15) });
        });
    }

    private async Task<MicroTeam> MicroTeamAsync(string name, Guid advisorStaffId, int advisorPlatformId) => await _factory.WithHubAsync(async db =>
    {
        var team = MicroTeam.Create(name, advisorStaffId, advisorPlatformId, Open);
        db.MicroTeams.Add(team);
        await db.SaveChangesAsync();
        return team;
    });

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static HttpRequestMessage WithIfMatch(HttpMethod method, string url, object body, int version)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return request;
    }

    private HttpClient PlatformClient(string? key = PlatformKey)
    {
        var client = _factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static object Event(Guid id, string kind, int customerId = 101, int taxYear = 2026) =>
        new { eventId = id, kind, customerId, taxYear, occurredAt = Open, data = new { } };

    private async Task<T> WithServiceAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    // ---------- types and manual creation ----------

    [Fact]
    public async Task The_two_types_of_D114_exist_with_their_stages()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var types = (await Json(await staff.GetAsync("/api/v1/case-types"))).EnumerateArray().ToList();

        var plus = types.Single(t => t.GetProperty("code").GetString() == CaseType.ServicePlusCode);
        Assert.Equal(["Presa in carico", "In lavorazione", "Evasa"], plus.GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        var tax = types.Single(t => t.GetProperty("code").GetString() == CaseType.TaxReturnCode);
        Assert.Equal(6, tax.GetProperty("stages").GetArrayLength());
        Assert.True(tax.GetProperty("stages")[5].GetProperty("isFinal").GetBoolean());
    }

    [Fact]
    public async Task A_tax_return_is_created_once_per_customer_and_year()
    {
        await SeedCustomerAsync();
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var body = new { customerId = 101, caseTypeId = CaseType.TaxReturnId, serviceName = "Dichiarazione dei redditi", taxYear = 2026 };

        var created = await staff.PostAsJsonAsync("/api/v1/cases", body);
        created.EnsureSuccessStatusCode();
        var json = await Json(created);
        Assert.Equal("Questionario firmato", json.GetProperty("stageName").GetString());
        Assert.Equal("Giulia De Santis", json.GetProperty("customer").GetProperty("name").GetString());
        Assert.StartsWith("PR-", json.GetProperty("number").GetString());

        Assert.Equal(HttpStatusCode.Conflict, (await staff.PostAsJsonAsync("/api/v1/cases", body)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await staff.PostAsJsonAsync("/api/v1/cases", new { customerId = 101, caseTypeId = CaseType.TaxReturnId, serviceName = "Dichiarazione" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await staff.PostAsJsonAsync("/api/v1/cases", new { customerId = 999, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione" })).StatusCode);
        // The return of the following year is another case.
        (await staff.PostAsJsonAsync("/api/v1/cases", body with { taxYear = 2027 })).EnsureSuccessStatusCode();
        Assert.Equal(1, await _factory.WithHubAsync(db => db.PlatformSyncOutbox.CountAsync(m => m.Kind == PlatformSyncDispatcher.CaseStatusChanged
            && m.PayloadJson.Contains("\"taxYear\":2026"))));
    }

    [Fact]
    public async Task Cases_are_found_by_the_global_search_by_customer_service_and_number()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        await SeedCustomerAsync();
        await _factory.WithHubAsync(async db =>
        {
            db.SearchIndex.Add(SearchIndexEntry.Create(SearchService.CustomerType, "101", "Giulia De Santis", "cliente101@esempio.it",
                SearchService.BuildSearchText("Giulia", "De Santis", "cliente101@esempio.it"), Open));
            return await db.SaveChangesAsync();
        });
        var id = (await Json(await staff.PostAsJsonAsync("/api/v1/cases", new { customerId = 101, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione cartella" })))
            .GetProperty("id").GetInt64();

        async Task<string[]> Practices(string q) => (await Json(await staff.GetAsync($"/api/v1/search?q={Uri.EscapeDataString(q)}")))
            .GetProperty("groups").EnumerateArray().Where(g => g.GetProperty("type").GetString() == "practice")
            .SelectMany(g => g.GetProperty("items").EnumerateArray()).Select(i => i.GetProperty("url").GetString()!).ToArray();

        Assert.Equal([$"/pratiche/{id}"], await Practices("de santis rateizzazione"));
        Assert.Equal([$"/pratiche/{id}"], await Practices($"PR-{id}"));
        Assert.Empty(await Practices("de santis apertura"));
    }

    [Fact]
    public async Task Case_and_task_attachments_are_checked_listed_downloaded_with_access_log_and_removed()
    {
        await SeedCustomerAsync();
        var (staff, me) = await StaffAsync("operatore@consulens.test");
        var caseId = (await Json(await staff.PostAsJsonAsync("/api/v1/cases",
            new { customerId = 101, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione cartella" }))).GetProperty("id").GetInt64();
        static MultipartFormDataContent File(string name, byte[] bytes) => new() { { new ByteArrayContent(bytes), "file", name } };
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };

        var uploaded = await staff.PostAsync($"/api/v1/cases/{caseId}/attachments", File("../cartella esattoriale.png", png));
        Assert.True(uploaded.IsSuccessStatusCode, await uploaded.Content.ReadAsStringAsync());
        var file = await Json(uploaded);
        var id = file.GetProperty("id").GetGuid();
        Assert.Equal("cartella esattoriale.png", file.GetProperty("fileName").GetString());
        Assert.True(file.GetProperty("isImage").GetBoolean());

        _factory.Scanner.Result = Core.Modules.Support.AttachmentScanStatus.Infected;
        var infected = await Json(await staff.PostAsync($"/api/v1/cases/{caseId}/attachments", File("virus.exe", [1, 2, 3])));
        _factory.Scanner.Result = Core.Modules.Support.AttachmentScanStatus.Clean;
        Assert.Equal(HttpStatusCode.Gone, (await staff.GetAsync($"/api/v1/work-attachments/{infected.GetProperty("id").GetGuid()}")).StatusCode);

        Assert.Equal(2, (await Json(await staff.GetAsync($"/api/v1/cases/{caseId}/attachments"))).GetArrayLength());
        var download = await staff.GetAsync($"/api/v1/work-attachments/{id}");
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(png, await download.Content.ReadAsByteArrayAsync());
        Assert.True(await _factory.WithHubAsync(db => db.AccessLog.AnyAsync(a => a.StaffUserId == me && a.Section == "WorkAttachment")));

        Assert.Equal(HttpStatusCode.NoContent, (await staff.DeleteAsync($"/api/v1/work-attachments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/v1/work-attachments/{id}")).StatusCode);
        Assert.Equal(1, (await Json(await staff.GetAsync($"/api/v1/cases/{caseId}/attachments"))).GetArrayLength());
        var kinds = (await Json(await staff.GetAsync($"/api/v1/cases/{caseId}/events"))).GetProperty("items").EnumerateArray()
            .Select(e => e.GetProperty("kind").GetString()).ToList();
        Assert.Contains("AttachmentAdded", kinds);
        Assert.Contains("AttachmentRemoved", kinds);

        var createdTask = await staff.PostAsJsonAsync("/api/v1/tasks", new { title = "Chiedere l'estratto di ruolo", caseId, assigneeStaffUserId = me });
        Assert.True(createdTask.IsSuccessStatusCode, await createdTask.Content.ReadAsStringAsync());
        var taskId = (await Json(createdTask)).GetProperty("task").GetProperty("id").GetInt64();
        (await staff.PostAsync($"/api/v1/tasks/{taskId}/attachments", File("estratto.pdf", [37, 80, 68, 70]))).EnsureSuccessStatusCode();
        Assert.Equal(1, (await Json(await staff.GetAsync($"/api/v1/tasks/{taskId}/attachments"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsync("/api/v1/tasks/999999/attachments", File("x.txt", [1]))).StatusCode);
    }

    [Fact]
    public async Task Stages_move_with_if_match_the_final_one_closes_and_leaving_it_reopens()
    {
        await SeedCustomerAsync();
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var created = await Json(await staff.PostAsJsonAsync("/api/v1/cases",
            new { customerId = 101, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione cartella" }));
        var id = created.GetProperty("id").GetInt64();
        var stages = (await Json(await staff.GetAsync($"/api/v1/cases/{id}"))).GetProperty("stages").EnumerateArray()
            .Select(s => s.GetProperty("id").GetGuid()).ToList();

        var noVersion = await staff.PostAsJsonAsync($"/api/v1/cases/{id}/stage", new { stageId = stages[1] });
        Assert.Equal(HttpStatusCode.PreconditionRequired, noVersion.StatusCode);

        var moved = await staff.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/cases/{id}/stage", new { stageId = stages[2], note = "Inviata al cliente" }, 1));
        moved.EnsureSuccessStatusCode();
        var closed = await Json(moved);
        Assert.NotEqual(JsonValueKind.Null, closed.GetProperty("closedAt").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, closed.GetProperty("startedAt").ValueKind);
        Assert.Equal(HttpStatusCode.PreconditionFailed,
            (await staff.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/cases/{id}/stage", new { stageId = stages[1] }, 1))).StatusCode);

        var reopened = await Json(await staff.SendAsync(WithIfMatch(HttpMethod.Post, $"/api/v1/cases/{id}/stage", new { stageId = stages[1] },
            closed.GetProperty("version").GetInt32())));
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("closedAt").ValueKind);

        var notes = await Json(await staff.GetAsync($"/api/v1/cases/{id}/notes"));
        Assert.Equal("Inviata al cliente", Assert.Single(notes.EnumerateArray()).GetProperty("body").GetString());
        var events = (await Json(await staff.GetAsync($"/api/v1/cases/{id}/events"))).GetProperty("items").EnumerateArray()
            .Select(e => e.GetProperty("kind").GetString()).ToList();
        Assert.Equal(["StageChanged", "StageChanged", "Created"], events);
        Assert.Equal(1, await _factory.WithHubAsync(db => db.AccessLog.CountAsync(a => a.Section == "Case" && a.CustomerId == 101)));
        Assert.Equal(2, await _factory.WithHubAsync(db => db.AuditLog.CountAsync(a => a.Action == "case.stage_changed")));
    }

    [Fact]
    public async Task The_board_has_the_stages_of_the_type_and_mine_follows_the_micro_team()
    {
        var (staff, staffId) = await StaffAsync("commercialista@consulens.test");
        await SeedCustomerAsync(101, advisorId: 7);
        await SeedCustomerAsync(102);
        var team = await MicroTeamAsync("Team Conti", staffId, 7);
        foreach (var customer in new[] { 101, 102 })
            (await staff.PostAsJsonAsync("/api/v1/cases", new { customerId = customer, caseTypeId = CaseType.ServicePlusId, serviceName = "Apertura P.IVA" }))
                .EnsureSuccessStatusCode();

        var board = await Json(await staff.GetAsync($"/api/v1/cases/board?typeId={CaseType.ServicePlusId}"));
        var columns = board.GetProperty("columns").EnumerateArray().ToList();
        Assert.Equal(3, columns.Count);
        Assert.Equal(2, columns[0].GetProperty("cases").GetArrayLength());
        Assert.Equal("Ok", columns[0].GetProperty("cases")[0].GetProperty("sla").GetProperty("state").GetString());

        var mine = await Json(await staff.GetAsync($"/api/v1/cases/board?typeId={CaseType.ServicePlusId}&mine=true"));
        var only = Assert.Single(mine.GetProperty("columns")[0].GetProperty("cases").EnumerateArray());
        Assert.Equal(team.Id, only.GetProperty("microTeam").GetProperty("id").GetGuid());
        Assert.Equal(101, only.GetProperty("customer").GetProperty("customerId").GetInt32());
    }

    // ---------- configuration ----------

    [Fact]
    public async Task Only_a_super_administrator_configures_stages_and_products()
    {
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true);
        var product = new { wooProductId = 77, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione cartella" };
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync("/api/v1/case-products", product)).StatusCode);
        (await admin.PostAsJsonAsync("/api/v1/case-products", product)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/case-products", product)).StatusCode);

        var type = (await Json(await admin.GetAsync("/api/v1/case-types"))).EnumerateArray().Single(t => t.GetProperty("code").GetString() == "ServicePlus");
        var stages = type.GetProperty("stages").EnumerateArray().ToList();
        var noFinalLast = new object[]
        {
            new { id = stages[2].GetProperty("id").GetGuid(), name = "Evasa", isFinal = true, waitingOnCustomer = false },
            new { id = stages[0].GetProperty("id").GetGuid(), name = "Presa in carico", isFinal = false, waitingOnCustomer = false },
        };
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"/api/v1/case-types/{CaseType.ServicePlusId}/stages", noFinalLast, type.GetProperty("version").GetInt32()))).StatusCode);

        var withWaiting = new object[]
        {
            new { id = stages[0].GetProperty("id").GetGuid(), name = "Presa in carico", isFinal = false, waitingOnCustomer = false },
            new { id = (Guid?)null, name = "In attesa dei documenti", isFinal = false, waitingOnCustomer = true },
            new { id = stages[1].GetProperty("id").GetGuid(), name = "In lavorazione", isFinal = false, waitingOnCustomer = false },
            new { id = stages[2].GetProperty("id").GetGuid(), name = "Evasa", isFinal = true, waitingOnCustomer = false },
        };
        var saved = await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"/api/v1/case-types/{CaseType.ServicePlusId}/stages", withWaiting, type.GetProperty("version").GetInt32()));
        saved.EnsureSuccessStatusCode();
        Assert.Equal("In attesa dei documenti", (await Json(saved)).GetProperty("stages")[1].GetProperty("name").GetString());
    }

    // ---------- events from the Platform (API §7) ----------

    [Fact]
    public async Task Platform_events_need_the_key_and_are_applied_once_and_only_forward()
    {
        await SeedCustomerAsync();
        var signed = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await PlatformClient(null).PostAsJsonAsync("/api/platform/v1/events", Event(signed, PlatformEventKinds.QuestionnaireSigned))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PlatformClient("chiave-sbagliata").PostAsJsonAsync("/api/platform/v1/events", Event(signed, PlatformEventKinds.QuestionnaireSigned))).StatusCode);

        var platform = PlatformClient();
        var first = await platform.PostAsJsonAsync("/api/platform/v1/events", Event(signed, PlatformEventKinds.QuestionnaireSigned));
        Assert.True(first.StatusCode == HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync());
        var caseId = (await Json(first)).GetProperty("caseId").GetInt64();
        var again = await Json(await platform.PostAsJsonAsync("/api/platform/v1/events", Event(signed, PlatformEventKinds.QuestionnaireSigned)));
        Assert.Equal(caseId, again.GetProperty("caseId").GetInt64());
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Set<Case>().CountAsync()));

        var delegation = await Json(await platform.PostAsJsonAsync("/api/platform/v1/events", Event(Guid.NewGuid(), PlatformEventKinds.DelegationSigned)));
        Assert.Equal("Applied", delegation.GetProperty("outcome").GetString());
        // A late copy of the questionnaire (another event id) does not move the case back.
        var late = await Json(await platform.PostAsJsonAsync("/api/platform/v1/events", Event(Guid.NewGuid(), PlatformEventKinds.QuestionnaireSigned)));
        Assert.Equal("Ignored", late.GetProperty("outcome").GetString());

        var c = await _factory.WithHubAsync(db => db.Set<Case>().SingleAsync());
        var stage = await _factory.WithHubAsync(db => db.Set<CaseStage>().SingleAsync(s => s.Id == c.StageId));
        Assert.Equal("Delega firmata", stage.Name);
        Assert.Equal(CaseSource.Platform, c.Source);
        Assert.Equal(2, await _factory.WithHubAsync(db => db.PlatformSyncOutbox.CountAsync(m => m.Kind == PlatformSyncDispatcher.CaseStatusChanged)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await platform.PostAsJsonAsync("/api/platform/v1/events", Event(Guid.NewGuid(), PlatformEventKinds.DelegationSigned, customerId: 999))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await platform.PostAsJsonAsync("/api/platform/v1/events", Event(Guid.NewGuid(), "SomethingElse"))).StatusCode);
        var big = new StringContent($"{{\"eventId\":\"{Guid.NewGuid()}\",\"kind\":\"x\",\"customerId\":101,\"data\":\"{new string('a', 17_000)}\"}}",
            Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await platform.PostAsync("/api/platform/v1/events", big)).StatusCode);
    }

    [Fact]
    public async Task The_first_event_of_a_customer_and_year_creates_the_case_whatever_its_kind()
    {
        await SeedCustomerAsync();
        var result = await Json(await PlatformClient().PostAsJsonAsync("/api/platform/v1/events", Event(Guid.NewGuid(), PlatformEventKinds.DelegationSigned)));
        Assert.Equal("Applied", result.GetProperty("outcome").GetString());
        var c = await _factory.WithHubAsync(db => db.Set<Case>().SingleAsync());
        Assert.Equal("Delega firmata", await _factory.WithHubAsync(db => db.Set<CaseStage>().Where(s => s.Id == c.StageId).Select(s => s.Name).SingleAsync()));
        Assert.NotNull(c.StartedAt);
    }

    // ---------- Worker jobs ----------

    [Fact]
    public async Task A_paid_order_line_of_a_matched_product_opens_one_case_whatever_the_number_of_reads()
    {
        await SeedCustomerAsync();
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true);
        (await admin.PostAsJsonAsync("/api/v1/case-products", new { wooProductId = 77, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione cartella" }))
            .EnsureSuccessStatusCode();
        await _factory.SeedPlatformAsync(p =>
        {
            p.Add(new PlatformOrder { OrderId = 500, Number = "5000", CustomerId = 101, CreatedAt = Open.UtcDateTime.AddHours(-2), PaidAt = Open.UtcDateTime.AddHours(-1), Status = "processing", Total = 99 });
            p.Add(new PlatformOrderLine { OrderLineId = 900, OrderId = 500, ProductId = 77, Name = "Rateizzazione", Quantity = 1, Total = 99 });
            p.Add(new PlatformOrderLine { OrderLineId = 901, OrderId = 500, ProductId = 12, Name = "Abbonamento", Quantity = 1, Total = 0 });
            p.Add(new PlatformOrder { OrderId = 501, CustomerId = 101, CreatedAt = Open.UtcDateTime.AddHours(-2), PaidAt = Open.UtcDateTime.AddHours(-1), Status = "pending", Total = 99 });
            p.Add(new PlatformOrderLine { OrderLineId = 902, OrderId = 501, ProductId = 77, Name = "Rateizzazione", Quantity = 1, Total = 99 });
        });

        var first = await WithServiceAsync(sp => sp.GetRequiredService<CaseOrderImporter>().RunAsync(CancellationToken.None));
        var second = await WithServiceAsync(sp => sp.GetRequiredService<CaseOrderImporter>().RunAsync(CancellationToken.None));

        Assert.Equal(1, first.Created);
        Assert.Equal(0, second.Created);
        var c = await _factory.WithHubAsync(db => db.Set<Case>().SingleAsync());
        Assert.Equal("order-line:900", c.SourceKey);
        Assert.Equal("Rateizzazione cartella", c.ServiceName);
        var candidates = await Json(await admin.GetAsync("/api/v1/case-products/candidates"));
        Assert.Equal(12, Assert.Single(candidates.EnumerateArray()).GetProperty("wooProductId").GetInt32());
    }

    [Fact]
    public async Task When_the_customer_changes_advisor_open_cases_move_to_the_new_micro_team_with_one_notification()
    {
        var (staff, oldAdvisor) = await StaffAsync("vecchio@consulens.test");
        var newAdvisor = (await _factory.AddStaffAsync("nuovo@consulens.test", displayName: "Nuovo Commercialista")).Id;
        await SeedCustomerAsync(101, advisorId: 7);
        var oldTeam = await MicroTeamAsync("Team Vecchio", oldAdvisor, 7);
        var newTeam = await MicroTeamAsync("Team Nuovo", newAdvisor, 8);
        foreach (var service in new[] { "Rateizzazione", "Apertura P.IVA" })
            (await staff.PostAsJsonAsync("/api/v1/cases", new { customerId = 101, caseTypeId = CaseType.ServicePlusId, serviceName = service })).EnsureSuccessStatusCode();
        Assert.Equal(2, await _factory.WithHubAsync(db => db.Set<Case>().CountAsync(c => c.MicroTeamId == oldTeam.Id)));

        await _factory.SeedPlatformAsync(p => p.Remove(new PlatformCustomerAdvisor { CustomerId = 101, AdvisorId = 7 }));
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomerAdvisor { CustomerId = 101, AdvisorId = 8, AssignedAt = new DateTime(2026, 12, 15) }));
        var moved = await WithServiceAsync(sp => sp.GetRequiredService<CaseService>().FollowAdvisorChangesAsync(CancellationToken.None));
        var again = await WithServiceAsync(sp => sp.GetRequiredService<CaseService>().FollowAdvisorChangesAsync(CancellationToken.None));

        Assert.Equal(2, moved);
        Assert.Equal(0, again);
        Assert.Equal(2, await _factory.WithHubAsync(db => db.Set<Case>().CountAsync(c => c.MicroTeamId == newTeam.Id)));
        var notification = await _factory.WithHubAsync(db => db.Notifications.SingleAsync(n => n.Kind == NotificationKind.CasesReassigned));
        Assert.Equal(newAdvisor, notification.RecipientStaffUserId);
        Assert.Equal("2 pratiche sono passate al micro team Team Nuovo", notification.Title);
    }

    [Fact]
    public async Task A_case_not_taken_in_charge_in_two_working_days_is_notified_once()
    {
        await SeedCustomerAsync();
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var admin = await _factory.AddStaffAsync("admin@consulens.test", isSuperAdmin: true);
        (await staff.PostAsJsonAsync("/api/v1/cases", new { customerId = 101, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione" })).EnsureSuccessStatusCode();

        // Friday at 9:30: Wednesday from 10:00 and Thursday count, just under two working days.
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 18, 8, 30, 0, TimeSpan.Zero));
        Assert.Equal(0, await WithServiceAsync(sp => sp.GetRequiredService<CaseService>().AlertSlaAsync(CancellationToken.None)));
        // Monday at 12:00: the weekend does not count, but the target has passed.
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 21, 11, 0, 0, TimeSpan.Zero));
        Assert.Equal(1, await WithServiceAsync(sp => sp.GetRequiredService<CaseService>().AlertSlaAsync(CancellationToken.None)));
        Assert.Equal(0, await WithServiceAsync(sp => sp.GetRequiredService<CaseService>().AlertSlaAsync(CancellationToken.None)));

        var n = await _factory.WithHubAsync(db => db.Notifications.SingleAsync(x => x.Kind == NotificationKind.CaseStartLate));
        Assert.Equal(admin.Id, n.RecipientStaffUserId); // no micro team: the Super Administrators
    }

    // ---------- tickets ----------

    [Fact]
    public async Task A_ticket_of_the_customer_is_linked_to_the_case_and_shown_in_its_detail()
    {
        using var withSupport = new CaseApiTests(supportEnabled: true);
        await withSupport.LinkScenarioAsync();
    }

    private async Task LinkScenarioAsync()
    {
        await SeedCustomerAsync();
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var (staff, _) = await StaffAsync("operatore@consulens.test");
        var caseId = (await Json(await staff.PostAsJsonAsync("/api/v1/cases",
            new { customerId = 101, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione cartella" }))).GetProperty("id").GetInt64();

        var visitor = _factory.CreateClient();
        var session = await visitor.PostAsJsonAsync("/api/support/v1/widget/sessions/visitor",
            new { name = "Giulia De Santis", email = "cliente101@esempio.it", consent = true, consentTextVersion = "2026-12", website = "" });
        session.EnsureSuccessStatusCode();
        visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await Json(session)).GetProperty("token").GetString());
        var conversation = (await Json(await visitor.PostAsJsonAsync("/api/support/v1/widget/conversations",
            new { body = "A che punto è la rateizzazione?", clientMessageId = Guid.NewGuid().ToString() }))).GetProperty("conversationId").GetInt64();

        var options = await Json(await staff.GetAsync($"/api/v1/support/conversations/{conversation}/link-options?type=Case"));
        var option = Assert.Single(options.EnumerateArray());
        Assert.Equal(caseId.ToString(), option.GetProperty("targetId").GetString());
        (await staff.PostAsJsonAsync($"/api/v1/support/conversations/{conversation}/links", new { targetType = "Case", targetId = caseId.ToString() }))
            .EnsureSuccessStatusCode();

        var detail = await Json(await staff.GetAsync($"/api/v1/cases/{caseId}"));
        Assert.Equal(conversation, Assert.Single(detail.GetProperty("conversations").EnumerateArray()).GetProperty("conversationId").GetInt64());
        var events = (await Json(await staff.GetAsync($"/api/v1/cases/{caseId}/events"))).GetProperty("items").EnumerateArray();
        Assert.Contains(events, e => e.GetProperty("kind").GetString() == "Linked");
    }
}
