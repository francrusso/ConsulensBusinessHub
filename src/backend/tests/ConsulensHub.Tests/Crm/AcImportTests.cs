using System.Text.Json;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Crm.Import;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Persistence;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Crm;

/// <summary>The ActiveCampaign import (D-124): rules of the pipelines, notes, idempotency, dry run. All data is fictitious.</summary>
public sealed class AcImportTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);
    private readonly string _folder = Directory.CreateTempSubdirectory("ac-import-test-").FullName;

    public AcImportTests() => _factory.Clock.SetUtcNow(Now);

    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("REGIME FORFETTARIO", AcPipelineKind.Regime, TaxRegime.Forfettario, null)]
    [InlineData("FORFETTARIO | ROSSI MARIO", AcPipelineKind.Regime, TaxRegime.Forfettario, null)]
    [InlineData("FORFETTARIO TEST IT (2)", AcPipelineKind.Excluded, null, null)]
    [InlineData("REGIME SEMPLIFICATO", AcPipelineKind.Regime, TaxRegime.Semplificato, null)]
    [InlineData("TEAM ALFONSO [SERVIZI PLUS]", AcPipelineKind.ServicePlus, null, null)]
    [InlineData("DICHIARAZIONE DEI REDDITI 2026 (redditi 2025)", AcPipelineKind.TaxReturn, null, 2025)]
    [InlineData("Credito di Imposta \"Investimenti Mezzogiorno\"", AcPipelineKind.Excluded, null, null)]
    [InlineData("AFFILIATI OFFLINE", AcPipelineKind.Excluded, null, null)]
    public void Pipelines_are_classified_as_decided(string title, AcPipelineKind kind, TaxRegime? regime, int? year)
    {
        Assert.Equal((kind, regime, year), AcImportMap.Classify(title));
    }

    [Fact]
    public void Stages_values_and_note_text_follow_the_rules()
    {
        Assert.Equal("Operativo", AcImportMap.RegimeStage("✔ CAMBIO COMMERCIALISTA EFFETTUATO")!.ActivationStage);
        Assert.Equal("Deleghe", AcImportMap.RegimeStage("➔ PARTITA IVA APERTA [DELEGHE]")!.ActivationStage);
        Assert.Equal(OpportunityStage.InContact, AcImportMap.RegimeStage("Follow Up")!.OpenStage);
        Assert.Null(AcImportMap.RegimeStage("NO SHOW"));
        Assert.True(AcImportMap.SameStage("DICHIARAZIONE EVASA", "Evasa"));
        Assert.True(AcImportMap.SameStage("➔ APERTURA PARTITA IVA IN CORSO", "Apertura P.IVA") is false);
        Assert.Equal(297m, AcImportMap.Value("29700"));
        Assert.Null(AcImportMap.Value("0"));
        Assert.Equal("Prima riga\nSeconda & terza", AcImportMap.NoteText("Prima riga<br>Seconda &amp; terza"));
    }

    [Fact]
    public async Task Contacts_deals_and_notes_are_imported_once_and_a_dry_run_writes_nothing()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var seller = await _factory.AddStaffAsync("vendite@consulens.test", displayName: "Vera Vendite");
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 601, WordPressId = 9601, FirstName = "Anna", LastName = "Verdi", Email = "anna@esempio.it" }));
        var csv = WriteFixture();

        var dry = await ImportAsync(csv, dryRun: true);
        Assert.Equal(3, dry.Counts["Contatti da creare"]);
        Assert.Equal(1, dry.Skipped["Contatti senza email valida"]);
        Assert.Equal(0, await Db(db => db.Set<CrmContact>().CountAsync()));

        var report = await ImportAsync(csv, dryRun: false);
        Assert.Equal(3, report.Counts["Contatti creati"]);
        Assert.Equal(1, report.Skipped["Pipeline esclusa: Credito di Imposta \"Investimenti Mezzogiorno\""]);
        Assert.Equal(1, report.Counts["Attivazioni aperte"]);

        await _factory.WithHubAsync(async db =>
        {
            var contacts = await db.Set<CrmContact>().AsNoTracking().ToDictionaryAsync(c => c.Email);
            Assert.Equal(601, contacts["anna@esempio.it"].CustomerId);
            Assert.Equal(101, contacts["anna@esempio.it"].AcContactId);
            Assert.NotNull(contacts["lead@esempio.it"].UnsubscribedAt);

            var opps = await db.Set<Opportunity>().AsNoTracking().ToDictionaryAsync(o => o.AcDealId!.Value);
            Assert.Equal(5, opps.Count);
            Assert.Equal(OpportunityStage.Won, opps[1001].Stage);
            Assert.Equal(seller.Id, opps[1001].OwnerStaffUserId);
            Assert.Equal(297m, opps[1001].Value);
            Assert.Equal(OpportunityStage.InContact, opps[1002].Stage);
            Assert.Equal((OpportunityStage.Lost, LostReason.NoAnswer), (opps[1003].Stage, opps[1003].LostReason));
            Assert.Equal(OpportunityStage.Won, opps[1004].Stage); // paid, activation not continued (D-124)
            Assert.Null(opps[1004].ActivationCaseId);
            Assert.Equal((OpportunityStage.Lost, LostReason.Other), (opps[1008].Stage, opps[1008].LostReason));

            var activation = await db.Set<Case>().AsNoTracking().SingleAsync(c => c.Id == opps[1001].ActivationCaseId);
            Assert.Equal("Cambio commercialista", await StageName(db, activation.StageId));
            Assert.Equal(601, activation.CustomerId);

            var plus = await db.Set<Case>().AsNoTracking().SingleAsync(c => c.SourceKey == "ac-deal:1005");
            Assert.Equal(("Rateizzazione cartella", "In lavorazione"), (plus.ServiceName, await StageName(db, plus.StageId)));
            Assert.Equal(new DateTimeOffset(2026, 3, 2, 15, 0, 0, TimeSpan.Zero), plus.OpenedAt);
            var tax = await db.Set<Case>().AsNoTracking().SingleAsync(c => c.SourceKey == "ac-deal:1006");
            Assert.Equal(2025, tax.TaxYear);
            Assert.NotNull(tax.ClosedAt);

            var crmNotes = await db.Set<CrmNote>().AsNoTracking().ToListAsync();
            Assert.Equal(2, crmNotes.Count);
            Assert.Equal(seller.Id, crmNotes.Single(n => n.OpportunityId == opps[1001].Id).AuthorStaffUserId);
            Assert.Null(crmNotes.Single(n => n.OpportunityId == null).AuthorStaffUserId);
            Assert.Equal("Prima riga\nSeconda & terza", (await db.Set<CaseNote>().AsNoTracking().SingleAsync()).Body);
            Assert.Equal(2, await db.Set<CustomerNote>().CountAsync(n => n.CustomerId == 601 && n.Source == NoteSource.ActiveCampaign));
            return true;
        });

        // Again: nothing new; and the Worker does not open a first-stage activation for the imported sale without one.
        var again = await ImportAsync(csv, dryRun: false);
        Assert.Equal(3, again.Counts["Contatti già nel Hub"]);
        Assert.Equal(5, again.Counts["Opportunità già importate"]);
        using (var scope = _factory.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<CrmService>().MatchCustomersAsync(default);
        await _factory.WithHubAsync(async db =>
        {
            Assert.Equal(3, await db.Set<CrmContact>().CountAsync());
            Assert.Equal(5, await db.Set<Opportunity>().CountAsync());
            Assert.Equal(3, await db.Set<Case>().CountAsync());
            Assert.Equal(2, await db.Set<CrmNote>().CountAsync());
            Assert.Equal(1, await db.Set<CaseNote>().CountAsync());
            Assert.Equal(2, await db.Set<CustomerNote>().CountAsync());
            return true;
        });
    }

    private async Task<AcImportReport> ImportAsync(string csv, bool dryRun)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AcImportService>().ImportAsync(_folder, csv, dryRun, default);
    }

    private async Task<T> Db<T>(Func<HubDbContext, Task<T>> query)
    {
        var result = default(T)!;
        await _factory.WithHubAsync(async db => result = await query(db));
        return result;
    }

    private static Task<string> StageName(HubDbContext db, Guid stageId) =>
        db.Set<CaseStage>().Where(s => s.Id == stageId).Select(s => s.Name).SingleAsync();

    private string WriteFixture()
    {
        void Jsonl(string name, params object[] rows) =>
            File.WriteAllLines(Path.Combine(_folder, name + ".jsonl"), rows.Select(r => JsonSerializer.Serialize(r)));
        var recent = Now.AddDays(-10).ToString("O");
        var old = Now.AddDays(-200).ToString("O");
        const string Created = "2026-03-02T09:00:00-06:00";

        Jsonl("users", new { id = "2", email = "Vendite@consulens.test" }, new { id = "1", email = "admin@posta.esempio" });
        Jsonl("pipelines", new { id = "1", title = "REGIME FORFETTARIO" }, new { id = "2", title = "SERVIZI PLUS" },
            new { id = "3", title = "DICHIARAZIONE DEI REDDITI 2026 (redditi 2025)" }, new { id = "4", title = "Credito di Imposta \"Investimenti Mezzogiorno\"" });
        Jsonl("stages", new { id = "11", title = "LEAD DA CONTATTARE", pipeline = "1" }, new { id = "12", title = "IN CONTATTO", pipeline = "1" },
            new { id = "13", title = "✔ PARTITA IVA [OPERATIVA]", pipeline = "1" }, new { id = "14", title = "➔ CAMBIO COMMERCIALISTA IN CORSO", pipeline = "1" },
            new { id = "21", title = "IN LAVORAZIONE", pipeline = "2" }, new { id = "31", title = "DICHIARAZIONE EVASA", pipeline = "3" },
            new { id = "41", title = "Lead da contattare", pipeline = "4" });
        object Deal(int id, string pipeline, string stage, string status, string contact, string mdate, string title = "Offerta", string owner = "2") =>
            new { id = id.ToString(), title, value = "29700", currency = "eur", status, pipeline, stage, owner, contact, cdate = Created, mdate, stageEnteredAt = mdate };
        Jsonl("deals",
            Deal(1001, "1", "14", "0", "101", recent),
            Deal(1002, "1", "12", "0", "102", recent),
            Deal(1003, "1", "11", "0", "103", old),
            Deal(1004, "1", "13", "2", "101", recent),
            Deal(1005, "2", "21", "0", "101", recent, "Rateizzazione cartella", owner: "1"),
            Deal(1006, "3", "31", "0", "101", recent),
            Deal(1007, "4", "41", "0", "101", recent),
            Deal(1008, "1", "12", "2", "102", old));
        object Note(int id, string reltype, string relid, string note, string user = "2") =>
            new { id = id.ToString(), reltype, relid, user, cdate = recent, mdate = recent, note };
        Jsonl("notes",
            Note(1, "Deal", "1001", "Ha firmato l'incarico"),
            Note(2, "Deal", "1005", "Prima riga<br>Seconda &amp; terza"),
            Note(3, "Deal", "1007", "Nota del credito d'imposta"),
            Note(4, "Subscriber", "102", "Richiamare a gennaio", user: "1"),
            Note(5, "Subscriber", "101", "Cliente storico"),
            Note(6, "Deal", "9999", "Offerta non esportata"),
            Note(7, "Deal", "1001", "   "));
        Jsonl("list-subscriptions", new { id = "1", contact = "102", list = "1", status = "2", sdate = old, udate = recent },
            new { id = "2", contact = "101", list = "1", status = "1", sdate = old, udate = (string?)null });

        var csv = Path.Combine(_folder, "contatti.csv");
        File.WriteAllText(csv, """
            ID,Email,Nome,Cognome,Numero di telefono,Data creazione,*Tipo documento,Tag
            101,anna@esempio.it,Anna,Verdi,3330000001,2025-04-18 20:24:51,Carta d'identità,cliente
            102,Lead@Esempio.it,Luca,Bianchi,,2025-11-05 22:37:07,,
            103,vecchio@esempio.it,,,,2024-08-23 20:48:43,,
            104,non-una-email,,,,2024-08-23 20:48:43,,

            """);
        return csv;
    }
}
