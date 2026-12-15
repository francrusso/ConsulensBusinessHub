namespace ConsulensHub.Core.Modules.Support.Import;

/// <summary>Configuration "Modules:Support:TidioImport" of the Tidio history import (D-112, MIGRATION_PLAN.md).</summary>
public sealed class TidioImportOptions
{
    public const string SectionName = "Modules:Support:TidioImport";

    /// <summary>Two chat messages further apart than this start a new conversation.</summary>
    public int SessionGapHours { get; set; } = 24;

    /// <summary>Senders of the CSV that are Tidio automations (Flow names), not people: their lines become system messages.</summary>
    public string[] AutomaticSenders { get; set; } = [];

    /// <summary>The only hosts files are downloaded from: a CSV can never make the server call another address.</summary>
    public string[] FileHosts { get; set; } = ["tidio-files-prod.s3.eu-west-1.amazonaws.com"];

    /// <summary>Email domains whose senders are operators (besides the Hub mailboxes and the staff), e.g. the domain Tidio sent replies from.</summary>
    public string[] AgentEmailDomains { get; set; } = [];

    /// <summary>Pause between two Gmail threads, to stay well under the Gmail API limits.</summary>
    public int GmailPauseMilliseconds { get; set; } = 200;
}
