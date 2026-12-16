using ConsulensHub.Core.Modules.Automations;
using Elsa.Extensions;
using Elsa.Workflows;
using Elsa.Workflows.Runtime.Stimuli;

namespace ConsulensHub.Worker.Automations;

/// <summary>
/// The Elsa workflow of one automation run (D-132, DATABASE_SCHEMA B.17): a single Consulens activity that asks the Hub to run the blocks up to
/// the next wait, waits with Elsa (a timer, a date, or an event addressed to this instance) and asks again when resumed. The correlation id is
/// the run id. Only Consulens activities and Elsa's waits are used: no code or HTTP blocks (SECURITY §14.6).
/// </summary>
public sealed class AutomationRunWorkflow : WorkflowBase
{
    public const string DefinitionId = "consulens-automation-run";

    protected override void Build(IWorkflowBuilder builder)
    {
        builder.WithDefinitionId(DefinitionId);
        builder.Root = new AutomationRunActivity();
    }
}

/// <summary>Runs the blocks of the automation in the Hub (AutomationExecutor) and waits as the Hub says, until the run ends.</summary>
[Elsa.Workflows.Attributes.Activity(Namespace, "Automazioni", "Esegue i blocchi dell'automazione e le sue attese")]
public sealed class AutomationRunActivity : Activity
{
    public const string Namespace = "Consulens";
    /// <summary>Elsa type name of this activity: the bookmarks of the waits for an event carry it.</summary>
    public const string TypeName = Namespace + "." + nameof(AutomationRunActivity);
    /// <summary>The event a waiting run listens to; the resume is addressed to the run's own Elsa instance.</summary>
    public const string ResumeEvent = "consulens-automation-resume";

    protected override ValueTask ExecuteAsync(ActivityExecutionContext context) => AdvanceAsync(context);

    private async ValueTask AdvanceAsync(ActivityExecutionContext context)
    {
        var workflow = context.WorkflowExecutionContext;
        if (!long.TryParse(workflow.CorrelationId, out var runId))
        {
            await context.CompleteActivityAsync();
            return;
        }
        WaitInstruction wait;
        using (var scope = context.GetRequiredService<IServiceScopeFactory>().CreateScope())
            wait = await scope.ServiceProvider.GetRequiredService<AutomationExecutor>().AdvanceAsync(runId, workflow.Id, null, context.CancellationToken);

        switch (wait.Kind)
        {
            case WaitKind.Delay:
                context.DelayFor(wait.Delay ?? TimeSpan.FromMinutes(1), ResumeAsync);
                break;
            case WaitKind.Until:
                context.DelayUntil(wait.Until ?? DateTimeOffset.UtcNow, ResumeAsync);
                break;
            case WaitKind.Event:
                // The maximum time is watched by the Hub (AutomationDispatcher), which resumes the run the same way when it runs out.
                context.CreateBookmark(new EventStimulus(ResumeEvent), ResumeAsync, false);
                break;
            default:
                await context.CompleteActivityAsync();
                break;
        }
    }

    private ValueTask ResumeAsync(ActivityExecutionContext context) => AdvanceAsync(context);
}
