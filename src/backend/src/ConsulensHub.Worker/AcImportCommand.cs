using ConsulensHub.Core;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Crm.Import;

namespace ConsulensHub.Worker;

/// <summary>
/// One-off import from ActiveCampaign (D-124, REQ-CRM-008), run by hand on the server with the Worker's configuration. It does not start
/// the background jobs.
/// <code>ConsulensHub.Worker ac-import &lt;folder of tools/ac_export.py&gt; &lt;contacts CSV&gt; [--dry-run]</code>
/// </summary>
internal static class AcImportCommand
{
    public const string Name = "ac-import";

    private const string Usage = """
        Uso:
          ConsulensHub.Worker ac-import <cartella di tools/ac_export.py> <CSV dei contatti> [--dry-run]

        --dry-run  prova: legge tutto e mostra il rapporto, senza scrivere nel Hub.
        Rilanciandolo si aggiunge solo quello che manca (e si aprono le attivazioni dei clienti trovati nel frattempo).
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        var dryRun = args.Contains("--dry-run");
        var rest = args.Where(a => a != "--dry-run").ToList();
        if (rest.Count != 2)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var builder = Host.CreateApplicationBuilder([]);
        builder.Services.AddHubCore(builder.Configuration);
        using var host = builder.Build();
        using var scope = host.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AcImportService>();
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        try
        {
            Print(await service.ImportAsync(rest[0], rest[1], dryRun, cancel.Token));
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

    private static void Print(AcImportReport r)
    {
        Console.WriteLine(r.DryRun ? "PROVA: nulla è stato scritto nel Hub." : "Importazione completata.");
        foreach (var (key, count) in r.Counts) Console.WriteLine($"  {key + ":",-72}{count,8}");
        Section("Non importato", r.Skipped);
        Section("Responsabili AC senza utente nel Hub (opportunità senza commerciale)", r.UnknownOwners);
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
        foreach (var (key, count) in items) Console.WriteLine($"  {key + ":",-72}{count,8}");
    }
}
