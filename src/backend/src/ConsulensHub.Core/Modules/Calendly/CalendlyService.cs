using System.Globalization;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Calendly;

public sealed record CalendlyBookingView(long Id, string EventTypeName, string InviteeEmail, string? InviteeName, DateTimeOffset StartAt, DateTimeOffset EndAt,
    BookingState State, DateTimeOffset? CanceledAt);

/// <summary>
/// Calls booked with Calendly (D-128, REQ-AUT-008). Each webhook updates the booking of its invitee: booked, canceled, not held. The event for the
/// automations is raised only when the state really changes, so a webhook sent twice starts nothing twice. A cancellation made to reschedule
/// raises nothing: the new booking arrives as its own "booked". Only email, name, event type, times and state are kept (SECURITY §14.5).
/// </summary>
public sealed class CalendlyService(HubDbContext db, PlatformDbContext platform, TimeProvider clock)
{
    public async Task<bool> ApplyAsync(string eventName, JsonElement payload, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        switch (eventName)
        {
            case "invitee.created":
            case "invitee.canceled":
            {
                var uri = Str(payload, "uri");
                var email = Str(payload, "email")?.Trim().ToLowerInvariant();
                if (uri is null || email is not { Length: > 3 } || !payload.TryGetProperty("scheduled_event", out var ev)) return false;
                var booking = await db.Set<CalendlyBooking>().SingleOrDefaultAsync(b => b.InviteeUri == uri, ct);
                var isNew = booking is null;
                if (booking is null) db.Set<CalendlyBooking>().Add(booking = CalendlyBooking.Create(Cut(uri, 300), now));
                var (customerId, contactId) = await PersonOfAsync(email, ct);
                booking.Set(Cut(Str(ev, "event_type") ?? "", 300), Str(ev, "name") ?? "Call", Cut(email, 320), Str(payload, "name"),
                    Date(ev, "start_time") ?? now, Date(ev, "end_time") ?? now, customerId, contactId, now);
                var canceled = eventName == "invitee.canceled" || Str(payload, "status") == "canceled";
                var rescheduled = payload.TryGetProperty("rescheduled", out var r) && r.ValueKind == JsonValueKind.True;
                string? kind = null;
                if (canceled) { if (booking.MoveTo(BookingState.Canceled, now) && !rescheduled) kind = AutomationEventKinds.CallCanceled; }
                else if (isNew) kind = AutomationEventKinds.CallBooked;
                else if (booking.MoveTo(BookingState.Scheduled, now)) kind = AutomationEventKinds.CallBooked;
                await RaiseAsync(booking, kind, isNew, now, ct);
                return true;
            }
            case "invitee_no_show.created":
            case "invitee_no_show.deleted":
            {
                var invitee = Str(payload, "invitee");
                if (invitee is null) return false;
                var booking = await db.Set<CalendlyBooking>().SingleOrDefaultAsync(b => b.InviteeUri == invitee, ct);
                if (booking is null) return false; // the booking was never received: nothing to mark
                var noShow = eventName == "invitee_no_show.created";
                var changed = booking.MoveTo(noShow ? BookingState.NoShow : BookingState.Scheduled, now);
                await RaiseAsync(booking, changed && noShow ? AutomationEventKinds.CallNoShow : null, false, now, ct);
                return true;
            }
            default:
                return false;
        }
    }

    public async Task<IReadOnlyList<CalendlyBookingView>> ListAsync(int? customerId, long? contactId, CancellationToken ct)
    {
        if (customerId is null && contactId is null) throw HubException.Validation("Indicare il cliente o il contatto.");
        var q = db.Set<CalendlyBooking>().AsNoTracking();
        q = customerId is { } c ? q.Where(b => b.CustomerId == c) : q.Where(b => b.ContactId == contactId);
        return await q.OrderByDescending(b => b.StartAt).Take(200)
            .Select(b => new CalendlyBookingView(b.Id, b.EventTypeName, b.InviteeEmail, b.InviteeName, b.StartAt, b.EndAt, b.State, b.CanceledAt))
            .ToListAsync(ct);
    }

    private async Task RaiseAsync(CalendlyBooking booking, string? kind, bool isNew, DateTimeOffset now, CancellationToken ct)
    {
        if (kind is not null)
        {
            var payload = new Dictionary<string, object?>
            {
                ["email"] = booking.InviteeEmail, ["eventTypeUri"] = booking.EventTypeUri, ["eventTypeName"] = booking.EventTypeName, ["startAt"] = booking.StartAt,
            };
            if (isNew) db.RaiseLater(kind, AutomationSubject.CalendlyBooking, () => booking.Id, booking.CustomerId, booking.ContactId, payload, now);
            else db.Raise(kind, AutomationSubject.CalendlyBooking, booking.Id, booking.CustomerId, booking.ContactId, payload, now);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The sales contact with the same email (and its customer), otherwise the Platform customer with that email.</summary>
    private async Task<(int? CustomerId, long? ContactId)> PersonOfAsync(string email, CancellationToken ct)
    {
        var contact = await db.Set<CrmContact>().Where(c => c.Email == email).Select(c => new { c.Id, c.CustomerId }).FirstOrDefaultAsync(ct);
        var customer = contact?.CustomerId
                       ?? await platform.Customers.Where(c => c.Email == email).OrderBy(c => c.CustomerId).Select(c => (int?)c.CustomerId).FirstOrDefaultAsync(ct);
        return (customer, contact?.Id);
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static DateTimeOffset? Date(JsonElement e, string name) =>
        Str(e, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d.ToUniversalTime() : null;

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
}
