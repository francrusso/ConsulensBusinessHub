using System.Diagnostics;
using System.Security.Cryptography;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>A file just written to the attachments folder: its random name, size, hash and proven image type.</summary>
internal sealed record StoredFile(string StoragePath, long SizeBytes, string Sha256, string? ImageType);

/// <summary>A downloadable attachment: the open file and how to send it.</summary>
public sealed record AttachmentContent(Stream Content, string FileName, long SizeBytes, string? ImageType);

/// <summary>
/// Attachments of chats and tickets (REQ-SUP-015, D-094, SECURITY §11.4): upload with a size limit and an antivirus check,
/// tie to a message, download only when clean (each staff download goes in the access log), clean-up of files never sent.
/// </summary>
public sealed class AttachmentService(HubDbContext db, IAttachmentScanner scanner, IOptions<SupportOptions> options, TimeProvider clock,
    ILogger<AttachmentService> logger)
{
    /// <summary>Files uploaded but never sent are removed after this time.</summary>
    public static readonly TimeSpan UnsentLifetime = TimeSpan.FromHours(24);
    private const int MaxUnsentPerUploader = 20;

    public string Folder
    {
        get
        {
            var configured = options.Value.AttachmentsPath;
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConsulensHub", "attachments")
                : configured;
        }
    }

    /// <summary>Saves the file under a random name, checks it with the antivirus and records it. Infected or unchecked files stay blocked.</summary>
    public async Task<AttachmentView> UploadAsync(AttachmentUploaderKind kind, string uploadedBy, string? fileName, string? contentType,
        Stream content, CancellationToken ct)
    {
        var name = CleanFileName(fileName);
        var unsent = await db.Set<SupportAttachment>().CountAsync(a => a.UploadedBy == uploadedBy && a.MessageId == null, ct);
        if (unsent >= MaxUnsentPerUploader) throw HubException.Validation("Troppi file caricati e non ancora inviati: invia il messaggio o riprova più tardi.");

        var id = Guid.CreateVersion7();
        var stored = await StoreAsync(Folder, id, content, logger, ct);
        var path = Path.Combine(Folder, stored.StoragePath);
        var attachment = SupportAttachment.Create(id, kind, uploadedBy, name, contentType, stored.SizeBytes, stored.Sha256, stored.StoragePath, stored.ImageType, clock.GetUtcNow());
        var status = await scanner.ScanAsync(path, ct);
        attachment.Scanned(status, clock.GetUtcNow());
        if (status == AttachmentScanStatus.Infected)
        {
            logger.LogWarning("Allegato {AttachmentId} bloccato dall'antivirus.", id);
            TryDelete(path, logger); // never kept on disk; the row stays so the operator sees the warning
        }
        db.Set<SupportAttachment>().Add(attachment);
        await db.SaveChangesAsync(ct);
        return AttachmentView.Of(attachment);
    }

    /// <summary>
    /// Ties the uploader's files to a message just added (not yet saved). Only files the same uploader sent, not already used,
    /// and found clean; at most <see cref="SupportAttachment.MaxPerMessage"/>.
    /// </summary>
    internal async Task<IReadOnlyList<SupportAttachment>> TakeForMessageAsync(string uploadedBy, IReadOnlyCollection<Guid>? ids, CancellationToken ct)
    {
        var wanted = ids?.Distinct().ToList() ?? [];
        if (wanted.Count == 0) return [];
        if (wanted.Count > SupportAttachment.MaxPerMessage) throw HubException.Validation($"Al massimo {SupportAttachment.MaxPerMessage} file per messaggio.");
        var rows = await db.Set<SupportAttachment>().Where(a => wanted.Contains(a.Id) && a.UploadedBy == uploadedBy && a.MessageId == null).ToListAsync(ct);
        if (rows.Count != wanted.Count) throw HubException.Validation("Uno dei file non è più disponibile: caricalo di nuovo.");
        if (rows.FirstOrDefault(a => a.ScanStatus != AttachmentScanStatus.Clean) is { } blocked)
            throw HubException.Validation(blocked.ScanStatus == AttachmentScanStatus.Infected
                ? $"Il file «{blocked.FileName}» è stato bloccato dall'antivirus e non si può inviare."
                : $"Il controllo antivirus del file «{blocked.FileName}» non è riuscito: non si può inviare.");
        return rows.OrderBy(a => wanted.IndexOf(a.Id)).ToList();
    }

    internal static void Attach(IEnumerable<SupportAttachment> attachments, SupportMessage message)
    {
        foreach (var a in attachments) a.AttachTo(message.ConversationId, message.Id);
    }

    /// <summary>Attachments of the given messages, by message.</summary>
    internal async Task<ILookup<long, AttachmentView>> ForMessagesAsync(IReadOnlyCollection<long> messageIds, CancellationToken ct)
    {
        if (messageIds.Count == 0) return Array.Empty<AttachmentView>().ToLookup(_ => 0L);
        var rows = await db.Set<SupportAttachment>().AsNoTracking().Where(a => a.MessageId != null && messageIds.Contains(a.MessageId.Value))
            .OrderBy(a => a.UploadedAt).ToListAsync(ct);
        return rows.ToLookup(a => a.MessageId!.Value, AttachmentView.Of);
    }

    /// <summary>Download by the staff: only sent, clean files; the download goes in the access log (D-025).</summary>
    public async Task<AttachmentContent> OpenForStaffAsync(Guid me, Guid id, CancellationToken ct)
    {
        var attachment = await db.Set<SupportAttachment>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw HubException.NotFound("Allegato");
        var own = attachment.UploadedByKind == AttachmentUploaderKind.Staff && attachment.UploadedBy == me.ToString();
        if (attachment.ConversationId is null && !own) throw HubException.NotFound("Allegato");
        var customerId = attachment.ConversationId is { } conversationId
            ? await db.Set<SupportConversation>().Where(c => c.Id == conversationId).Select(c => c.CustomerId).SingleOrDefaultAsync(ct)
            : null;
        var content = Open(attachment);
        db.AccessLog.Add(AccessLogEntry.Create(clock.GetUtcNow(), me, customerId, "Attachment", Activity.Current?.TraceId.ToString(), id.ToString()));
        await db.SaveChangesAsync(ct);
        return content;
    }

    /// <summary>Download in the widget: files of messages the session may see (never internal notes), or its own files not yet sent.</summary>
    internal async Task<AttachmentContent> OpenForWidgetAsync(IQueryable<SupportConversation> own, string sessionId, Guid id, CancellationToken ct)
    {
        var attachment = await db.Set<SupportAttachment>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw HubException.NotFound("Allegato");
        var allowed = attachment.MessageId is { } messageId
            ? await own.AnyAsync(c => c.Id == attachment.ConversationId, ct)
              && await db.Set<SupportMessage>().AnyAsync(m => m.Id == messageId && m.Kind != SupportMessageKind.InternalNote && m.DeletedAt == null, ct)
            : attachment.UploadedBy == sessionId;
        if (!allowed) throw HubException.NotFound("Allegato");
        return Open(attachment);
    }

    /// <summary>Removes files uploaded more than <see cref="UnsentLifetime"/> ago and never sent. Returns how many.</summary>
    public async Task<int> RemoveUnsentAsync(CancellationToken ct)
    {
        var limit = clock.GetUtcNow() - UnsentLifetime;
        var rows = await db.Set<SupportAttachment>().Where(a => a.MessageId == null && a.UploadedAt < limit).Take(500).ToListAsync(ct);
        foreach (var a in rows) TryDelete(Path.Combine(Folder, a.StoragePath), logger);
        db.Set<SupportAttachment>().RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    /// <summary>
    /// Writes the upload under a random name in <paramref name="folder"/>, at most 25 MB, computing its SHA-256 and reading the first bytes
    /// for the image type. On any error nothing stays on disk. Shared by chat, ticket and work attachments (D-094, D-111, B.12).
    /// </summary>
    internal static async Task<StoredFile> StoreAsync(string folder, Guid id, Stream content, ILogger logger, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var storage = $"{id:N}.bin";
        var path = Path.Combine(folder, storage);
        long size = 0;
        var head = new byte[12];
        var headLength = 0;
        string sha;
        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    size += read;
                    if (size > SupportAttachment.MaxBytes) throw HubException.Validation("Il file supera i 25 MB.");
                    if (headLength < head.Length)
                    {
                        var copy = Math.Min(read, head.Length - headLength);
                        Array.Copy(buffer, 0, head, headLength, copy);
                        headLength += copy;
                    }
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                sha = Convert.ToHexStringLower(hash.GetHashAndReset());
            }
            if (size == 0) throw HubException.Validation("Il file è vuoto.");
        }
        catch
        {
            TryDelete(path, logger);
            throw;
        }
        return new StoredFile(storage, size, sha, ImageType(head.AsSpan(0, headLength)));
    }

    /// <summary>The open file of a clean attachment; pending, infected or failed checks are refused.</summary>
    internal static AttachmentContent OpenChecked(string folder, string storagePath, AttachmentScanStatus status, string fileName, long size, string? imageType)
    {
        switch (status)
        {
            case AttachmentScanStatus.Pending: throw HubException.Conflict("Il controllo antivirus del file è ancora in corso: riprova tra poco.");
            case AttachmentScanStatus.Infected: throw HubException.Gone("Il file è stato bloccato dall'antivirus.");
            case AttachmentScanStatus.Failed: throw HubException.Gone("Il controllo antivirus del file non è riuscito: il file resta bloccato.");
        }
        var path = Path.Combine(folder, storagePath);
        if (!File.Exists(path)) throw HubException.Gone("Il file non è più disponibile.");
        return new AttachmentContent(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true), fileName, size, imageType);
    }

    internal AttachmentContent Open(SupportAttachment attachment) =>
        OpenChecked(Folder, attachment.StoragePath, attachment.ScanStatus, attachment.FileName, attachment.SizeBytes, attachment.ImageType);

    /// <summary>The customer's file name, kept for the download, without folders or control characters.</summary>
    internal static string CleanFileName(string? fileName)
    {
        var name = Path.GetFileName((fileName ?? "").Replace('\\', '/'));
        name = new string(name.Where(c => !char.IsControl(c) && c is not ('"' or '/' or '\\')).ToArray()).Trim().TrimStart('.');
        if (name.Length == 0) name = "file";
        if (name.Length > 200)
        {
            var extension = Path.GetExtension(name);
            name = name[..(200 - Math.Min(extension.Length, 20))] + extension[..Math.Min(extension.Length, 20)];
        }
        return name;
    }

    /// <summary>The image type proved by the first bytes, not by the name or the declared type: only these are previewed.</summary>
    internal static string? ImageType(ReadOnlySpan<byte> head) => head switch
    {
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x47, 0x49, 0x46, 0x38, (byte)'7' or (byte)'9', 0x61, ..] => "image/gif",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => null,
    };

    internal static void TryDelete(string path, ILogger logger)
    {
        try { File.Delete(path); }
        catch (IOException e) { logger.LogWarning(e, "File allegato non eliminato."); }
        catch (UnauthorizedAccessException e) { logger.LogWarning(e, "File allegato non eliminato."); }
    }
}
