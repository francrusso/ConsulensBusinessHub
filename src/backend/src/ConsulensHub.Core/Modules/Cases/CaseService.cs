using ConsulensHub.Core.Modules.Automations;
using System.Diagnostics;
using System.Globalization;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Modules.Settings;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Cases;

/// <summary>
/// Cases (REQ-PRA-001…011, DATABASE_SCHEMA B.10): opening (manual, from orders, from Platform events) with idempotency, board and list,
/// stage changes, reassignment, notes, configuration of types/stages/products, SLA (D-036) and the move of open cases when a customer
/// changes advisor (D-017). Every change is audited in the same transaction.
/// </summary>
public sealed class CaseService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, NotificationService notifications,
    SupportSettingsService calendarSource, SupportLinkReader links, TimeProvider clock, Sync.SourceGuard guard)
{
    public const string EntityType = "Case";
    internal const string StartDaysKey = "Cases:Sla:StartDays";
    internal const string StuckDaysKey = "Cases:Sla:StuckDays";
    public const int DefaultStartDays = 2;
    public const int DefaultStuckDays = 10;
    private const double WarningShare = 0.75;

    // ---------------------------------------------------------------- configuration

    public async Task<IReadOnlyList<CaseTypeView>> ListTypesAsync(bool includeInactive, CancellationToken ct)
    {
        var types = await db.Set<CaseType>().AsNoTracking().Where(t => includeInactive || t.IsActive).OrderBy(t => t.Name).ToListAsync(ct);
        var stages = await db.Set<CaseStage>().AsNoTracking().ToListAsync(ct);
        return types.Select(t => TypeView(t, stages)).ToList();
    }

    public async Task<CaseTypeView> CreateTypeAsync(Guid me, string code, string name, IReadOnlyList<StageInput> stages, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        var type = CaseType.Create(code, name);
        if (await db.Set<CaseType>().AnyAsync(t => t.Code == type.Code, ct)) throw HubException.Conflict("Esiste già un tipo di pratica con questo codice.");
        db.Set<CaseType>().Add(type);
        var created = BuildStages(type.Id, stages, []);
        audit.Record(me, "case_type.created", "CaseType", type.Id, after: new { type.Code, type.Name, Stages = created.Select(s => s.Name) });
        await db.SaveChangesAsync(ct);
        return TypeView(type, await db.Set<CaseStage>().AsNoTracking().Where(s => s.CaseTypeId == type.Id).ToListAsync(ct));
    }

    public async Task<CaseTypeView> UpdateTypeAsync(Guid me, Guid id, int? expectedVersion, string? name, bool? isActive, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        var type = await db.Set<CaseType>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw HubException.NotFound("Tipo di pratica");
        VersionCheck.Ensure(type, expectedVersion);
        var before = type.AuditView();
        type.Update(name, isActive);
        audit.Record(me, "case_type.updated", "CaseType", type.Id, before, type.AuditView());
        await db.SaveChangesAsync(ct);
        return TypeView(type, await db.Set<CaseStage>().AsNoTracking().Where(s => s.CaseTypeId == id).ToListAsync(ct));
    }

    /// <summary>
    /// Replaces the ordered list of stages (REQ-PRA-002). A stage left out is removed if no case ever used it, otherwise deactivated;
    /// exactly one final stage, which must be the last active one.
    /// </summary>
    public async Task<CaseTypeView> SetStagesAsync(Guid me, Guid typeId, int? expectedVersion, IReadOnlyList<StageInput> input, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        var type = await db.Set<CaseType>().SingleOrDefaultAsync(t => t.Id == typeId, ct) ?? throw HubException.NotFound("Tipo di pratica");
        VersionCheck.Ensure(type, expectedVersion);
        var current = await db.Set<CaseStage>().Where(s => s.CaseTypeId == typeId).ToListAsync(ct);
        var before = current.OrderBy(s => s.SortOrder).Select(s => new { s.Name, s.IsFinal, s.IsActive }).ToList();
        var kept = BuildStages(typeId, input, current);
        foreach (var gone in current.Where(s => kept.All(k => k.Id != s.Id)))
        {
            if (await db.Set<Case>().AnyAsync(c => c.StageId == gone.Id, ct)) gone.Deactivate();
            else db.Set<CaseStage>().Remove(gone);
        }
        type.Touch();
        audit.Record(me, "case_type.stages_set", "CaseType", typeId, before, kept.Select(s => new { s.Name, s.IsFinal, s.IsActive }).ToList());
        await db.SaveChangesAsync(ct);
        return TypeView(type, await db.Set<CaseStage>().AsNoTracking().Where(s => s.CaseTypeId == typeId).ToListAsync(ct));
    }

    private List<CaseStage> BuildStages(Guid typeId, IReadOnlyList<StageInput> input, List<CaseStage> current)
    {
        if (input.Count is 0 or > 20) throw HubException.Validation("Un tipo di pratica ha da 1 a 20 fasi.");
        var active = input.Where(s => s.IsActive).ToList();
        if (active.Count == 0) throw HubException.Validation("Serve almeno una fase attiva.");
        // Final stages close the case and stay at the end: usually one ("Evasa"), more when a case can end in different ways (Disdetta).
        var firstFinal = active.FindIndex(s => s.IsFinal);
        if (firstFinal < 0 || active.Skip(firstFinal).Any(s => !s.IsFinal))
            throw HubException.Validation("Le fasi finali (che chiudono la pratica) vanno in fondo, dopo tutte le altre.");
        if (active.Count(s => s.IsFinal) == active.Count && active.Count > 1) throw HubException.Validation("Serve una fase non finale.");
        var steps = input.Where(s => !string.IsNullOrWhiteSpace(s.PlatformStep)).Select(s => s.PlatformStep!.Trim()).ToList();
        if (steps.Count != steps.Distinct().Count()) throw HubException.Validation("Lo stesso evento della Piattaforma è indicato su più fasi.");

        var result = new List<CaseStage>();
        for (var i = 0; i < input.Count; i++)
        {
            var s = input[i];
            if (s.Id is { } id)
            {
                var stage = current.SingleOrDefault(x => x.Id == id) ?? throw HubException.Validation("Una delle fasi non appartiene a questo tipo.");
                stage.Update(s.Name, i + 1, s.IsFinal, s.WaitingOnCustomer, s.PlatformStep, s.IsActive);
                result.Add(stage);
            }
            else
            {
                var stage = CaseStage.Create(typeId, s.Name, i + 1, s.IsFinal, s.WaitingOnCustomer, s.PlatformStep);
                if (!s.IsActive) stage.Deactivate();
                db.Set<CaseStage>().Add(stage);
                result.Add(stage);
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<CaseProductView>> ListProductsAsync(CancellationToken ct) =>
        (await db.Set<CaseProduct>().AsNoTracking().OrderBy(p => p.ServiceName).ToListAsync(ct)).Select(ProductView).ToList();

    public async Task<CaseProductView> CreateProductAsync(Guid me, int productId, int? variationId, Guid typeId, string serviceName, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        await RequireTypeAsync(typeId, ct);
        var product = CaseProduct.Create(productId, variationId, typeId, serviceName);
        if (await db.Set<CaseProduct>().AnyAsync(p => p.WooProductId == product.WooProductId && p.WooVariationId == product.WooVariationId, ct))
            throw HubException.Conflict("Questo prodotto è già abbinato.");
        db.Set<CaseProduct>().Add(product);
        audit.Record(me, "case_product.created", "CaseProduct", product.Id, after: product.AuditView());
        await db.SaveChangesAsync(ct);
        return ProductView(product);
    }

    public async Task<CaseProductView> UpdateProductAsync(Guid me, Guid id, int? expectedVersion, Guid? typeId, string? serviceName, bool? isActive,
        CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        var product = await db.Set<CaseProduct>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw HubException.NotFound("Abbinamento");
        VersionCheck.Ensure(product, expectedVersion);
        if (typeId is { } t) await RequireTypeAsync(t, ct);
        var before = product.AuditView();
        product.Update(typeId, serviceName, isActive);
        audit.Record(me, "case_product.updated", "CaseProduct", product.Id, before, product.AuditView());
        await db.SaveChangesAsync(ct);
        return ProductView(product);
    }

    public async Task DeleteProductAsync(Guid me, Guid id, int? expectedVersion, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        var product = await db.Set<CaseProduct>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw HubException.NotFound("Abbinamento");
        VersionCheck.Ensure(product, expectedVersion);
        db.Set<CaseProduct>().Remove(product);
        audit.Record(me, "case_product.deleted", "CaseProduct", product.Id, product.AuditView());
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- opening

    /// <summary>Manual creation (REQ-PRA-007). 409 when the customer already has the tax return of that year.</summary>
    public async Task<CaseSummary> CreateManualAsync(Guid me, int customerId, Guid typeId, string serviceName, int? taxYear, CancellationToken ct)
    {
        var type = await RequireTypeAsync(typeId, ct);
        if (!type.IsActive) throw HubException.Validation("Il tipo di pratica non è attivo.");
        await RequireCustomerAsync(customerId, ct);
        if (type.RequiresTaxYear && await db.Set<Case>().AnyAsync(c => c.CustomerId == customerId && c.CaseTypeId == typeId && c.TaxYear == taxYear, ct))
            throw HubException.Conflict($"Il cliente ha già la pratica della dichiarazione {taxYear}.");
        // A cancellation (D-135) is about the customer's latest subscription: linked at once, its plan as the service when none is typed.
        var subscription = typeId == CaseType.CancellationId ? await LatestSubscriptionAsync(customerId, ct) : null;
        if (typeId == CaseType.CancellationId && string.IsNullOrWhiteSpace(serviceName)) serviceName = subscription?.PlanName is { Length: > 0 } plan ? plan : "Disdetta";
        var c = await OpenAsync(type, serviceName, customerId, taxYear, CaseSource.Manual, null, null, null, me, ct);
        if (subscription is not null) c.SetSubscription(subscription.Id);
        await SaveCreationAsync(() => db.Set<Case>().AnyAsync(x => x.CustomerId == customerId && x.CaseTypeId == typeId && x.TaxYear == taxYear, ct), ct,
            $"Il cliente ha già la pratica della dichiarazione {taxYear}.");
        return (await SummariesAsync([c], ct))[0];
    }

    /// <summary>
    /// A case from a paid order line (REQ-PRA-001): one per line whatever the number of reads (SourceKey). A tax return bought separately
    /// joins the existing case of that customer and year. Returns null when the case already existed.
    /// </summary>
    public async Task<Case?> OpenFromOrderLineAsync(int customerId, int orderId, int orderLineId, CaseProduct product, int? taxYear, CancellationToken ct)
    {
        var key = $"order-line:{orderLineId}";
        if (await db.Set<Case>().AnyAsync(c => c.SourceKey == key, ct)) return null;
        var type = await RequireTypeAsync(product.CaseTypeId, ct);
        if (type.RequiresTaxYear)
        {
            taxYear ??= DefaultTaxYear();
            if (await db.Set<Case>().AnyAsync(c => c.CustomerId == customerId && c.CaseTypeId == type.Id && c.TaxYear == taxYear, ct)) return null;
        }
        var c = await OpenAsync(type, product.ServiceName, customerId, type.RequiresTaxYear ? taxYear : null, CaseSource.Order, key, orderId, orderLineId, null, ct);
        var created = await SaveCreationAsync(() => db.Set<Case>().AnyAsync(x => x.SourceKey == key
            || (type.RequiresTaxYear && x.CustomerId == customerId && x.CaseTypeId == type.Id && x.TaxYear == taxYear), ct), ct, null);
        return created ? c : null;
    }

    /// <summary>
    /// The activation of a customer whose sale was won (REQ-ATV-002): one per opportunity whatever the number of calls (SourceKey).
    /// Returns the case id, existing or new.
    /// </summary>
    public async Task<long> OpenActivationAsync(int customerId, long opportunityId, Guid activationTypeId, Guid? me, CancellationToken ct)
    {
        if (!CaseType.ActivationIds.Contains(activationTypeId)) throw new ArgumentException("Not an activation type.", nameof(activationTypeId));
        var key = $"opportunity:{opportunityId}";
        if (await db.Set<Case>().Where(c => c.SourceKey == key).Select(c => (long?)c.Id).SingleOrDefaultAsync(ct) is { } existing) return existing;
        await RequireCustomerAsync(customerId, ct);
        var type = await RequireTypeAsync(activationTypeId, ct);
        var c = await OpenAsync(type, type.Name, customerId, null, CaseSource.Opportunity, key, null, null, me, ct);
        if (!await SaveCreationAsync(() => db.Set<Case>().AnyAsync(x => x.SourceKey == key, ct), ct, null))
            return await db.Set<Case>().Where(x => x.SourceKey == key).Select(x => x.Id).SingleAsync(ct);
        return c.Id;
    }

    /// <summary>
    /// A case imported from ActiveCampaign (D-124) at the stage it had there, with its dates. Idempotent by SourceKey and, for the tax return,
    /// by customer and year. Nothing is sent to the Platform: the history is not news. Returns the case id and whether it is new.
    /// </summary>
    public async Task<(long Id, bool Created)> ImportAsync(Guid typeId, Guid stageId, string serviceName, int customerId, int? taxYear, CaseSource source,
        string sourceKey, DateTimeOffset openedAt, DateTimeOffset stageEnteredAt, CancellationToken ct)
    {
        var existing = await db.Set<Case>().Where(c => c.SourceKey == sourceKey
                || (taxYear != null && c.CustomerId == customerId && c.CaseTypeId == typeId && c.TaxYear == taxYear))
            .Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
        if (existing is { } id) return (id, false);
        var type = await RequireTypeAsync(typeId, ct);
        var c = await OpenAsync(type, serviceName, customerId, taxYear, source, sourceKey, null, null, null, ct, stageId, enqueue: false);
        c.Backdate(openedAt, stageEnteredAt);
        if (!await SaveCreationAsync(() => db.Set<Case>().AnyAsync(x => x.SourceKey == sourceKey, ct), ct, null))
            return (await db.Set<Case>().Where(x => x.SourceKey == sourceKey).Select(x => x.Id).SingleAsync(ct), false);
        return (c.Id, true);
    }

    /// <summary>
    /// A case that follows ActiveCampaign or ClickUp (D-159, REQ-SYN-003) moves to the stage it has there. No staff member: the event says where
    /// the change came from. Returns false when the case was already there.
    /// </summary>
    internal async Task<bool> FollowSourceStageAsync(long caseId, Guid stageId, string sourceName, DateTimeOffset at, CancellationToken ct)
    {
        var c = await LoadAsync(caseId, ct);
        if (c.StageId == stageId) return false;
        var type = await RequireTypeAsync(c.CaseTypeId, ct);
        var stages = await db.Set<CaseStage>().Where(s => s.CaseTypeId == c.CaseTypeId).OrderBy(s => s.SortOrder).ToListAsync(ct);
        if (stages.SingleOrDefault(s => s.Id == stageId) is not { } target) return false;
        var current = stages.Single(s => s.Id == c.StageId);
        var firstActive = stages.FirstOrDefault(s => s.IsActive) ?? current;
        var before = c.AuditView();
        c.MoveTo(target, leavingFirstStage: current.Id == firstActive.Id || current.SortOrder <= firstActive.SortOrder, at);
        db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.StageChanged, current.Name, target.Name, null, $"Aggiornata da {sourceName}", at));
        RaiseCaseStageChanged(c, current.Id, target, at);
        audit.Record(null, "case.stage_followed", EntityType, c.Id, before, c.AuditView());
        EnqueueStatus(type, c, target, stages.Where(s => s.IsActive).ToList());
        return true;
    }

    /// <summary>A case born from an AC deal, or the activation of a sale imported from AC: its stage follows ActiveCampaign (REQ-SYN-003).</summary>
    internal async Task<bool> FollowsActiveCampaignAsync(Case c, CancellationToken ct)
    {
        if (c.Source == CaseSource.ActiveCampaign) return true;
        if (c.SourceKey is not { } key || !key.StartsWith("opportunity:", StringComparison.Ordinal)
            || !long.TryParse(key["opportunity:".Length..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var oppId))
            return false;
        return await db.Set<Crm.Opportunity>().AnyAsync(o => o.Id == oppId && o.AcDealId != null, ct);
    }

    /// <summary>Automations can start from a change of stage (REQ-AUT-003).</summary>
    private void RaiseCaseStageChanged(Case c, Guid? fromStageId, CaseStage target, DateTimeOffset now) =>
        db.Raise(AutomationEventKinds.CaseStageChanged, AutomationSubject.Case, c.Id, c.CustomerId, null, new Dictionary<string, object?>
        {
            ["caseTypeId"] = c.CaseTypeId, ["fromStageId"] = fromStageId, ["stageId"] = target.Id, ["closed"] = target.IsFinal,
            ["serviceName"] = c.ServiceName, ["microTeamId"] = c.MicroTeamId,
        }, now);

    /// <summary>The tax year of a campaign: the return filed in 2027 is about 2026.</summary>
    public int DefaultTaxYear() => clock.GetUtcNow().Year - 1;

    private async Task<Case> OpenAsync(CaseType type, string serviceName, int customerId, int? taxYear, CaseSource source, string? sourceKey,
        int? orderId, int? orderLineId, Guid? createdBy, CancellationToken ct, Guid? stageId = null, bool enqueue = true)
    {
        var stages = await db.Set<CaseStage>().Where(s => s.CaseTypeId == type.Id && s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(ct);
        if (stages.Count == 0) throw HubException.Validation("Il tipo di pratica non ha fasi attive.");
        var first = stages[0];
        var now = clock.GetUtcNow();
        var c = Case.Open(type, first, serviceName, customerId, await MicroTeamOfCustomerAsync(customerId, ct), taxYear, source, sourceKey,
            orderId, orderLineId, createdBy, now);
        db.Set<Case>().Add(c);
        db.Set<CaseEvent>().Add(CaseEvent.For(c, CaseEventKind.Created, null, first.Name, createdBy, SourceLabel(source), now));
        if (stageId is { } target && target != first.Id)
        {
            var stage = stages.Single(s => s.Id == target);
            c.MoveTo(stage, leavingFirstStage: true, now);
            db.Set<CaseEvent>().Add(CaseEvent.For(c, CaseEventKind.StageChanged, first.Name, stage.Name, null, null, now));
        }
        audit.Record(createdBy, "case.created", EntityType, $"{type.Code}:{customerId}:{sourceKey ?? taxYear?.ToString() ?? "manual"}", after: c.AuditView());
        db.RaiseLater(AutomationEventKinds.CaseCreated, AutomationSubject.Case, () => c.Id, customerId, null, new Dictionary<string, object?>
        {
            ["caseTypeId"] = type.Id, ["stageId"] = c.StageId, ["source"] = source.ToString(), ["serviceName"] = serviceName, ["microTeamId"] = c.MicroTeamId,
        }, now);
        if (enqueue) EnqueueStatus(type, c, stageId is { } s2 ? stages.Single(x => x.Id == s2) : first, stages);
        return c;
    }

    /// <summary>Saves a new case; when another request created the same one at the same instant (unique index), false or 409.</summary>
    private async Task<bool> SaveCreationAsync(Func<Task<bool>> existsNow, CancellationToken ct, string? conflictMessage)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (!await existsNow()) throw;
            if (conflictMessage is not null) throw HubException.Conflict(conflictMessage);
            return false;
        }
    }

    // ---------------------------------------------------------------- Platform events (API §7)

    /// <summary>
    /// Applies an event of the tax return process (D-116). Idempotent by EventId; a stage is only ever reached going forward;
    /// the first event of a customer and year creates the case whatever its kind.
    /// </summary>
    public async Task<InboundResult> ApplyPlatformEventAsync(Guid eventId, string kind, int customerId, int? taxYear, DateTimeOffset occurredAt,
        string payloadJson, CancellationToken ct)
    {
        if (await db.Set<PlatformInboundEvent>().AsNoTracking().SingleOrDefaultAsync(e => e.EventId == eventId, ct) is { } seen)
            return new InboundResult(seen.Outcome, seen.CaseId, seen.Detail);

        var now = clock.GetUtcNow();
        var record = PlatformInboundEvent.Create(eventId, kind, customerId, taxYear, occurredAt, payloadJson, now);
        db.Set<PlatformInboundEvent>().Add(record);

        if (!PlatformEventKinds.All.Contains(kind)) return await RejectAsync(record, $"Tipo di evento sconosciuto: {kind}.", ct);
        if (!await platform.Customers.AnyAsync(c => c.CustomerId == customerId, ct)) return await RejectAsync(record, "Cliente non presente nella Piattaforma.", ct);
        var year = taxYear ?? DefaultTaxYear();
        if (year is < 2000 or > 2100) return await RejectAsync(record, "Anno della dichiarazione non valido.", ct);

        var type = await db.Set<CaseType>().SingleAsync(t => t.Code == CaseType.TaxReturnCode, ct);
        var stages = await db.Set<CaseStage>().Where(s => s.CaseTypeId == type.Id && s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var target = stages.SingleOrDefault(s => s.PlatformStep == kind);
        var c = await db.Set<Case>().SingleOrDefaultAsync(x => x.CustomerId == customerId && x.CaseTypeId == type.Id && x.TaxYear == year, ct);
        var detail = (string?)null;
        if (c is null)
        {
            c = await OpenAsync(type, type.Name, customerId, year, CaseSource.Platform, null, null, null, null, ct, target?.Id);
            db.Set<CaseEvent>().Add(CaseEvent.For(c, CaseEventKind.PlatformEvent, null, kind, null, null, now));
            record.Resolve(InboundOutcome.Applied, c, "Pratica creata");
        }
        else
        {
            db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.PlatformEvent, null, kind, null, null, now));
            var current = stages.SingleOrDefault(s => s.Id == c.StageId);
            if (target is not null && (current is null || target.SortOrder > current.SortOrder))
            {
                c.MoveTo(target, leavingFirstStage: current is null || current.SortOrder == stages[0].SortOrder, now);
                db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.StageChanged, current?.Name, target.Name, null, "Dalla Piattaforma", now));
                RaiseCaseStageChanged(c, current?.Id, target, now);
                audit.Record(null, "case.stage_changed", EntityType, c.Id, new { From = current?.Name }, new { To = target.Name, Source = "Platform" });
                EnqueueStatus(type, c, target, stages);
                record.Resolve(InboundOutcome.Applied, c, $"Fase: {target.Name}");
            }
            else
            {
                detail = target is null ? "Evento registrato (nessuna fase collegata)" : "La pratica è già oltre questa fase";
                record.Resolve(target is null ? InboundOutcome.Applied : InboundOutcome.Ignored, c, detail);
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The same event, or another event of the same customer and year, at the same instant: replay it on what is saved now.
            db.ChangeTracker.Clear();
            return await ApplyPlatformEventAsync(eventId, kind, customerId, taxYear, occurredAt, payloadJson, ct);
        }
        return new InboundResult(record.Outcome, record.CaseId, record.Detail);
    }

    private async Task<InboundResult> RejectAsync(PlatformInboundEvent record, string detail, CancellationToken ct)
    {
        record.Resolve(InboundOutcome.Rejected, null, detail);
        await db.SaveChangesAsync(ct);
        return new InboundResult(InboundOutcome.Rejected, null, detail);
    }

    /// <summary>Tax return only (API §2): the Platform shows the customer where their return is.</summary>
    private void EnqueueStatus(CaseType type, Case c, CaseStage stage, IReadOnlyList<CaseStage> stages)
    {
        if (!type.RequiresTaxYear || c.TaxYear is null) return;
        var now = clock.GetUtcNow();
        var payload = new
        {
            customerId = c.CustomerId, taxYear = c.TaxYear, stage = stage.Name, stageOrder = stages.Count(s => s.SortOrder <= stage.SortOrder),
            stageCount = stages.Count, closed = stage.IsFinal, version = c.Version, changedAt = now,
        };
        db.PlatformSyncOutbox.Add(PlatformSyncMessage.Create(PlatformSyncDispatcher.CaseStatusChanged, payload,
            $"case-status:{c.CustomerId}:{c.TaxYear}:{c.Version}:{stage.Id:N}", priority: false, now));
    }

    // ---------------------------------------------------------------- reading

    public async Task<CaseBoard> BoardAsync(Guid me, Guid typeId, CaseQuery filter, CancellationToken ct)
    {
        var type = await RequireTypeAsync(typeId, ct);
        var stages = await db.Set<CaseStage>().AsNoTracking().Where(s => s.CaseTypeId == typeId).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var since = clock.GetUtcNow().AddDays(-30);
        var q = await FilteredAsync(me, filter with { TypeId = typeId, Status = CaseStatusFilter.All }, ct);
        var rows = await q.Where(c => c.ClosedAt == null || c.ClosedAt >= since).OrderBy(c => c.StageEnteredAt).Take(2000).ToListAsync(ct);
        var summaries = await SummariesAsync(rows, ct);
        if (filter.LateOnly) summaries = summaries.Where(s => s.Sla is { State: not CaseSlaState.Ok }).ToList();
        var columns = stages.Where(s => s.IsActive || summaries.Any(c => c.StageId == s.Id))
            .Select(s => new BoardColumn(StageOf(s), summaries.Where(c => c.StageId == s.Id).ToList())).ToList();
        return new CaseBoard(TypeView(type, stages), columns);
    }

    public async Task<CasePage> ListAsync(Guid me, CaseQuery filter, string? cursor, int limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit, 1, 100);
        var offset = int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        var q = await FilteredAsync(me, filter, ct);
        q = filter.Sort switch
        {
            CaseSort.StageEntered => q.OrderBy(c => c.StageEnteredAt).ThenBy(c => c.Id),
            CaseSort.Customer => q.OrderBy(c => c.CustomerId).ThenByDescending(c => c.Id),
            _ => q.OrderByDescending(c => c.OpenedAt).ThenByDescending(c => c.Id),
        };
        if (filter.LateOnly)
        {
            var all = await SummariesAsync(await q.Where(c => c.ClosedAt == null).Take(5000).ToListAsync(ct), ct);
            var late = all.Where(s => s.Sla is { State: not CaseSlaState.Ok }).ToList();
            var page = late.Skip(offset).Take(take).ToList();
            return new CasePage(page, late.Count > offset + take ? (offset + take).ToString(CultureInfo.InvariantCulture) : null);
        }
        var rows = await q.Skip(offset).Take(take + 1).ToListAsync(ct);
        var items = await SummariesAsync(rows.Take(take).ToList(), ct);
        return new CasePage(items, rows.Count > take ? (offset + take).ToString(CultureInfo.InvariantCulture) : null);
    }

    public async Task<IReadOnlyList<CaseSummary>> ListForCustomerAsync(int customerId, CaseStatusFilter status, CancellationToken ct)
    {
        var q = db.Set<Case>().AsNoTracking().Where(c => c.CustomerId == customerId);
        q = status switch { CaseStatusFilter.Open => q.Where(c => c.ClosedAt == null), CaseStatusFilter.Closed => q.Where(c => c.ClosedAt != null), _ => q };
        return await SummariesAsync(await q.OrderByDescending(c => c.OpenedAt).Take(200).ToListAsync(ct), ct);
    }

    /// <summary>Detail of a case; opening it is recorded in the access log (SECURITY §12).</summary>
    public async Task<CaseDetail> GetAsync(Guid me, long id, CancellationToken ct)
    {
        var c = await db.Set<Case>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw HubException.NotFound("Pratica");
        var stages = await db.Set<CaseStage>().AsNoTracking().Where(s => s.CaseTypeId == c.CaseTypeId).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var summary = (await SummariesAsync([c], ct))[0];
        var createdBy = c.CreatedByStaffUserId is { } by ? (await PeopleAsync([by], ct)).GetValueOrDefault(by) : null;
        var conversations = (await links.LinkedToAsync(LinkTargetType.Case, id.ToString(CultureInfo.InvariantCulture), ct))
            .Select(l => new CaseLinkView(l.LinkId, l.ConversationId, l.ConversationLabel)).ToList();
        db.AccessLog.Add(AccessLogEntry.Create(clock.GetUtcNow(), me, c.CustomerId, "Case", Activity.Current?.TraceId.ToString(), id.ToString(CultureInfo.InvariantCulture)));
        await db.SaveChangesAsync(ct);
        // Only status, plan and dates of the subscription: no payment data (SECURITY §15.7).
        var subscription = c.CommerceSubscriptionId is { } sid
            ? await db.Set<Commerce.WooSubscription>().AsNoTracking().Where(x => x.Id == sid)
                .Select(x => new CaseSubscriptionView(x.Id, x.PlanName, x.Status, x.StartDate, x.NextPaymentDate, x.EndDate)).SingleOrDefaultAsync(ct)
            : null;
        return new CaseDetail(summary, stages.Where(s => s.IsActive || s.Id == c.StageId).Select(StageOf).ToList(), c.OrderId, c.OrderLineId, createdBy,
            conversations, subscription);
    }

    public async Task<CaseEventPage> EventsAsync(long id, string? cursor, int limit, CancellationToken ct)
    {
        if (!await db.Set<Case>().AnyAsync(c => c.Id == id, ct)) throw HubException.NotFound("Pratica");
        var take = Math.Clamp(limit, 1, 200);
        var q = db.Set<CaseEvent>().AsNoTracking().Where(e => e.CaseId == id);
        if (long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var before)) q = q.Where(e => e.Id < before);
        var rows = await q.OrderByDescending(e => e.Id).Take(take + 1).ToListAsync(ct);
        var people = await PeopleAsync(rows.Where(r => r.StaffUserId is not null).Select(r => r.StaffUserId!.Value), ct);
        var items = rows.Take(take).Select(e => new CaseEventView(e.Id, e.At, e.Kind, e.FromValue, e.ToValue,
            e.StaffUserId is { } s ? people.GetValueOrDefault(s) : null, e.Detail)).ToList();
        return new CaseEventPage(items, rows.Count > take ? items[^1].Id.ToString(CultureInfo.InvariantCulture) : null);
    }

    /// <summary>Cases of a customer to pick when linking a ticket (REQ-PRA-010): open first, then the most recent.</summary>
    public async Task<IReadOnlyList<(long Id, string Label, bool IsOpen)>> LinkCandidatesAsync(int customerId, CancellationToken ct)
    {
        var rows = await ListForCustomerAsync(customerId, CaseStatusFilter.All, ct);
        return rows.OrderBy(r => r.ClosedAt is not null).ThenByDescending(r => r.OpenedAt)
            .Select(r => (r.Id, Label(r), r.ClosedAt is null)).ToList();
    }

    /// <summary>The label a ticket keeps for a linked case; null when the case is not of that customer.</summary>
    public async Task<string?> LinkLabelAsync(long caseId, int customerId, CancellationToken ct)
    {
        var c = await db.Set<Case>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == caseId && x.CustomerId == customerId, ct);
        return c is null ? null : Label((await SummariesAsync([c], ct))[0]);
    }

    private static string Label(CaseSummary s) => $"{s.Number} · {s.ServiceName}{(s.TaxYear is { } y ? $" {y}" : "")} · {s.StageName}";

    // ---------------------------------------------------------------- changes

    public async Task<CaseSummary> UpdateAsync(Guid me, long id, int? expectedVersion, string? serviceName, Guid? responsibleId, bool clearResponsible,
        CancellationToken ct, long? subscriptionId = null, bool clearSubscription = false)
    {
        var c = await LoadAsync(id, ct);
        VersionCheck.Ensure(c, expectedVersion);
        var before = c.AuditView();
        var now = clock.GetUtcNow();
        if (serviceName is not null && serviceName.Trim() != c.ServiceName)
        {
            var old = c.ServiceName;
            c.SetService(serviceName);
            db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.ServiceChanged, old, c.ServiceName, me, null, now));
        }
        if (clearResponsible || responsibleId is not null)
        {
            var target = clearResponsible ? null : responsibleId;
            if (target is { } staff && !await db.StaffUsers.AnyAsync(s => s.Id == staff && s.IsActive, ct))
                throw HubException.Validation("Il responsabile deve essere una persona attiva del personale.");
            if (target != c.ResponsibleStaffUserId)
            {
                var names = await PeopleAsync(new[] { c.ResponsibleStaffUserId, target }.Where(x => x is not null).Select(x => x!.Value), ct);
                db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.ResponsibleChanged,
                    c.ResponsibleStaffUserId is { } a ? names.GetValueOrDefault(a)?.Name : null, target is { } b ? names.GetValueOrDefault(b)?.Name : null, me, null, now));
                c.SetResponsible(target);
            }
        }
        if (clearSubscription && c.CommerceSubscriptionId is not null) c.SetSubscription(null);
        else if (subscriptionId is { } sid && sid != c.CommerceSubscriptionId)
        {
            // Only a subscription of this customer (REQ-PRJ-108).
            if (!await db.Set<Commerce.WooSubscription>().AnyAsync(x => x.Id == sid && x.CustomerId == c.CustomerId, ct))
                throw HubException.Validation("L'abbonamento non è di questo cliente.");
            c.SetSubscription(sid);
        }
        audit.Record(me, "case.updated", EntityType, c.Id, before, c.AuditView());
        await db.SaveChangesAsync(ct);
        return (await SummariesAsync([c], ct))[0];
    }

    internal async Task<Commerce.WooSubscription?> LatestSubscriptionAsync(int customerId, CancellationToken ct) =>
        await db.Set<Commerce.WooSubscription>().AsNoTracking().Where(x => x.CustomerId == customerId)
            .OrderByDescending(x => x.Status == "active" || x.Status == "pending-cancel" || x.Status == "on-hold").ThenByDescending(x => x.StartDate)
            .FirstOrDefaultAsync(ct);

    /// <summary>Forward or back (REQ-PRA-009). The final stage closes the case, leaving it reopens; an optional note goes with the change.</summary>
    public async Task<CaseSummary> ChangeStageAsync(Guid me, long id, int? expectedVersion, Guid stageId, string? note, CancellationToken ct)
    {
        var c = await LoadAsync(id, ct);
        VersionCheck.Ensure(c, expectedVersion);
        guard.EnsureEditable(await FollowsActiveCampaignAsync(c, ct), c.ClickUpId != null);
        var type = await RequireTypeAsync(c.CaseTypeId, ct);
        var stages = await db.Set<CaseStage>().Where(s => s.CaseTypeId == c.CaseTypeId).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var target = stages.SingleOrDefault(s => s.Id == stageId) ?? throw HubException.Validation("La fase non appartiene al tipo di questa pratica.");
        if (!target.IsActive) throw HubException.Validation("La fase non è più attiva.");
        if (target.Id == c.StageId) return (await SummariesAsync([c], ct))[0];
        var current = stages.Single(s => s.Id == c.StageId);
        var firstActive = stages.First(s => s.IsActive);
        var before = c.AuditView();
        var now = clock.GetUtcNow();
        c.MoveTo(target, leavingFirstStage: current.Id == firstActive.Id || current.SortOrder <= firstActive.SortOrder, now);
        db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.StageChanged, current.Name, target.Name, me, null, now));
        RaiseCaseStageChanged(c, current.Id, target, now);
        if (!string.IsNullOrWhiteSpace(note))
        {
            var n = CaseNote.Create(c.Id, me, note, now);
            db.Set<CaseNote>().Add(n);
        }
        audit.Record(me, "case.stage_changed", EntityType, c.Id, before, c.AuditView());
        EnqueueStatus(type, c, target, stages.Where(s => s.IsActive).ToList());
        await db.SaveChangesAsync(ct);
        return (await SummariesAsync([c], ct))[0];
    }

    public async Task<CaseSummary> ReassignAsync(Guid me, long id, int? expectedVersion, Guid? microTeamId, CancellationToken ct)
    {
        var c = await LoadAsync(id, ct);
        VersionCheck.Ensure(c, expectedVersion);
        if (microTeamId is { } team && !await db.MicroTeams.AnyAsync(m => m.Id == team && m.IsActive, ct))
            throw HubException.Validation("Il micro team non esiste o non è attivo.");
        if (microTeamId == c.MicroTeamId) return (await SummariesAsync([c], ct))[0];
        var names = await db.MicroTeams.AsNoTracking().Where(m => m.Id == c.MicroTeamId || m.Id == microTeamId).ToDictionaryAsync(m => m.Id, m => m.Name, ct);
        var before = c.AuditView();
        var from = c.MicroTeamId is { } f ? names.GetValueOrDefault(f) : null;
        c.Reassign(microTeamId);
        db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.Reassigned, from, microTeamId is { } t ? names.GetValueOrDefault(t) : null, me, null,
            clock.GetUtcNow()));
        audit.Record(me, "case.reassigned", EntityType, c.Id, before, c.AuditView());
        await db.SaveChangesAsync(ct);
        return (await SummariesAsync([c], ct))[0];
    }

    /// <summary>A ticket was linked to or unlinked from the case (REQ-PRA-010): in its history, saved with the link.</summary>
    public void RecordTicketLink(long caseId, long conversationId, bool linked, Guid me) =>
        db.Set<CaseEvent>().Add(CaseEvent.Create(caseId, linked ? CaseEventKind.Linked : CaseEventKind.Unlinked, linked ? null : $"#{conversationId}",
            linked ? $"#{conversationId}" : null, me, "Ticket di assistenza", clock.GetUtcNow()));

    // ---------------------------------------------------------------- notes

    public async Task<IReadOnlyList<CaseNoteView>> NotesAsync(long caseId, CancellationToken ct)
    {
        if (!await db.Set<Case>().AnyAsync(c => c.Id == caseId, ct)) throw HubException.NotFound("Pratica");
        var notes = await db.Set<CaseNote>().AsNoTracking().Include(n => n.Mentions).Where(n => n.CaseId == caseId && n.DeletedAt == null)
            .OrderByDescending(n => n.CreatedAt).Take(500).ToListAsync(ct);
        var people = await PeopleAsync(notes.Where(n => n.AuthorStaffUserId is not null).Select(n => n.AuthorStaffUserId!.Value)
            .Concat(notes.SelectMany(n => n.Mentions.Select(m => m.StaffUserId))), ct);
        return notes.Select(n => NoteView(n, people)).ToList();
    }

    public async Task<CaseNoteView> AddNoteAsync(Guid me, long caseId, string body, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var c = await LoadAsync(caseId, ct);
        var note = CaseNote.Create(c.Id, me, body, clock.GetUtcNow());
        db.Set<CaseNote>().Add(note);
        var added = note.SetMentions(await ValidMentionsAsync(me, mentions, ct));
        audit.Record(me, "case_note.created", "CaseNote", note.Id, after: note.AuditView());
        await NotifyMentionedAsync(me, c, note, added, ct);
        await db.SaveChangesAsync(ct);
        return NoteView(note, await PeopleAsync(note.Mentions.Select(m => m.StaffUserId).Append(me), ct));
    }

    public async Task<CaseNoteView> EditNoteAsync(Guid me, long caseId, Guid noteId, int? expectedVersion, string body, IReadOnlyCollection<Guid>? mentions,
        CancellationToken ct)
    {
        var note = await LoadNoteAsync(caseId, noteId, ct);
        VersionCheck.Ensure(note, expectedVersion);
        guard.EnsureEditable(note.AcNoteId != null, false);
        await RequireAuthorOrSuperAdminAsync(me, note, ct);
        var before = note.AuditView();
        note.Edit(body, clock.GetUtcNow());
        var added = mentions is null ? [] : note.SetMentions(await ValidMentionsAsync(me, mentions, ct));
        audit.Record(me, "case_note.edited", "CaseNote", note.Id, before, note.AuditView());
        await NotifyMentionedAsync(me, await LoadAsync(caseId, ct), note, added, ct);
        await db.SaveChangesAsync(ct);
        return NoteView(note, await PeopleAsync(note.Mentions.Select(m => m.StaffUserId).Concat(note.AuthorStaffUserId is { } a ? [a] : []), ct));
    }

    public async Task DeleteNoteAsync(Guid me, long caseId, Guid noteId, int? expectedVersion, CancellationToken ct)
    {
        var note = await LoadNoteAsync(caseId, noteId, ct);
        VersionCheck.Ensure(note, expectedVersion);
        guard.EnsureEditable(note.AcNoteId != null, false);
        await RequireAuthorOrSuperAdminAsync(me, note, ct);
        var before = note.AuditView();
        note.Delete(clock.GetUtcNow());
        audit.Record(me, "case_note.deleted", "CaseNote", note.Id, before, note.AuditView());
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- background (Worker)

    /// <summary>
    /// D-017: the open cases of a customer follow the micro team of their current advisor. One notification per receiving micro team
    /// lists the cases that arrived. Returns how many cases moved.
    /// </summary>
    public async Task<int> FollowAdvisorChangesAsync(CancellationToken ct)
    {
        var open = await db.Set<Case>().Where(c => c.ClosedAt == null).ToListAsync(ct);
        if (open.Count == 0) return 0;
        var customerIds = open.Select(c => c.CustomerId).Distinct().ToList();
        var advisorOf = await platform.CustomerAdvisors.Where(a => customerIds.Contains(a.CustomerId)).ToDictionaryAsync(a => a.CustomerId, a => a.AdvisorId, ct);
        var teams = await db.MicroTeams.AsNoTracking().Include(t => t.Members).Where(t => t.IsActive).ToListAsync(ct);
        var teamOfAdvisor = teams.ToDictionary(t => t.AdvisorPlatformUserId, t => t.Id);
        var now = clock.GetUtcNow();
        var moved = new List<(Case Case, Guid To)>();
        foreach (var c in open)
        {
            // Without an advisor, or an advisor without micro team, the case stays where it is: nobody would see it otherwise.
            if (!advisorOf.TryGetValue(c.CustomerId, out var advisor) || !teamOfAdvisor.TryGetValue(advisor, out var expected)) continue;
            if (c.MicroTeamId == expected) continue;
            var from = c.MicroTeamId is { } f ? teams.SingleOrDefault(t => t.Id == f)?.Name : null;
            var before = c.AuditView();
            c.Reassign(expected);
            db.Set<CaseEvent>().Add(CaseEvent.Create(c.Id, CaseEventKind.Reassigned, from, teams.Single(t => t.Id == expected).Name, null,
                "Cambio di commercialista del cliente", now));
            audit.Record(null, "case.reassigned", EntityType, c.Id, before, c.AuditView());
            moved.Add((c, expected));
        }
        foreach (var group in moved.GroupBy(m => m.To))
        {
            var team = teams.Single(t => t.Id == group.Key);
            var numbers = string.Join(", ", group.Select(g => g.Case.Number));
            foreach (var person in team.CurrentTaxAnalystIds.Append(team.AdvisorStaffUserId).Distinct())
            {
                await notifications.NotifyAsync(person, NotificationKind.CasesReassigned,
                    group.Count() == 1 ? $"Una pratica è passata al micro team {team.Name}" : $"{group.Count()} pratiche sono passate al micro team {team.Name}",
                    $"Cambio di commercialista dei clienti: {numbers}", "/pratiche", null, null,
                    $"cases-reassigned:{team.Id}:{now.UtcTicks}:{person}", ct);
            }
        }
        if (moved.Count > 0) await db.SaveChangesAsync(ct);
        return moved.Count;
    }

    /// <summary>One notification per wait (D-036): case not taken in charge within the target, or stuck in a stage. Returns how many were sent.</summary>
    public async Task<int> AlertSlaAsync(CancellationToken ct)
    {
        var open = await db.Set<Case>().AsNoTracking().Where(c => c.ClosedAt == null).ToListAsync(ct);
        if (open.Count == 0) return 0;
        var stages = await db.Set<CaseStage>().AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var targets = await TargetsAsync(ct);
        var calendar = (await calendarSource.ConfigAsync(ct)).Calendar;
        var teams = await db.MicroTeams.AsNoTracking().Include(t => t.Members).ToDictionaryAsync(t => t.Id, ct);
        var admins = await db.StaffUsers.Where(s => s.IsActive && s.IsSuperAdmin).Select(s => s.Id).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var sent = 0;
        foreach (var c in open)
        {
            var sla = Evaluate(c, stages.GetValueOrDefault(c.StageId), targets, calendar, now);
            if (sla is not { State: CaseSlaState.Breached }) continue;
            var (kind, key, title) = sla.Kind == CaseSlaKind.Start
                ? (NotificationKind.CaseStartLate, $"case-start:{c.Id}", $"{c.Number} non è stata presa in carico entro {sla.TargetDays} giorni lavorativi")
                : (NotificationKind.CaseStuck, $"case-stuck:{c.Id}:{c.StageEnteredAt.UtcTicks}",
                    $"{c.Number} è ferma in \"{stages.GetValueOrDefault(c.StageId)?.Name}\" da {sla.ElapsedDays} giorni lavorativi");
            IEnumerable<Guid> recipients = c.ResponsibleStaffUserId is { } r ? [r]
                : c.MicroTeamId is { } t && teams.TryGetValue(t, out var team) ? team.CurrentTaxAnalystIds.Append(team.AdvisorStaffUserId) : admins;
            foreach (var person in recipients.Distinct())
                if (await notifications.NotifyAsync(person, kind, title, c.ServiceName, $"/pratiche/{c.Id}", c.CustomerId, null, $"{key}:{person}", ct)) sent++;
        }
        if (sent > 0) await db.SaveChangesAsync(ct);
        return sent;
    }

    // ---------------------------------------------------------------- helpers

    private async Task<IQueryable<Case>> FilteredAsync(Guid me, CaseQuery f, CancellationToken ct)
    {
        var q = db.Set<Case>().AsNoTracking();
        if (f.TypeId is { } type) q = q.Where(c => c.CaseTypeId == type);
        if (f.StageId is { } stage) q = q.Where(c => c.StageId == stage);
        q = f.Status switch { CaseStatusFilter.Open => q.Where(c => c.ClosedAt == null), CaseStatusFilter.Closed => q.Where(c => c.ClosedAt != null), _ => q };
        if (f.MicroTeamId is { } team) q = q.Where(c => c.MicroTeamId == team);
        if (f.ResponsibleId is { } resp) q = q.Where(c => c.ResponsibleStaffUserId == resp);
        if (f.CustomerId is { } customer) q = q.Where(c => c.CustomerId == customer);
        if (!string.IsNullOrWhiteSpace(f.Service)) q = q.Where(c => c.ServiceName.Contains(f.Service.Trim()));
        if (f.Mine)
        {
            var myTeams = await MyMicroTeamsAsync(me, ct);
            q = q.Where(c => c.ResponsibleStaffUserId == me || (c.ResponsibleStaffUserId == null && c.MicroTeamId != null && myTeams.Contains(c.MicroTeamId.Value)));
        }
        if (!string.IsNullOrWhiteSpace(f.Text))
        {
            var text = f.Text.Trim();
            var number = text.StartsWith(Case.NumberPrefix, StringComparison.OrdinalIgnoreCase) ? text[Case.NumberPrefix.Length..] : text;
            if (long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var caseId)) q = q.Where(c => c.Id == caseId);
            else
            {
                var customers = await platform.CustomerSearch.Where(s => s.FirstName.Contains(text) || s.LastName.Contains(text)
                    || (s.BusinessName != null && s.BusinessName.Contains(text)) || s.Email.Contains(text)).Select(s => s.CustomerId).Take(500).ToListAsync(ct);
                q = q.Where(c => c.ServiceName.Contains(text) || customers.Contains(c.CustomerId));
            }
        }
        return q;
    }

    /// <summary>The customer of a case, or null when the case does not exist: a task created from a case inherits it (D-047).</summary>
    public Task<int?> CustomerOfAsync(long caseId, CancellationToken ct) =>
        db.Set<Case>().AsNoTracking().Where(c => c.Id == caseId).Select(c => (int?)c.CustomerId).SingleOrDefaultAsync(ct);

    /// <summary>Micro teams I am in now: as advisor or as tax analyst.</summary>
    public async Task<List<Guid>> MyMicroTeamsAsync(Guid me, CancellationToken ct)
    {
        var teams = await db.MicroTeams.AsNoTracking().Include(t => t.Members).Where(t => t.IsActive).ToListAsync(ct);
        return teams.Where(t => t.AdvisorStaffUserId == me || t.CurrentTaxAnalystIds.Contains(me)).Select(t => t.Id).ToList();
    }

    /// <summary>The micro team of the customer's advisor (D-017), or null without advisor or micro team.</summary>
    public async Task<Guid?> MicroTeamOfCustomerAsync(int customerId, CancellationToken ct)
    {
        var assignment = await platform.CustomerAdvisors.SingleOrDefaultAsync(a => a.CustomerId == customerId, ct);
        if (assignment is null) return null;
        return await db.MicroTeams.Where(t => t.IsActive && t.AdvisorPlatformUserId == assignment.AdvisorId).Select(t => (Guid?)t.Id).SingleOrDefaultAsync(ct);
    }

    internal async Task<List<CaseSummary>> SummariesAsync(IReadOnlyList<Case> cases, CancellationToken ct)
    {
        if (cases.Count == 0) return [];
        var typeIds = cases.Select(c => c.CaseTypeId).Distinct().ToList();
        var types = await db.Set<CaseType>().AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var stages = await db.Set<CaseStage>().AsNoTracking().Where(s => typeIds.Contains(s.CaseTypeId)).ToDictionaryAsync(s => s.Id, ct);
        // Activations of sales imported from AC follow AC too (REQ-SYN-003).
        var oppKeys = cases.Where(c => c.SourceKey?.StartsWith("opportunity:", StringComparison.Ordinal) == true).Select(c => c.SourceKey!).ToList();
        var oppIds = oppKeys.Select(k => long.TryParse(k["opportunity:".Length..], out var v) ? v : 0).ToList();
        var acActivations = oppIds.Count == 0 ? [] : (await db.Set<Crm.Opportunity>().AsNoTracking().Where(o => oppIds.Contains(o.Id) && o.AcDealId != null)
            .Select(o => o.Id).ToListAsync(ct)).Select(id => $"opportunity:{id}").ToHashSet();
        var customerIds = cases.Select(c => c.CustomerId).Distinct().ToList();
        var customers = await platform.Customers.Where(c => customerIds.Contains(c.CustomerId)).ToDictionaryAsync(c => c.CustomerId, ct);
        var teamIds = cases.Where(c => c.MicroTeamId is not null).Select(c => c.MicroTeamId!.Value).Distinct().ToList();
        var teams = await db.MicroTeams.AsNoTracking().Where(t => teamIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var people = await PeopleAsync(cases.Where(c => c.ResponsibleStaffUserId is not null).Select(c => c.ResponsibleStaffUserId!.Value), ct);
        var anyOpen = cases.Any(c => c.ClosedAt is null);
        var targets = anyOpen ? await TargetsAsync(ct) : (DefaultStartDays, DefaultStuckDays);
        var calendar = anyOpen ? (await calendarSource.ConfigAsync(ct)).Calendar : null;
        var now = clock.GetUtcNow();
        return cases.Select(c =>
        {
            var stage = stages.GetValueOrDefault(c.StageId);
            var customer = customers.GetValueOrDefault(c.CustomerId);
            var customerName = customer is null ? $"Cliente {c.CustomerId}"
                : !string.IsNullOrWhiteSpace(customer.BusinessName) ? customer.BusinessName! : $"{customer.FirstName} {customer.LastName}".Trim();
            return new CaseSummary(c.Id, c.Number, c.CaseTypeId, types.GetValueOrDefault(c.CaseTypeId)?.Name ?? "—", c.StageId, stage?.Name ?? "—",
                c.ServiceName, new CustomerRefView(c.CustomerId, customerName, customer?.Email),
                c.MicroTeamId is { } t ? new MicroTeamRefView(t, teams.GetValueOrDefault(t, "—")) : null,
                c.ResponsibleStaffUserId is { } r ? people.GetValueOrDefault(r) : null, c.TaxYear, c.Source, c.OpenedAt, c.StageEnteredAt, c.StartedAt,
                c.ClosedAt, calendar is null ? null : Evaluate(c, stage, targets, calendar, now), c.Version)
            { ManagedBy = guard.ManagedBy(c.Source == CaseSource.ActiveCampaign || (c.SourceKey is { } k && acActivations.Contains(k)), c.ClickUpId != null) };
        }).ToList();
    }

    /// <summary>
    /// Start: still in the first stage, from opening. Stuck: in the current stage, from entering it. Neither while waiting for the customer
    /// or once closed. Working days of the office calendar (BusinessHours, Holidays), also with the support module off.
    /// </summary>
    internal static CaseSlaView? Evaluate(Case c, CaseStage? stage, (int Start, int Stuck) targets, SupportCalendar calendar, DateTimeOffset now)
    {
        if (c.ClosedAt is not null || stage is null || stage.WaitingOnCustomer || stage.IsFinal) return null;
        var perDay = calendar.MinutesPerWorkingDay;
        if (perDay <= 0) return null;
        var (kind, since, target) = c.StartedAt is null ? (CaseSlaKind.Start, c.OpenedAt, targets.Start) : (CaseSlaKind.Stuck, c.StageEnteredAt, targets.Stuck);
        if (target <= 0) return null;
        var elapsed = calendar.WorkingMinutes(since, now) / perDay;
        var state = elapsed >= target ? CaseSlaState.Breached : elapsed >= target * WarningShare ? CaseSlaState.Warning : CaseSlaState.Ok;
        return new CaseSlaView(kind, (int)Math.Floor(elapsed), target, state);
    }

    private async Task<(int Start, int Stuck)> TargetsAsync(CancellationToken ct)
    {
        var settings = await db.Set<AppSetting>().AsNoTracking().Where(s => s.Key == StartDaysKey || s.Key == StuckDaysKey).ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        int Read(string key, int fallback) => settings.TryGetValue(key, out var v) && int.TryParse(v, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : fallback;
        return (Read(StartDaysKey, DefaultStartDays), Read(StuckDaysKey, DefaultStuckDays));
    }

    private async Task<Dictionary<Guid, PersonView>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.StaffUsers.AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new PersonView(s.Id, s.DisplayName), ct);
    }

    private async Task<Case> LoadAsync(long id, CancellationToken ct) =>
        await db.Set<Case>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Pratica");

    private async Task<CaseNote> LoadNoteAsync(long caseId, Guid noteId, CancellationToken ct)
    {
        var note = await db.Set<CaseNote>().Include(n => n.Mentions).SingleOrDefaultAsync(n => n.Id == noteId && n.CaseId == caseId, ct)
                   ?? throw HubException.NotFound("Nota");
        if (note.DeletedAt is not null) throw HubException.NotFound("Nota");
        return note;
    }

    private async Task<CaseType> RequireTypeAsync(Guid id, CancellationToken ct) =>
        await db.Set<CaseType>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw HubException.Validation("Tipo di pratica non valido.");

    private async Task RequireCustomerAsync(int customerId, CancellationToken ct)
    {
        if (!await platform.Customers.AnyAsync(c => c.CustomerId == customerId, ct)) throw HubException.Validation("Cliente non trovato.");
    }

    private async Task RequireSuperAdminAsync(Guid me, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Solo un Super Amministratore configura tipi, fasi e prodotti delle pratiche.");
    }

    private async Task RequireAuthorOrSuperAdminAsync(Guid me, CaseNote note, CancellationToken ct)
    {
        if (note.AuthorStaffUserId == me || await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct)) return;
        throw HubException.Forbidden("Solo l'autore o un Super Amministratore può modificare o cancellare la nota.");
    }

    private async Task<IReadOnlySet<Guid>> ValidMentionsAsync(Guid me, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var ids = (mentions ?? []).Where(id => id != me).ToHashSet();
        if (ids.Count == 0) return ids;
        if (ids.Count > 20) throw HubException.Validation("Si possono menzionare al massimo 20 persone in una nota.");
        var active = await db.StaffUsers.Where(s => ids.Contains(s.Id) && s.IsActive).Select(s => s.Id).ToListAsync(ct);
        if (active.Count != ids.Count) throw HubException.Validation("Si possono menzionare solo persone attive del personale.");
        return ids;
    }

    private async Task NotifyMentionedAsync(Guid me, Case c, CaseNote note, IReadOnlyList<Guid> mentioned, CancellationToken ct)
    {
        if (mentioned.Count == 0) return;
        var author = await db.StaffUsers.Where(s => s.Id == me).Select(s => s.DisplayName).SingleOrDefaultAsync(ct) ?? "Una persona del personale";
        foreach (var person in mentioned)
            await notifications.NotifyAsync(person, NotificationKind.Mention, $"{author} ti ha menzionato nella pratica {c.Number}", note.Body,
                $"/pratiche/{c.Id}", c.CustomerId, me, $"case-mention:{note.Id}:{person}", ct);
    }

    private static CaseTypeView TypeView(CaseType t, IEnumerable<CaseStage> stages) =>
        new(t.Id, t.Code, t.Name, t.IsActive, stages.Where(s => s.CaseTypeId == t.Id).OrderBy(s => s.SortOrder).Select(StageOf).ToList(), t.Version);

    private static StageView StageOf(CaseStage s) => new(s.Id, s.Name, s.SortOrder, s.IsFinal, s.WaitingOnCustomer, s.PlatformStep, s.IsActive);

    private static CaseProductView ProductView(CaseProduct p) => new(p.Id, p.WooProductId, p.WooVariationId, p.CaseTypeId, p.ServiceName, p.IsActive, p.Version);

    private CaseNoteView NoteView(CaseNote n, IReadOnlyDictionary<Guid, PersonView> people) =>
        new(n.Id, n.Body, n.AuthorStaffUserId is { } a ? people.GetValueOrDefault(a) : null, n.Source,
            n.Mentions.Select(m => people.GetValueOrDefault(m.StaffUserId)).Where(p => p is not null).Select(p => p!).OrderBy(p => p.Name).ToList(),
            n.CreatedAt, n.EditedAt, n.Version) { ManagedBy = guard.ManagedBy(n.AcNoteId != null, false) };

    private static string SourceLabel(CaseSource s) => s switch
    {
        CaseSource.Order => "Dall'ordine pagato",
        CaseSource.Platform => "Dalla Piattaforma",
        CaseSource.ActiveCampaign => "Importata da ActiveCampaign",
        CaseSource.Opportunity => "Dalla vendita vinta",
        _ => "Creata a mano",
    };
}
