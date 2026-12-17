using ConsulensHub.Core.Common;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Sync;

/// <summary>Configuration "Modules:Sync" of the alignment (SECURITY §18.2).</summary>
public sealed class SyncOptions
{
    public const string SectionName = "Modules:Sync";

    public SyncSystemOptions ActiveCampaign { get; set; } = new();
    public SyncSystemOptions ClickUp { get; set; } = new();
    /// <summary>Minutes between incremental runs (REQ-SYN-001).</summary>
    public int IntervalMinutes { get; set; } = 15;
    /// <summary>Local time (Europe/Rome) of the nightly full run.</summary>
    public string FullAt { get; set; } = "02:30";
    /// <summary>Changes made in the minutes before the last run are read again: clocks and slow writes in the source never lose one.</summary>
    public int OverlapMinutes { get; set; } = 5;
    /// <summary>Without a successful run for longer than this, the system is shown as not updated and the Super Admins are told (REQ-SYN-007).</summary>
    public int StaleHours { get; set; } = 2;

    public bool IsEnabled(string system) => system switch
    {
        SyncSystems.ActiveCampaign => ActiveCampaign.Enabled,
        SyncSystems.ClickUp => ClickUp.Enabled,
        _ => false,
    };
}

public sealed class SyncSystemOptions
{
    /// <summary>On: the Worker aligns the Hub with the system, and what comes from it is read only in the Hub (REQ-SYN-005). Off: switched off (REQ-SYN-008).</summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// Data that comes from a system still aligned is read only in the Hub (REQ-SYN-005): the server refuses the change with 409 source_managed.
/// Notes, tasks and attachments of the Hub stay free.
/// </summary>
public sealed class SourceGuard(IOptionsMonitor<SyncOptions> options)
{
    public bool Manages(string? system) => system is not null && options.CurrentValue.IsEnabled(system);

    /// <summary>The system that manages an item with these ids, while its alignment is on; otherwise null.</summary>
    public string? ManagedBy(bool fromActiveCampaign, bool fromClickUp) =>
        fromActiveCampaign && Manages(SyncSystems.ActiveCampaign) ? SyncSystems.ActiveCampaign
        : fromClickUp && Manages(SyncSystems.ClickUp) ? SyncSystems.ClickUp
        : null;

    public void EnsureEditable(bool fromActiveCampaign, bool fromClickUp)
    {
        if (ManagedBy(fromActiveCampaign, fromClickUp) is { } system) throw HubException.SourceManaged(system);
    }
}
