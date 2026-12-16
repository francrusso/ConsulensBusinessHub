using ConsulensHub.Core.Modules.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Tasks;

public enum WorkAttachmentOwner { Case, WorkTask, ChatMessage }

/// <summary>
/// A file of a case or a task (REQ-PRA-008, REQ-ATT-005, DATABASE_SCHEMA B.12): the same rules as chat and ticket attachments
/// (D-094, D-111): 25 MB, antivirus, downloads only, a folder of its own. Uploaded straight onto its case or task.
/// </summary>
public sealed class WorkAttachment
{
    public const int MaxPerOwner = 100;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public WorkAttachmentOwner OwnerType { get; private set; }
    /// <summary>Case id or task id; null until tied (kept for files sent with notes and comments later).</summary>
    public long? OwnerId { get; private set; }
    public Guid UploadedByStaffUserId { get; private set; }
    public string FileName { get; private set; } = "";
    public string? DeclaredContentType { get; private set; }
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = "";
    public string StoragePath { get; private set; } = "";
    public AttachmentScanStatus ScanStatus { get; private set; }
    public DateTimeOffset? ScannedAt { get; private set; }
    public string? ImageType { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public Guid? DeletedByStaffUserId { get; private set; }

    private WorkAttachment() { }

    internal static WorkAttachment Create(Guid id, WorkAttachmentOwner ownerType, long? ownerId, Guid uploadedBy, string fileName, string? contentType,
        StoredFile stored, DateTimeOffset now) => new()
    {
        Id = id,
        OwnerType = ownerType,
        OwnerId = ownerId,
        UploadedByStaffUserId = uploadedBy,
        FileName = fileName,
        DeclaredContentType = contentType is { Length: > 0 and <= 200 } ? contentType : null,
        SizeBytes = stored.SizeBytes,
        Sha256 = stored.Sha256,
        StoragePath = stored.StoragePath,
        ImageType = stored.ImageType,
        ScanStatus = AttachmentScanStatus.Pending,
        UploadedAt = now,
    };

    internal void Scanned(AttachmentScanStatus status, DateTimeOffset now) => (ScanStatus, ScannedAt) = (status, now);

    internal void Delete(Guid by, DateTimeOffset now) => (DeletedAt, DeletedByStaffUserId) = (now, by);

    /// <summary>A chat file uploaded before its message is sent: tied when the message is saved (B.20).</summary>
    internal void TieTo(long ownerId) => OwnerId ??= ownerId;
}

/// <summary>What the Hub shows of a work attachment: never the storage path.</summary>
public sealed record WorkAttachmentView(Guid Id, string FileName, long SizeBytes, AttachmentScanStatus ScanStatus, bool IsImage,
    Guid UploadedByStaffUserId, DateTimeOffset UploadedAt)
{
    internal static WorkAttachmentView Of(WorkAttachment a) =>
        new(a.Id, a.FileName, a.SizeBytes, a.ScanStatus, a.ImageType is not null, a.UploadedByStaffUserId, a.UploadedAt);
}

internal sealed class WorkAttachmentConfiguration : IEntityTypeConfiguration<WorkAttachment>
{
    public void Configure(EntityTypeBuilder<WorkAttachment> builder)
    {
        builder.ToTable("WorkAttachments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.OwnerType).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ScanStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.DeclaredContentType).HasMaxLength(200);
        builder.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(x => x.StoragePath).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ImageType).HasMaxLength(20);
        builder.HasIndex(x => new { x.OwnerType, x.OwnerId });
    }
}
