using System.Globalization;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConsulensHub.Core.Modules.Automations;

public enum WaitKind { Done, Delay, Until, Event }

/// <summary>What Elsa has to do after a step of the Hub: finish, wait a time, wait until a date, or wait for an event with a maximum time.</summary>
public sealed record WaitInstruction(WaitKind Kind, TimeSpan? Delay = null, DateTimeOffset? Until = null, string? EventName = null, TimeSpan? Timeout = null)
{
    public static WaitInstruction Done { get; } = new(WaitKind.Done);
    public static string EventNameOf(long runId) => $"consulens-automation-run:{runId.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>Checks a tag of an ActiveCampaign contact at run time (implemented by the ActiveCampaign module when it is configured).</summary>
public interface IAcTagLookup
{
    Task<bool?> HasTagAsync(string email, string tagId, CancellationToken ct);
}

/// <summary>
/// Runs the blocks of one execution (REQ-AUT-005, 006, 010, 011). Elsa calls it at the start and after every wait; the run in the Hub knows the
/// step it reached, so calling it again after a crash does not repeat an action already done. Each action is saved with its step in one
/// transaction. Business refusals (no open opportunity, a stage behind) skip the block; unexpected errors are retried 3 times, then the run fails;
/// 5 failed runs in a row pause the automation.
/// </summary>
public sealed class AutomationExecutor(HubDbContext db, TimeProvider clock, AuditTrail audit, AutomationFactsLoader factsLoader,
    WorkTaskService tasks, Projects.TemplateService templates, CaseService cases, CrmService crm, NotesService notes, NotificationService notifications,
    IEnumerable<IAcTagLookup> tagLookups, AcOutbox acOutbox, ILogger<AutomationExecutor> log)
{
    public static readonly TimeSpan PausedRecheck = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    public async Task<WaitInstruction> AdvanceAsync(long runId, string? elsaInstanceId, string? resumedBy, CancellationToken ct)
    {
        var run = await db.Set<AutomationRun>().SingleOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null || run.State is RunState.Completed or RunState.Failed or RunState.Cancelled) return WaitInstruction.Done;
        if (elsaInstanceId is not null)
        {
            if (run.ElsaInstanceId is null) run.LinkElsa(elsaInstanceId);
            else if (run.ElsaInstanceId != elsaInstanceId) return WaitInstruction.Done; // a second Elsa instance for the same run ends at once
        }
        var automation = await db.Set<Automation>().SingleAsync(a => a.Id == run.AutomationId, ct);
        var now = clock.GetUtcNow();
        if (automation.State == AutomationState.Archived)
        {
            run.Cancel(now);
            await db.SaveChangesAsync(ct);
            return WaitInstruction.Done;
        }
        if (automation.State == AutomationState.Paused)
        {
            await db.SaveChangesAsync(ct);
            return new(WaitKind.Delay, PausedRecheck); // "Sospendi subito": nothing moves until it is resumed
        }

        var graph = AutomationGraph.Parse(await db.Set<AutomationVersion>().AsNoTracking()
            .Where(v => v.AutomationId == run.AutomationId && v.Number == run.VersionNumber).Select(v => v.Graph).SingleAsync(ct));
        AutomationNode? node;
        if (run.CurrentStepKey is null)
        {
            var start = graph.StartNode;
            Step(run, start, StepOutcome.Done, AutomationCatalog.Definition(start)?.Label, now);
            node = graph.Next(start.Id);
        }
        else node = graph.Nodes.FirstOrDefault(n => n.Id == run.CurrentStepKey);

        if (run.State == RunState.Waiting && node is not null)
        {
            if (node.Type == BlockType.Wait)
            {
                // Still waiting for the event when resumed: its maximum time ran out (the dispatcher clears it when the event happens).
                var timedOut = node.Str("mode") == "event" && (resumedBy == "timeout" || run.WaitingForEvent is not null);
                Step(run, node, StepOutcome.Done, timedOut ? "Tempo scaduto" : node.Str("mode") == "event" ? "È successo" : "Attesa finita", now);
                run.Resumed();
                node = graph.Next(node.Id, timedOut ? Ports.Timeout : Ports.Next);
            }
            else run.Resumed(); // a retry of an action
        }

        for (var guard = 0; guard <= graph.Nodes.Count * 2; guard++)
        {
            now = clock.GetUtcNow();
            if (node is null || node.Type == BlockType.End)
            {
                if (node is not null) Step(run, node, StepOutcome.Done, "Fine", now);
                run.Complete(now);
                automation.Succeeded();
                await db.SaveChangesAsync(ct);
                return WaitInstruction.Done;
            }
            run.At(node.Id);
            switch (node.Type)
            {
                case BlockType.Condition:
                {
                    var facts = await LoadFactsAsync(run, ct);
                    bool? result = node.Str("condition") == "acTag" ? await TagAsync(facts, node.Str("tagId"), ct) : AutomationRules.Condition(node, facts);
                    var yes = result == true;
                    Step(run, node, StepOutcome.Done, (yes ? "Sì" : "No") + (result is null ? " (non verificabile)" : ""), now);
                    node = graph.Next(node.Id, yes ? Ports.Yes : Ports.No);
                    continue;
                }
                case BlockType.Wait:
                {
                    var wait = await WaitOfAsync(run, node, now, ct);
                    if (wait is null)
                    {
                        node = graph.Next(node.Id);
                        continue;
                    }
                    await db.SaveChangesAsync(ct);
                    return wait;
                }
                case BlockType.Action:
                {
                    var outcome = await RunActionAsync(automation, run, node, ct);
                    if (outcome is not null) return outcome;
                    node = graph.Next(node.Id);
                    continue;
                }
                default:
                    node = graph.Next(node.Id);
                    continue;
            }
        }
        run.Fail("Percorso troppo lungo", clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return WaitInstruction.Done;
    }

    // ---------------------------------------------------------------- waits

    private async Task<WaitInstruction?> WaitOfAsync(AutomationRun run, AutomationNode node, DateTimeOffset now, CancellationToken ct)
    {
        switch (node.Str("mode"))
        {
            case "duration":
            {
                var span = TimeSpan.FromDays(node.Int("days") ?? 0) + TimeSpan.FromHours(node.Int("hours") ?? 0);
                if (span <= TimeSpan.Zero) { Step(run, node, StepOutcome.Skipped, "Nessuna attesa", now); return null; }
                run.Wait(node.Id, now + span, null);
                Step(run, node, StepOutcome.Waiting, $"Fino al {Local(now + span)}", now);
                return new(WaitKind.Delay, span);
            }
            case "untilDate":
            {
                var facts = await LoadFactsAsync(run, ct);
                DateTimeOffset? date = node.Str("dateField") switch { "nextPaymentDate" => facts.NextPaymentDate, "callStart" => facts.CallStart, _ => null };
                if (date is null) { Step(run, node, StepOutcome.Skipped, "Data non disponibile: si prosegue", now); return null; }
                var at = date.Value.AddDays(node.Int("offsetDays") ?? 0);
                if (at <= now) { Step(run, node, StepOutcome.Skipped, "Data già passata: si prosegue", now); return null; }
                run.Wait(node.Id, at, null);
                Step(run, node, StepOutcome.Waiting, $"Fino al {Local(at)}", now);
                return new(WaitKind.Until, Until: at);
            }
            case "event":
            {
                var timeout = TimeSpan.FromDays(node.Int("timeoutDays") ?? 1);
                var kind = node.Str("eventKind")!;
                run.Wait(node.Id, now + timeout, kind);
                Step(run, node, StepOutcome.Waiting, $"Attende \"{AutomationCatalog.Starts.FirstOrDefault(s => s.Key == kind)?.Label ?? kind}\" fino al {Local(now + timeout)}", now);
                return new(WaitKind.Event, EventName: WaitInstruction.EventNameOf(run.Id), Timeout: timeout);
            }
            default:
                Step(run, node, StepOutcome.Skipped, "Attesa non riconosciuta", now);
                return null;
        }
    }

    private static string Local(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, ItalianTime).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    private static readonly TimeZoneInfo ItalianTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    // ---------------------------------------------------------------- actions

    /// <summary>Null: done or skipped, go on. Otherwise what Elsa has to do (a retry, or the end of a failed run).</summary>
    private async Task<WaitInstruction?> RunActionAsync(Automation automation, AutomationRun run, AutomationNode node, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.SaveChangesAsync(ct); // the run's position is stored before the action
        var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            string detail;
            StepOutcome outcome;
            using (AutomationContext.Enter(run.Id, run.Depth))
            {
                try
                {
                    var facts = await LoadFactsAsync(run, ct);
                    (outcome, detail) = await ActAsync(automation, run, node, facts, ct);
                }
                catch (HubException refused)
                {
                    db.ChangeTracker.Clear();
                    run = await db.Set<AutomationRun>().SingleAsync(r => r.Id == run.Id, ct);
                    automation = await db.Set<Automation>().SingleAsync(a => a.Id == automation.Id, ct);
                    (outcome, detail) = (StepOutcome.Skipped, refused.Message);
                }
            }
            run.At(node.Id);
            Step(run, node, outcome, detail, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (transaction is not null) await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            log.LogWarning(e, "Automation {AutomationId} run {RunId}: step {Step} failed", automation.Id, run.Id, node.Id);
            run = await db.Set<AutomationRun>().SingleAsync(r => r.Id == run.Id, ct);
            automation = await db.Set<Automation>().SingleAsync(a => a.Id == automation.Id, ct);
            if (run.Attempts < RetryDelays.Length)
            {
                var delay = RetryDelays[run.Attempts];
                run.Retry(node.Id, now + delay, e.Message);
                Step(run, node, StepOutcome.Retrying, $"Errore, nuovo tentativo tra {delay.TotalMinutes:0} minuti", now);
                await db.SaveChangesAsync(ct);
                return new(WaitKind.Delay, delay);
            }
            run.Fail($"Errore nel blocco {node.Id}", now);
            Step(run, node, StepOutcome.Failed, "Non riuscito dopo 3 tentativi", now);
            if (automation.Failed(now))
            {
                audit.Record(null, "automation.paused_errors", AutomationService.EntityType, automation.Id, after: new { automation.State, automation.PausedReason });
                await notifications.NotifyAsync(automation.CreatedByStaffUserId, NotificationKind.AutomationPaused, $"{automation.Number} · {automation.Name} sospesa",
                    "Cinque esecuzioni di fila non sono riuscite: l'automazione si è sospesa da sola.", $"/automazioni/{automation.Id}", null, null,
                    $"automation-paused:{automation.Id}:{now.UtcTicks}", ct);
            }
            await db.SaveChangesAsync(ct);
            return WaitInstruction.Done;
        }
        finally
        {
            if (transaction is not null) await transaction.DisposeAsync();
        }
    }

    private async Task<(StepOutcome, string)> ActAsync(Automation automation, AutomationRun run, AutomationNode node, SubjectFacts f, CancellationToken ct)
    {
        var actor = automation.CreatedByStaffUserId;
        var tag = $"[{automation.Number}] ";
        switch (node.Str("action"))
        {
            case "createTask":
            {
                var (staff, team) = await AssigneeAsync(node.Str("assignee"), automation, f, ct);
                var due = node.Int("dueInDays") is { } d ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), ItalianTime).Date).AddDays(d) : (DateOnly?)null;
                var created = await tasks.CreateAsync(actor, new NewTask(Fill(node.Str("title")!, f), Description(node.Str("description"), automation, f), due, null,
                    staff, staff is null ? team : null, f.CustomerId, f.CaseId, null, null, f.CustomerId is null ? f.OpportunityId : null), ct);
                return (StepOutcome.Done, $"Attività creata: {created.Task.Title}");
            }
            case "assignOwner":
            {
                var o = await OpenOpportunityAsync(f, ct);
                var owner = Guid.TryParse(node.Str("staffId"), out var chosen) ? chosen : await crm.NextOwnerAsync(ct)
                    ?? throw HubException.Conflict("Nessun commerciale disponibile nel turno.");
                await crm.UpdateAsync(actor, o.Id, o.Version, new OpportunityChange(null, false, null, false, null, owner, true, null, null, null, null), ct);
                return (StepOutcome.Done, $"{o.Number} assegnata");
            }
            case "moveOpportunity":
            {
                var o = await OpenOpportunityAsync(f, ct, includeClosed: true);
                var stage = Enum.Parse<OpportunityStage>(node.Str("stage")!);
                if (o.Stage == stage) return (StepOutcome.Skipped, "Era già in quella fase");
                LostReason? reason = stage == OpportunityStage.Lost ? Enum.Parse<LostReason>(node.Str("lostReason") ?? nameof(LostReason.Other)) : null;
                await crm.UpdateAsync(actor, o.Id, o.Version, new OpportunityChange(null, false, null, false, null, null, false, stage, reason,
                    reason is null ? null : $"Automazione {automation.Number}", stage == OpportunityStage.Won ? f.CustomerId : null), ct);
                return (StepOutcome.Done, $"{o.Number}: {CrmService.StageLabel(stage)}");
            }
            case "moveCase":
            {
                var typeId = Guid.Parse(node.Str("caseTypeId")!);
                var target = Guid.Parse(node.Str("stageId")!);
                var c = f.CaseTypeId == typeId && f.CaseId is { } cid ? await db.Set<Case>().SingleAsync(x => x.Id == cid, ct)
                    : f.CustomerId is { } customer ? await db.Set<Case>().Where(x => x.CustomerId == customer && x.CaseTypeId == typeId && x.ClosedAt == null)
                        .OrderByDescending(x => x.OpenedAt).FirstOrDefaultAsync(ct) : null;
                if (c is null) return (StepOutcome.Skipped, "Nessuna pratica aperta di quel tipo");
                var stages = await db.Set<CaseStage>().AsNoTracking().Where(s => s.CaseTypeId == typeId).ToListAsync(ct);
                var from = stages.Single(s => s.Id == c.StageId);
                var to = stages.SingleOrDefault(s => s.Id == target) ?? throw HubException.Validation("La fase non esiste più.");
                if (to.SortOrder <= from.SortOrder) return (StepOutcome.Skipped, "La pratica è già in quella fase o oltre");
                await cases.ChangeStageAsync(actor, c.Id, c.Version, to.Id, $"{tag}spostata dall'automazione", ct);
                return (StepOutcome.Done, $"{c.Number}: {to.Name}");
            }
            case "createCase":
            {
                if (f.CustomerId is not { } customer) return (StepOutcome.Skipped, "La persona non è ancora cliente");
                var created = await cases.CreateManualAsync(actor, customer, Guid.Parse(node.Str("caseTypeId")!), Fill(node.Str("serviceName")!, f), null, ct);
                return (StepOutcome.Done, $"Pratica creata: {created.Number}");
            }
            case "addNote":
            {
                var text = tag + Fill(node.Str("text")!, f);
                if (f.CustomerId is { } customer) await notes.CreateNoteAsync(actor, customer, text, null, ct);
                else if (f.ContactId is { } contact) await crm.AddNoteAsync(actor, contact, f.OpportunityId, text, null, ct);
                else return (StepOutcome.Skipped, "Nessuna scheda su cui scrivere la nota");
                return (StepOutcome.Done, "Nota aggiunta");
            }
            case "notify":
            {
                var recipients = await RecipientsAsync(node.Str("to"), automation, f, ct);
                if (recipients.Count == 0) return (StepOutcome.Skipped, "Nessun destinatario");
                var link = f.OpportunityId is { } o2 && f.CustomerId is null ? $"/vendite/{o2}" : f.CaseId is { } c2 ? $"/pratiche/{c2}"
                    : f.CustomerId is { } c3 ? $"/clienti/{c3}" : $"/automazioni/{automation.Id}";
                foreach (var r in recipients)
                    await notifications.NotifyAsync(r, NotificationKind.AutomationNotice, Fill(node.Str("title")!, f), $"Da {automation.Number} · {automation.Name}",
                        link, f.CustomerId, null, $"automation-notify:{run.Id}:{node.Id}:{r}", ct);
                await db.SaveChangesAsync(ct);
                return (StepOutcome.Done, $"Notifica a {recipients.Count} persone");
            }
            case "acAddTag": return await QueueAcAsync(run, node, f, AcCommandKind.AddTag, node.Str("tagId"), null, ct);
            case "acRemoveTag": return await QueueAcAsync(run, node, f, AcCommandKind.RemoveTag, node.Str("tagId"), null, ct);
            case "acSetField": return await QueueAcAsync(run, node, f, AcCommandKind.SetField, node.Str("fieldId"), await FieldValueAsync(node.Str("value")!, f, ct), ct);
            case "acAddToList": return await QueueAcAsync(run, node, f, AcCommandKind.AddToList, node.Str("listId"), null, ct);
            case "acRemoveFromList": return await QueueAcAsync(run, node, f, AcCommandKind.RemoveFromList, node.Str("listId"), null, ct);
            case "acAddToAutomation": return await QueueAcAsync(run, node, f, AcCommandKind.AddToAutomation, node.Str("automationId"), null, ct);
            case "taskSetStatus" or "taskAssign" or "taskAddParticipant" or "taskSetPriority" or "taskSetDue" or "taskAddSubtask" or "taskComment"
                or "taskApplyTemplate":
                return await ActOnTaskAsync(automation, node, f, ct);
            default:
                return (StepOutcome.Skipped, "Azione non riconosciuta");
        }
    }

    /// <summary>ActiveCampaign gets only what SECURITY §14.4 allows; marketing needs the consent, checked here and again when sending.</summary>
    private async Task<(StepOutcome, string)> QueueAcAsync(AutomationRun run, AutomationNode node, SubjectFacts f, AcCommandKind kind, string? target, string? value,
        CancellationToken ct)
    {
        if (f.Email is not { Length: > 0 } email) return (StepOutcome.Skipped, "La persona non ha un'email");
        var marketing = node.Str("purpose") == "Marketing";
        if (marketing && !f.MarketingConsent) return (StepOutcome.Skipped, "Saltata: la persona non ha il consenso marketing");
        if (kind is not (AcCommandKind.RemoveTag or AcCommandKind.RemoveFromList))
            acOutbox.Upsert(email, f.FirstName, f.LastName, f.Phone, marketing, run.Id);
        acOutbox.Add(email, kind, target, value, marketing, run.Id);
        await db.SaveChangesAsync(ct);
        return (StepOutcome.Done, "Inviata ad ActiveCampaign (in coda)");
    }

    private async Task<string> FieldValueAsync(string template, SubjectFacts f, CancellationToken ct)
    {
        var owner = f.OwnerStaffUserId is { } o ? await db.Set<StaffUser>().Where(s => s.Id == o).Select(s => s.DisplayName).SingleOrDefaultAsync(ct) : null;
        return Fill(template, f)
            .Replace("{{prossimoRinnovo}}", f.NextPaymentDate is { } d ? TimeZoneInfo.ConvertTime(d, ItalianTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "", StringComparison.Ordinal)
            .Replace("{{regime}}", f.TaxRegime is { } r ? AutomationService.RegimeLabel(r) : "", StringComparison.Ordinal)
            .Replace("{{commerciale}}", owner ?? "", StringComparison.Ordinal);
    }

    private static string Fill(string text, SubjectFacts f) =>
        text.Replace("{{nome}}", f.FirstName ?? "", StringComparison.Ordinal).Replace("{{cognome}}", f.LastName ?? "", StringComparison.Ordinal);

    private static string Description(string? text, Automation a, SubjectFacts f) =>
        (text is { Length: > 0 } t ? Fill(t, f) + "\n\n" : "") + $"Creata dall'automazione {a.Number} · {a.Name}.";

    private async Task<Opportunity> OpenOpportunityAsync(SubjectFacts f, CancellationToken ct, bool includeClosed = false)
    {
        Opportunity? o = null;
        if (f.SubjectType == AutomationSubject.Opportunity && f.OpportunityId is { } id) o = await db.Set<Opportunity>().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (o is null && f.ContactId is { } contact)
            o = await db.Set<Opportunity>().Where(x => x.ContactId == contact && x.Stage != OpportunityStage.Won && x.Stage != OpportunityStage.Lost)
                .OrderByDescending(x => x.OpenedAt).FirstOrDefaultAsync(ct);
        if (o is null) throw HubException.Conflict("La persona non ha un'opportunità aperta.");
        if (!includeClosed && o.Stage is OpportunityStage.Won or OpportunityStage.Lost) throw HubException.Conflict("L'opportunità è già chiusa.");
        return o;
    }

    /// <summary>Project actions (REQ-PRJ-311): on the task that started the automation, never on a task outside a project.</summary>
    private async Task<(StepOutcome, string)> ActOnTaskAsync(Automation automation, AutomationNode node, SubjectFacts f, CancellationToken ct)
    {
        if (f.TaskId is not { } taskId || f.ProjectId is not { } projectId) return (StepOutcome.Skipped, "Nessuna attività di progetto");
        var task = await db.Set<WorkTask>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId && t.DeletedAt == null, ct);
        if (task is null) return (StepOutcome.Skipped, "L'attività non c'è più");
        var actor = automation.CreatedByStaffUserId;
        DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), ItalianTime).Date);
        TaskChange Change() => new(null, null, false, null, null, false, null, null, false, null, false, null);
        switch (node.Str("action"))
        {
            case "taskSetStatus":
            {
                var name = node.Str("status")!.Trim();
                var status = await db.Set<Projects.ProjectStatus>().AsNoTracking().Where(s => s.ProjectId == projectId).ToListAsync(ct);
                var target = status.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
                if (target is null) return (StepOutcome.Skipped, $"Il progetto non ha lo stato \"{name}\"");
                if (task.ProjectStatusId == target.Id) return (StepOutcome.Skipped, "Era già in quello stato");
                await tasks.UpdateAsync(actor, taskId, null, Change() with { ProjectStatusId = target.Id, ConfirmOpenSubtasks = true, ConfirmOpenDependencies = true }, ct);
                return (StepOutcome.Done, $"Stato: {target.Name}");
            }
            case "taskAssign":
            {
                var staff = Guid.Parse(node.Str("staffId")!);
                if (task.AssigneeStaffUserId == staff) return (StepOutcome.Skipped, "Era già il responsabile");
                await tasks.UpdateAsync(actor, taskId, null, Change() with { AssigneeStaffUserId = staff, ChangeAssignee = true }, ct);
                return (StepOutcome.Done, "Responsabile cambiato");
            }
            case "taskAddParticipant":
            {
                var staff = Guid.Parse(node.Str("staffId")!);
                var current = await db.Set<WorkTaskParticipant>().Where(p => p.TaskId == taskId).Select(p => p.StaffUserId).ToListAsync(ct);
                if (current.Contains(staff) || task.AssigneeStaffUserId == staff) return (StepOutcome.Skipped, "Segue già l'attività");
                await tasks.SetParticipantsAsync(actor, taskId, null, [.. current, staff], ct);
                return (StepOutcome.Done, "Partecipante aggiunto");
            }
            case "taskSetPriority":
            {
                var priority = Enum.Parse<TaskPriority>(node.Str("priority")!);
                if (task.Priority == priority) return (StepOutcome.Skipped, "Aveva già quella priorità");
                await tasks.UpdateAsync(actor, taskId, null, Change() with { Priority = priority }, ct);
                return (StepOutcome.Done, $"Priorità: {WorkTaskService.PriorityLabel(priority)}");
            }
            case "taskSetDue":
            {
                var due = Today().AddDays(node.Int("dueInDays") ?? 0);
                if (task.DueDate == due) return (StepOutcome.Skipped, "Aveva già quella scadenza");
                await tasks.UpdateAsync(actor, taskId, null, Change() with { DueDate = due }, ct);
                return (StepOutcome.Done, $"Scadenza: {due:dd/MM/yyyy}");
            }
            case "taskAddSubtask":
            {
                if (task.ParentTaskId is not null) return (StepOutcome.Skipped, "Le sotto-attività non hanno a loro volta sotto-attività");
                var due = node.Int("dueInDays") is { } d ? Today().AddDays(d) : (DateOnly?)null;
                var created = await tasks.CreateAsync(actor, new NewTask(Fill(node.Str("title")!, f), null, due, null, task.AssigneeStaffUserId, null,
                    null, null, null, null, ParentTaskId: taskId), ct);
                return (StepOutcome.Done, $"Sotto-attività creata: {created.Task.Title}");
            }
            case "taskComment":
                await tasks.AddCommentAsync(actor, taskId, $"[{automation.Number}] " + Fill(node.Str("text")!, f), null, ct);
                return (StepOutcome.Done, "Commento aggiunto");
            case "taskApplyTemplate":
            {
                var created = await templates.InstantiateTaskAsync(actor, Guid.Parse(node.Str("templateId")!),
                    new Projects.TemplateTarget(projectId, CustomerId: task.CustomerId, StartDate: Today()), ct);
                return (StepOutcome.Done, $"Attività creata: {created.Task.Title}");
            }
            default:
                return (StepOutcome.Skipped, "Azione non riconosciuta");
        }
    }

    private async Task<(Guid? Staff, Guid? Team)> AssigneeAsync(string? who, Automation a, SubjectFacts f, CancellationToken ct) => who switch
    {
        "owner" => (f.OwnerStaffUserId ?? (f.OpportunityId is null ? null : (await OpenOpportunityAsync(f, ct, true)).OwnerStaffUserId), null),
        "microTeam" => (null, f.MicroTeamId),
        _ => (a.CreatedByStaffUserId, null),
    };

    private async Task<IReadOnlyList<Guid>> RecipientsAsync(string? who, Automation a, SubjectFacts f, CancellationToken ct)
    {
        switch (who)
        {
            case "owner":
                return f.OwnerStaffUserId is { } o ? [o] : [];
            case "microTeam":
                if (f.MicroTeamId is not { } team) return [];
                var mt = await db.Set<MicroTeam>().AsNoTracking().Include(m => m.Members).SingleOrDefaultAsync(m => m.Id == team, ct);
                return mt is null ? [] : [mt.AdvisorStaffUserId];
            default:
                return [a.CreatedByStaffUserId];
        }
    }

    private async Task<bool?> TagAsync(SubjectFacts f, string? tagId, CancellationToken ct)
    {
        if (f.Email is null || tagId is null || tagLookups.FirstOrDefault() is not { } lookup) return null;
        return await lookup.HasTagAsync(f.Email, tagId, ct);
    }

    private Task<SubjectFacts> LoadFactsAsync(AutomationRun run, CancellationToken ct) =>
        factsLoader.LoadAsync(run.SubjectType, run.SubjectId, run.CustomerId, run.ContactId, ct);

    private void Step(AutomationRun run, AutomationNode node, StepOutcome outcome, string? detail, DateTimeOffset now) =>
        db.Set<AutomationRunStep>().Add(AutomationRunStep.Create(run.Id, node, outcome, detail, now));
}
