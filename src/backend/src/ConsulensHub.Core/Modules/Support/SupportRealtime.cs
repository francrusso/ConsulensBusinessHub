namespace ConsulensHub.Core.Modules.Support;

/// <summary>
/// Pushes changes to the people looking at them (SignalR in the API; nothing in the Worker or in tests).
/// Called after the change is saved.
/// </summary>
public interface ISupportRealtime
{
    Task ConversationChangedAsync(ConversationSummary conversation, CancellationToken ct);
    Task MessageAddedAsync(ConversationSummary conversation, SupportMessageView message, CancellationToken ct);
}

internal sealed class NoSupportRealtime : ISupportRealtime
{
    public Task ConversationChangedAsync(ConversationSummary conversation, CancellationToken ct) => Task.CompletedTask;
    public Task MessageAddedAsync(ConversationSummary conversation, SupportMessageView message, CancellationToken ct) => Task.CompletedTask;
}
