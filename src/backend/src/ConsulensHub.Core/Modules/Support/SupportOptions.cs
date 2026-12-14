namespace ConsulensHub.Core.Modules.Support;

/// <summary>
/// The support module (D-003, D-040): off unless the deploy turns it on. With it off, no menu, no API (404), no realtime,
/// no mailbox reading. Values here are deploy configuration; hours and holidays are in the database (D-038).
/// </summary>
public sealed class SupportOptions
{
    public const string SectionName = "Modules:Support";

    public bool Enabled { get; set; }

    /// <summary>Days after "Risolta" before the automatic closing (D-096).</summary>
    public int AutoCloseDays { get; set; } = 7;

    /// <summary>Time zone of the office hours (D-035).</summary>
    public string TimeZone { get; set; } = "Europe/Rome";

    /// <summary>Version of the privacy text the website visitor accepts (D-095).</summary>
    public string ConsentTextVersion { get; set; } = "2026-12";

    /// <summary>Pages that may show the widget in an iframe (SECURITY §11.3).</summary>
    public string[] WidgetAllowedOrigins { get; set; } = [];

    public int CustomerSessionHours { get; set; } = 12;
    public int VisitorSessionDays { get; set; } = 30;
}
