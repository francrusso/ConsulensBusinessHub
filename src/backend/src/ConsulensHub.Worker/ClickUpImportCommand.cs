using ConsulensHub.Core;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Projects;

namespace ConsulensHub.Worker;

/// <summary>
/// Migration from ClickUp (D-134, REQ-PRJ-109), run by hand on the server with the Worker's configuration, without the background jobs.
/// It can be run again while ClickUp stays in use (REQ-PRJ-112).
/// <code>ConsulensHub.Worker clickup-import &lt;folder of tools/clickup_export.py&gt; [--dry-run]</code>
/// </summary>
internal static class ClickUpImportCommand
{
    public const string Name = "clickup-import";

    private const string Usage = """
        Uso:
          ConsulensHub.Worker clickup-import <cartella di tools/clickup_export.py> [--dry-run]

        --dry-run  prova: legge tutto e mostra il rapporto, senza scrivere nel Hub.
        Rilanciandolo si aggiunge solo quello che è nuovo in ClickUp.
        Il rapporto contiene email di clienti: non salvarlo e cancella l'esportazione dopo l'import.
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        var dryRun = args.Contains("--dry-run");
        var rest = args.Where(a => a != "--dry-run").ToList();
        if (rest.Count != 1)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var builder = Host.CreateApplicationBuilder([]);
        builder.Services.AddHubCore(builder.Configuration);
        using var host = builder.Build();
        using var scope = host.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ClickUpImportService>();
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        try
        {
            Print(await service.ImportAsync(rest[0], dryRun, cancel.Token));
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

    private static void Print(ClickUpImportReport r)
    {
        Console.WriteLine(r.DryRun ? "PROVA: nulla è stato scritto nel Hub." : "Importazione completata.");
        foreach (var (key, count) in r.Counts) Console.WriteLine($"  {key + ":",-72}{count,8}");
        Section("Non importato", r.Skipped);
        Section("Persone di ClickUp senza utente attivo nel Hub (per email)", r.UnknownPeople);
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
