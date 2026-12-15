using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Support;

public enum AttachmentUploaderKind { Staff, Customer, Visitor, Email }
public enum AttachmentScanStatus { Pending, Clean, Infected, Failed }

/// <summary>
/// A file attached to a chat or ticket (REQ-SUP-015, D-094). Any type, at most 25 MB; the bytes live on disk outside
/// the site and the database under a random name, and can be downloaded only once the antivirus said <see cref="AttachmentScanStatus.Clean"/>.
/// Uploaded first, then tied to a message when the message is sent.
/// </summary>
public sealed class SupportAttachment
{
    public const long MaxBytes = 25L * 1024 * 1024;
    public const int MaxPerMessage = 10;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long? ConversationId { get; private set; }
    public long? MessageId { get; private set; }
    public AttachmentUploaderKind UploadedByKind { get; private set; }
    /// <summary>Staff user id or widget session id, as text.</summary>
    public string UploadedBy { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public string? DeclaredContentType { get; private set; }
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = "";
    /// <summary>File name inside the attachments folder (random, never the customer's name).</summary>
    public string StoragePath { get; private set; } = "";
    public AttachmentScanStatus ScanStatus { get; private set; }
    public DateTimeOffset? ScannedAt { get; private set; }
    /// <summary>Image type verified from the first bytes (PNG, JPEG, GIF, WebP): only these get a preview.</summary>
    public string? ImageType { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }

    private SupportAttachment() { }

    internal static SupportAttachment Create(Guid id, AttachmentUploaderKind kind, string uploadedBy, string fileName, string? contentType,
        long size, string sha256, string storagePath, string? imageType, DateTimeOffset now) => new()
    {
        Id = id,
        UploadedByKind = kind,
        UploadedBy = uploadedBy,
        FileName = fileName,
        DeclaredContentType = contentType is { Length: > 0 and <= 200 } ? contentType : null,
        SizeBytes = size,
        Sha256 = sha256,
        StoragePath = storagePath,
        ImageType = imageType,
        ScanStatus = AttachmentScanStatus.Pending,
        UploadedAt = now,
    };

    internal void Scanned(AttachmentScanStatus status, DateTimeOffset now)
    {
        ScanStatus = status;
        ScannedAt = now;
    }

    internal void AttachTo(long conversationId, long messageId)
    {
        ConversationId = conversationId;
        MessageId = messageId;
    }
}

/// <summary>What the Hub and the widget show of an attachment: never the storage path.</summary>
public sealed record AttachmentView(Guid Id, string FileName, long SizeBytes, AttachmentScanStatus ScanStatus, bool IsImage)
{
    internal static AttachmentView Of(SupportAttachment a) => new(a.Id, a.FileName, a.SizeBytes, a.ScanStatus, a.ImageType is not null);
}

internal sealed class SupportAttachmentConfiguration : IEntityTypeConfiguration<SupportAttachment>
{
    public void Configure(EntityTypeBuilder<SupportAttachment> builder)
    {
        builder.ToTable("SupportAttachments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.UploadedByKind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ScanStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.UploadedBy).HasMaxLength(64).IsRequired();
        builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.DeclaredContentType).HasMaxLength(200);
        builder.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(x => x.StoragePath).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ImageType).HasMaxLength(20);
        builder.HasIndex(x => x.MessageId);
        builder.HasIndex(x => new { x.UploadedBy, x.MessageId });
        builder.HasIndex(x => new { x.MessageId, x.UploadedAt });
    }
}
