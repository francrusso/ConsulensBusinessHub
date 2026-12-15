using System.Globalization;
using ConsulensHub.Core;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Modules.Support.Import;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Worker;

/// <summary>
/// One-off import of the Tidio history (D-112, MIGRATION_PLAN.md), run by hand on the server with the Worker's configuration
/// (database, mailbox keys). It does not start the background jobs.
/// <code>
/// ConsulensHub.Worker tidio-import chats &lt;folder with the CSV&gt; [--dry-run]
/// ConsulensHub.Worker tidio-import email &lt;mailbox address&gt; --before &lt;yyyy-mm-dd&gt; [--dry-run]
/// </code>
/// </summary>
internal static class TidioImportCommand
{
    public const string Name = "tidio-import";

    private const string Usage = """
        Uso:
          ConsulensHub.Worker tidio-import chats <cartella dei CSV> [--dry-run]
          ConsulensHub.Worker tidio-import email <casella> --before <aaaa-mm-gg> [--dry-run]

        --dry-run  prova: legge tutto e mostra il rapporto, senza scrivere nel Hub né scaricare file.
        --before   data del passaggio al Hub (ora italiana): si importano solo le discussioni tutte precedenti.
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        var dryRun = args.Contains("--dry-run");
        var rest = args.Where(a => a != "--dry-run").ToList();
        if (rest.Count < 2)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var builder = Host.CreateApplicationBuilder([]);
        builder.Services.AddHubCore(builder.Configuration);
        using var host = builder.Build();
        using var scope = host.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<TidioImportService>();
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel(); // what is already imported stays; a new run continues from there
        };

        try
        {
            TidioImportReport report;
            switch (rest[0])
            {
                case "chats":
                    report = await service.ImportChatsAsync(rest[1], dryRun, cancel.Token);
                    break;
                case "email":
                    var at = rest.IndexOf("--before");
                    if (at < 0 || at + 1 >= rest.Count
                        || !DateOnly.TryParseExact(rest[at + 1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    {
                        Console.Error.WriteLine("Manca --before <aaaa-mm-gg>.\n\n" + Usage);
                        return 2;
                    }
                    var zone = TimeZoneInfo.FindSystemTimeZoneById(scope.ServiceProvider.GetRequiredService<IOptions<SupportOptions>>().Value.TimeZone);
                    var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
                    var before = new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
                    report = await service.ImportEmailsAsync(rest[1], before, dryRun, cancel.Token);
                    break;
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
            Print(report);
            return 0;
        }
        catch (HubException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Interrotto: quanto già importato resta; rilanciando si riprende da lì.");
            return 1;
        }
    }

    private static void Print(TidioImportReport r)
    {
        Console.WriteLine(r.DryRun ? "PROVA: nulla è stato scritto nel Hub." : "Importazione completata.");
        Console.WriteLine($"  File o discussioni letti:        {r.Sources}");
        Console.WriteLine($"  Conversazioni trovate:           {r.Conversations}");
        Console.WriteLine($"  {(r.DryRun ? "Da importare:" : "Importate:"),-33}{r.Imported}");
        Console.WriteLine($"  Già importate in precedenza:     {r.AlreadyImported}");
        Console.WriteLine($"  Saltate:                         {r.Skipped}");
        Console.WriteLine($"  Collegate a un cliente:          {r.LinkedToCustomer}");
        Console.WriteLine($"  Messaggi:                        {r.Messages}");
        Console.WriteLine($"  Allegati:                        {r.Attachments} (non recuperati: {r.AttachmentsNotRecovered})");
        Section("Operatori non riconosciuti (messaggi con il nome come testo)", r.UnmatchedOperators);
        Section("Altri mittenti nei CSV (visitatori senza email, o Flow da aggiungere ad AutomaticSenders)", r.OtherSenders);
        Section("Mittenti delle email per dominio e ruolo", r.SenderDomains);
        if (r.Problems.Count > 0)
        {
            Console.WriteLine($"\nProblemi ({r.Problems.Count}):");
            foreach (var p in r.Problems) Console.WriteLine("  - " + p);
        }
    }

    private static void Section(string title, SortedDictionary<string, int> items)
    {
        if (items.Count == 0) return;
        Console.WriteLine($"\n{title}:");
        foreach (var (key, count) in items) Console.WriteLine($"  {key}: {count}");
    }
}
