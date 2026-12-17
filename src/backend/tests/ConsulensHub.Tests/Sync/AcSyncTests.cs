using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Sync;
using ConsulensHub.Core.Persistence;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Sync;

/// <summary>The alignment with ActiveCampaign (D-159, REQ-SYN-002/003): new, changed and deleted items, with the rules of the import. Fictitious data.</summary>
public sealed class AcSyncTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);

    public AcSyncTests() => _factory.Clock.SetUtcNow(Now);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Deals_cases_and_notes_follow_ActiveCampaign()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var seller = await _factory.AddStaffAsync("vendite@consulens.test", displayName: "Vera Vendite");
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 601, WordPressId = 9601, FirstName = "Anna", LastName = "Verdi", Email = "anna@esempio.it" }));
        var ac = _factory.AcReader;
        var yesterday = Now.AddDays(-1).ToString("O");
        ac.Set("users", new { id = "2", email = "Vendite@consulens.test" });
        ac.Set("dealGroups", new { id = "1", title = "REGIME SEMPLIFICATO" }, new { id = "2", title = "SERVIZI PLUS" });
        ac.Set("dealStages", new { id = "12", title = "IN CONTATTO" }, new { id = "14", title = "➔ CAMBIO COMMERCIALISTA IN CORSO" },
            new { id = "15", title = "✔ CAMBIO COMMERCIALISTA EFFETTUATO" }, new { id = "21", title = "IN LAVORAZIONE" }, new { id = "22", title = "PRESA IN CARICO" });
        ac.Set("contacts", new { id = "101", email = "anna@esempio.it", firstName = "Anna", lastName = "Verdi", cdate = yesterday, udate = yesterday },
            new { id = "102", email = "lead@esempio.it", firstName = "Luca", cdate = yesterday, udate = yesterday });
        ac.Set("contactLists", new { id = "1", contact = "102", list = "1", status = "2", udate = yesterday });
        object Deal(string id, string group, string stage, string status, string contact, string mdate, string title = "Offerta") =>
            new { id, title, value = "29700", status, group, stage, owner = "2", contact, cdate = yesterday, mdate };
        ac.Set("deals", Deal("1001", "1", "14", "0", "101", yesterday), Deal("1002", "1", "12", "0", "102", yesterday),
            Deal("1005", "2", "22", "0", "101", yesterday, "Rateizzazione cartella"));
        object Note(string id, string reltype, string relid, string note, string cdate) => new { id, reltype, relid, userid = "2", cdate, mdate = cdate, note };
        ac.Set("notes", Note("1", "Deal", "1001", "Ha firmato", yesterday), Note("2", "Deal", "1005", "Documenti ricevuti", yesterday),
            Note("3", "Subscriber", "102", "Richiamare", yesterday), Note("4", "Subscriber", "101", "Cliente storico", yesterday));

        // First, full run: everything arrives as in the import.
        var first = await RunAsync(SyncKind.Full, null);
        Assert.True(first.Created >= 9);
        await _factory.WithHubAsync(async db =>
        {
            var contacts = await db.Set<CrmContact>().AsNoTracking().ToDictionaryAsync(c => c.Email);
            Assert.Equal(601, contacts["anna@esempio.it"].CustomerId);
            Assert.NotNull(contacts["lead@esempio.it"].UnsubscribedAt);
            var opps = await db.Set<Opportunity>().AsNoTracking().ToDictionaryAsync(o => o.AcDealId!.Value);
            Assert.Equal(OpportunityStage.Won, opps[1001].Stage);
            Assert.Equal((OpportunityStage.InContact, seller.Id), (opps[1002].Stage, opps[1002].OwnerStaffUserId));
            Assert.Equal("Cambio commercialista", await StageName(db, opps[1001].ActivationCaseId!.Value));
            // D-162: a sale of the semplificato opens its activation on that board.
            Assert.Equal(CaseType.ActivationSemplificatoId, (await db.Set<Case>().SingleAsync(c => c.Id == opps[1001].ActivationCaseId)).CaseTypeId);
            Assert.Equal("Presa in carico", await StageName(db, (await db.Set<Case>().SingleAsync(c => c.SourceKey == "ac-deal:1005")).Id));
            Assert.Equal(2, await db.Set<CrmNote>().CountAsync());
            Assert.Equal(1, await db.Set<CaseNote>().CountAsync());
            Assert.Equal(1, await db.Set<CustomerNote>().CountAsync(n => n.CustomerId == 601));
            return true;
        });

        // Then AC changes: the activation and the service move on, a sale is lost, a note is added, edited and deleted.
        _factory.Clock.SetUtcNow(Now.AddHours(2));
        var later = Now.AddHours(1).ToString("O");
        ac.Set("deals", Deal("1001", "1", "15", "0", "101", later), Deal("1002", "1", "12", "2", "102", later),
            Deal("1005", "2", "21", "0", "101", later, "Rateizzazione cartella"));
        ac.Set("notes", Note("1", "Deal", "1001", "Ha firmato l'incarico", yesterday), Note("2", "Deal", "1005", "Documenti ricevuti", yesterday),
            Note("4", "Subscriber", "101", "Cliente storico", yesterday), Note("5", "Deal", "1002", "Non interessato", later));

        var again = await RunAsync(SyncKind.Incremental, Now);
        Assert.Equal(0, again.Removed);
        await _factory.WithHubAsync(async db =>
        {
            var opps = await db.Set<Opportunity>().AsNoTracking().ToDictionaryAsync(o => o.AcDealId!.Value);
            Assert.Equal("Operativo", await StageName(db, opps[1001].ActivationCaseId!.Value));
            Assert.Equal((OpportunityStage.Lost, LostReason.Other), (opps[1002].Stage, opps[1002].LostReason));
            Assert.Equal("In lavorazione", await StageName(db, (await db.Set<Case>().SingleAsync(c => c.SourceKey == "ac-deal:1005")).Id));
            Assert.True(await db.Set<CrmNote>().AnyAsync(n => n.AcNoteId == 5 && n.OpportunityId == opps[1002].Id));
            Assert.True(await db.Set<CaseEvent>().AnyAsync(e => e.Detail == "Aggiornata da ActiveCampaign"));
            return true;
        });

        // The nightly full run sees the edited and the deleted note; running it again changes nothing.
        await RunAsync(SyncKind.Full, null);
        var quiet = await RunAsync(SyncKind.Full, null);
        Assert.Equal((0, 0, 0), (quiet.Created, quiet.Updated, quiet.Removed));
        await _factory.WithHubAsync(async db =>
        {
            Assert.Equal("Ha firmato l'incarico", (await db.Set<CrmNote>().SingleAsync(n => n.AcNoteId == 1)).Body);
            Assert.NotNull((await db.Set<CrmNote>().SingleAsync(n => n.AcNoteId == 3)).SourceRemovedAt);
            Assert.Null((await db.Set<CrmNote>().SingleAsync(n => n.AcNoteId == 5)).SourceRemovedAt);
            return true;
        });
        Assert.All(ac.Calls, c => Assert.DoesNotContain("api_token", c, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<SyncCounts> RunAsync(SyncKind kind, DateTimeOffset? since)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AcSyncService>().RunAsync(kind, since, default);
    }

    private static async Task<string> StageName(HubDbContext db, long caseId)
    {
        var stageId = await db.Set<Case>().Where(c => c.Id == caseId).Select(c => c.StageId).SingleAsync();
        return await db.Set<CaseStage>().Where(s => s.Id == stageId).Select(s => s.Name).SingleAsync();
    }
}
