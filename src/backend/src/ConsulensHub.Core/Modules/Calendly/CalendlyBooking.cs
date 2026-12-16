using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Calendly;

public enum BookingState { Scheduled, Canceled, NoShow }

/// <summary>
/// A call booked with Calendly (D-128, REQ-AUT-008), linked by email to the contact or customer. The answers to the Calendly questions are not
/// stored (SECURITY §14.5).
/// </summary>
public sealed class CalendlyBooking
{
    public long Id { get; private set; }
    public string InviteeUri { get; private set; } = "";
    public string EventTypeUri { get; private set; } = "";
    public string EventTypeName { get; private set; } = "";
    public string InviteeEmail { get; private set; } = "";
    public string? InviteeName { get; private set; }
    public DateTimeOffset StartAt { get; private set; }
    public DateTimeOffset EndAt { get; private set; }
    public BookingState State { get; private set; }
    public DateTimeOffset? CanceledAt { get; private set; }
    public int? CustomerId { get; private set; }
    public long? ContactId { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    internal static CalendlyBooking Create(string inviteeUri, DateTimeOffset now) => new() { InviteeUri = inviteeUri, ReceivedAt = now, UpdatedAt = now };

    internal void Set(string eventTypeUri, string eventTypeName, string email, string? name, DateTimeOffset start, DateTimeOffset end, int? customerId,
        long? contactId, DateTimeOffset now)
    {
        EventTypeUri = eventTypeUri; EventTypeName = Cut(eventTypeName, 200); InviteeEmail = email; InviteeName = name is null ? null : Cut(name, 200);
        StartAt = start; EndAt = end; CustomerId = customerId; ContactId = contactId; UpdatedAt = now;
    }

    /// <summary>True when the state changed (the event is raised once).</summary>
    internal bool MoveTo(BookingState state, DateTimeOffset now)
    {
        if (State == state) return false;
        State = state;
        if (state == BookingState.Canceled) CanceledAt = now;
        UpdatedAt = now;
        return true;
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
}

internal sealed class CalendlyBookingConfiguration : IEntityTypeConfiguration<CalendlyBooking>
{
    public void Configure(EntityTypeBuilder<CalendlyBooking> e)
    {
        e.ToTable("CalendlyBookings");
        e.HasKey(x => x.Id);
        e.Property(x => x.InviteeUri).HasMaxLength(300);
        e.Property(x => x.EventTypeUri).HasMaxLength(300);
        e.Property(x => x.EventTypeName).HasMaxLength(200);
        e.Property(x => x.InviteeEmail).HasMaxLength(320);
        e.Property(x => x.InviteeName).HasMaxLength(200);
        e.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        e.HasIndex(x => x.InviteeUri).IsUnique();
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.ContactId);
        e.HasIndex(x => x.InviteeEmail);
    }
}
