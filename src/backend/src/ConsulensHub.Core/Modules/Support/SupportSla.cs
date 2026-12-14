namespace ConsulensHub.Core.Modules.Support;

/// <summary>Which target applies (D-036): chat, ticket (email or chat started outside office hours) or fiscal question (second level).</summary>
public enum SlaKind { Chat, Ticket, Fiscal }

public enum SlaState { Ok, Warning, Breached }

/// <summary>Working minutes the customer has waited for a reply against the target. Measured and shown, never blocking (D-036).</summary>
public sealed record SlaView(SlaKind Kind, int TargetMinutes, int ElapsedMinutes, SlaState State);

public static class SupportSla
{
    /// <summary>From this share of the target the queue shows the warning colour.</summary>
    public const double WarningShare = 0.75;

    /// <summary>
    /// Null when no target is running: nobody is waiting for us (waiting for the customer suspends the SLA, D-096),
    /// or chat and ticket already had their first reply (their targets are on the first response).
    /// The fiscal target (categories routed to the micro team) applies to every reply the customer is waiting for.
    /// </summary>
    public static SlaView? Evaluate(SupportConversation c, bool fiscalCategory, SupportConfig config, DateTimeOffset now)
    {
        if (c.Status is not (ConversationStatus.New or ConversationStatus.Assigned) || c.AwaitingReplySince is not { } since) return null;
        var kind = fiscalCategory ? SlaKind.Fiscal
            : c.Channel == ConversationChannel.Email || c.OpenedOutOfHours ? SlaKind.Ticket : SlaKind.Chat;
        if (kind != SlaKind.Fiscal && c.FirstResponseAt is not null) return null;

        var target = TargetMinutes(kind, config);
        if (target <= 0) return null; // no office hours configured: nothing to measure
        var elapsed = (int)Math.Floor(config.Calendar.WorkingMinutes(since, now));
        var state = elapsed >= target ? SlaState.Breached : elapsed >= target * WarningShare ? SlaState.Warning : SlaState.Ok;
        return new SlaView(kind, target, elapsed, state);
    }

    /// <summary>The target in working minutes; fiscal days use the average length of an open day (D-107).</summary>
    public static int TargetMinutes(SlaKind kind, SupportConfig config) => kind switch
    {
        SlaKind.Chat => config.Sla.ChatFirstResponseMinutes,
        SlaKind.Ticket => config.Sla.TicketFirstResponseHours * 60,
        _ => (int)Math.Round(config.Sla.FiscalResponseDays * config.Calendar.MinutesPerWorkingDay),
    };
}
