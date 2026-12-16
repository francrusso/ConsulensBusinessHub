using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Persistence;
using Elsa.Common.Models;
using Elsa.Extensions;
using Elsa.Persistence.EFCore.Extensions;
using Elsa.Persistence.EFCore.Modules.Management;
using Elsa.Persistence.EFCore.Modules.Runtime;
using Elsa.Workflows.Models;
using Elsa.Workflows.Runtime;
using Elsa.Workflows.Runtime.Messages;

namespace ConsulensHub.Worker.Automations;

public static class AutomationElsa
{
    /// <summary>
    /// Elsa only in the Worker (SECURITY §14.6): runtime, management and scheduling, stored in the Hub database (Elsa's own migrations, run at
    /// start). Without a Hub database (development without SQL Server) it keeps its state in memory.
    /// </summary>
    public static IServiceCollection AddAutomationEngine(this IServiceCollection services, IConfiguration configuration) =>
        services.AddAutomationEngine(configuration.GetConnectionString("Hub"), runDispatcher: true);

    /// <summary>Tests: Elsa in memory, and the dispatch loop driven by the test (AutomationWorker.RunOnceAsync).</summary>
    public static IServiceCollection AddAutomationEngine(this IServiceCollection services, string? connection, bool runDispatcher)
    {
        services.AddElsaEngine(module =>
        {
            module.UseWorkflowManagement(management =>
            {
                if (connection is not null) management.UseEntityFrameworkCore(ef => ef.UseSqlServer(connection));
                management.AddActivity<AutomationRunActivity>();
            });
            module.UseWorkflowRuntime(runtime =>
            {
                if (connection is not null) runtime.UseEntityFrameworkCore(ef => ef.UseSqlServer(connection));
                runtime.AddWorkflow<AutomationRunWorkflow>();
            });
            module.UseScheduling();
        });
        if (runDispatcher) services.AddHostedService<AutomationWorker>();
        return services;
    }

    private static void AddElsaEngine(this IServiceCollection services, Action<Elsa.Features.Services.IModule> configure)
    {
        var module = services.CreateModule();
        configure(module);
        module.Apply();
    }
}

/// <summary>
/// Every 5 seconds: hands the new runs to Elsa and wakes the runs whose awaited event has happened (AutomationDispatcher). Elsa does the rest:
/// timers, dates, timeouts, and calling the Hub after each wait.
/// </summary>
public sealed class AutomationWorker(IServiceScopeFactory scopes, ILogger<AutomationWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
                await RunOnceAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Automations not dispatched; retrying in {Interval}", Interval);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static async Task<DispatchResult> RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var result = await services.GetRequiredService<AutomationDispatcher>().DispatchAsync(ct);
        var runtime = services.GetRequiredService<IWorkflowRuntime>();
        foreach (var runId in result.Start)
        {
            var client = await runtime.CreateClientAsync(ct);
            await client.CreateAndRunInstanceAsync(new CreateAndRunWorkflowInstanceRequest
            {
                WorkflowDefinitionHandle = WorkflowDefinitionHandle.ByDefinitionId(AutomationRunWorkflow.DefinitionId, VersionOptions.Published),
                CorrelationId = runId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, ct);
        }
        // The awaited event (or its maximum time): the bookmark of that run's Elsa instance is resumed directly, in this call.
        var stimuli = services.GetRequiredService<IStimulusSender>();
        foreach (var (runId, instanceId) in result.Resume)
            await stimuli.SendAsync(AutomationRunActivity.TypeName, new Elsa.Workflows.Runtime.Stimuli.EventStimulus(AutomationRunActivity.ResumeEvent),
                new StimulusMetadata { WorkflowInstanceId = instanceId, CorrelationId = runId.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct);
        return result;
    }
}
