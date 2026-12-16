using System.Diagnostics;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConsulensHub.Core.Modules.Tasks;

/// <summary>
/// Attachments of cases and tasks (REQ-PRA-008, REQ-ATT-005, B.12): upload onto a case or task with the antivirus check of D-094,
/// list, download only when clean (each download goes in the access log, D-025), removal. Files live in their own folder.
/// </summary>
public sealed class WorkAttachmentService(HubDbContext db, IAttachmentScanner scanner, AttachmentService supportAttachments, TimeProvider clock,
    ILogger<WorkAttachmentService> logger)
{
    /// <summary>A sub-folder of the attachments folder: separate from chat and ticket files.</summary>
    public string Folder => Path.Combine(supportAttachments.Folder, "work");

    public async Task<WorkAttachmentView> UploadAsync(Guid me, WorkAttachmentOwner ownerType, long ownerId, string? fileName, string? contentType,
        Stream content, CancellationToken ct)
    {
        await CustomerOfOwnerAsync(ownerType, ownerId, ct); // the case or task must exist
        var count = await db.Set<WorkAttachment>().CountAsync(a => a.OwnerType == ownerType && a.OwnerId == ownerId && a.DeletedAt == null, ct);
        if (count >= WorkAttachment.MaxPerOwner) throw HubException.Validation($"Al massimo {WorkAttachment.MaxPerOwner} file per pratica o attività.");

        var id = Guid.CreateVersion7();
        var name = AttachmentService.CleanFileName(fileName);
        var stored = await AttachmentService.StoreAsync(Folder, id, content, logger, ct);
        var path = Path.Combine(Folder, stored.StoragePath);
        var now = clock.GetUtcNow();
        var attachment = WorkAttachment.Create(id, ownerType, ownerId, me, name, contentType, stored, now);
        var status = await scanner.ScanAsync(path, ct);
        attachment.Scanned(status, clock.GetUtcNow());
        if (status == AttachmentScanStatus.Infected)
        {
            logger.LogWarning("Allegato di lavoro {AttachmentId} bloccato dall'antivirus.", id);
            AttachmentService.TryDelete(path, logger); // the row stays so the person sees the warning
        }
        db.Set<WorkAttachment>().Add(attachment);
        if (ownerType == WorkAttachmentOwner.Case)
            db.Set<CaseEvent>().Add(CaseEvent.Create(ownerId, CaseEventKind.AttachmentAdded, null, name, me, null, now));
        await db.SaveChangesAsync(ct);
        return WorkAttachmentView.Of(attachment);
    }

    /// <summary>A file for a chat message not yet sent (REQ-PRJ-303): same limits and antivirus; tied to the message when it is posted.</summary>
    public async Task<WorkAttachmentView> UploadForChatAsync(Guid me, string? fileName, string? contentType, Stream content, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddHours(-1);
        if (await db.Set<WorkAttachment>().CountAsync(a => a.UploadedByStaffUserId == me && a.OwnerType == WorkAttachmentOwner.ChatMessage && a.OwnerId == null
            && a.UploadedAt > since, ct) >= WorkAttachment.MaxPerOwner)
            throw HubException.Validation("Troppi file non inviati: invia o annulla i messaggi in corso.");
        var id = Guid.CreateVersion7();
        var name = AttachmentService.CleanFileName(fileName);
        var stored = await AttachmentService.StoreAsync(Folder, id, content, logger, ct);
        var path = Path.Combine(Folder, stored.StoragePath);
        var attachment = WorkAttachment.Create(id, WorkAttachmentOwner.ChatMessage, null, me, name, contentType, stored, clock.GetUtcNow());
        var status = await scanner.ScanAsync(path, ct);
        attachment.Scanned(status, clock.GetUtcNow());
        if (status == AttachmentScanStatus.Infected)
        {
            logger.LogWarning("Allegato della chat {AttachmentId} bloccato dall'antivirus.", id);
            AttachmentService.TryDelete(path, logger);
        }
        db.Set<WorkAttachment>().Add(attachment);
        await db.SaveChangesAsync(ct);
        return WorkAttachmentView.Of(attachment);
    }

    public async Task<IReadOnlyList<WorkAttachmentView>> ListAsync(WorkAttachmentOwner ownerType, long ownerId, CancellationToken ct)
    {
        await CustomerOfOwnerAsync(ownerType, ownerId, ct);
        var rows = await db.Set<WorkAttachment>().AsNoTracking()
            .Where(a => a.OwnerType == ownerType && a.OwnerId == ownerId && a.DeletedAt == null).OrderBy(a => a.UploadedAt).ToListAsync(ct);
        return rows.Select(WorkAttachmentView.Of).ToList();
    }

    /// <summary>Whether the attachment belongs to a case or a task, so the caller can check the matching permission.</summary>
    public async Task<WorkAttachmentOwner> OwnerTypeOfAsync(Guid id, CancellationToken ct) =>
        await db.Set<WorkAttachment>().AsNoTracking().Where(a => a.Id == id && a.DeletedAt == null && a.OwnerId != null)
            .Select(a => (WorkAttachmentOwner?)a.OwnerType).SingleOrDefaultAsync(ct) ?? throw HubException.NotFound("Allegato");

    public async Task<AttachmentContent> OpenAsync(Guid me, Guid id, CancellationToken ct)
    {
        var a = await db.Set<WorkAttachment>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null && x.OwnerId != null, ct)
                ?? throw HubException.NotFound("Allegato");
        var customerId = await CustomerOfOwnerAsync(a.OwnerType, a.OwnerId!.Value, ct);
        var content = AttachmentService.OpenChecked(Folder, a.StoragePath, a.ScanStatus, a.FileName, a.SizeBytes, a.ImageType);
        db.AccessLog.Add(AccessLogEntry.Create(clock.GetUtcNow(), me, customerId, "WorkAttachment", Activity.Current?.TraceId.ToString(), id.ToString()));
        await db.SaveChangesAsync(ct);
        return content;
    }

    /// <summary>Removes the file from disk and marks the row deleted (kept for the history).</summary>
    public async Task DeleteAsync(Guid me, Guid id, CancellationToken ct)
    {
        var a = await db.Set<WorkAttachment>().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null && x.OwnerId != null, ct)
                ?? throw HubException.NotFound("Allegato");
        var now = clock.GetUtcNow();
        a.Delete(me, now);
        if (a.OwnerType == WorkAttachmentOwner.Case)
            db.Set<CaseEvent>().Add(CaseEvent.Create(a.OwnerId!.Value, CaseEventKind.AttachmentRemoved, a.FileName, null, me, null, now));
        await db.SaveChangesAsync(ct);
        AttachmentService.TryDelete(Path.Combine(Folder, a.StoragePath), logger);
    }

    private async Task<int?> CustomerOfOwnerAsync(WorkAttachmentOwner ownerType, long ownerId, CancellationToken ct)
    {
        if (ownerType == WorkAttachmentOwner.ChatMessage) return null; // the channel is checked by ChatService first
        if (ownerType == WorkAttachmentOwner.Case)
        {
            var c = await db.Set<Case>().AsNoTracking().Where(x => x.Id == ownerId).Select(x => new { x.CustomerId }).SingleOrDefaultAsync(ct)
                    ?? throw HubException.NotFound("Pratica");
            return c.CustomerId;
        }
        var t = await db.Set<WorkTask>().AsNoTracking().Where(x => x.Id == ownerId && x.DeletedAt == null).Select(x => new { x.CustomerId }).SingleOrDefaultAsync(ct)
                ?? throw HubException.NotFound("Attività");
        return t.CustomerId;
    }
}
