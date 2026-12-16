namespace ConsulensHub.Core.Modules.Access;

/// <summary>
/// Catalogue of the granular permissions (D-025 point 3, REQ-ORG-004). They exist in the model but are configured
/// open: the default role "Personale" has all of them, so restricting later is configuration, not development.
/// A Super Administrator always has every permission.
/// </summary>
public static class Permissions
{
    public const string CustomersRead = "customers.read";
    public const string CustomersTaxProfile = "customers.taxProfile";
    public const string NotesWrite = "notes.write";
    public const string OrganizationManage = "organization.manage";
    public const string AuditRead = "audit.read";
    public const string SupportRead = "support.read";
    public const string SupportReply = "support.reply";
    public const string SupportConfigure = "support.configure";
    public const string CasesRead = "cases.read";
    public const string CasesWrite = "cases.write";
    public const string CasesConfigure = "cases.configure";
    public const string TasksRead = "tasks.read";
    public const string TasksWrite = "tasks.write";
    public const string CrmRead = "crm.read";
    public const string CrmWrite = "crm.write";
    public const string CrmConfigure = "crm.configure";
    public const string ProjectsRead = "projects.read";
    public const string ProjectsWrite = "projects.write";
    public const string ProjectsManage = "projects.manage";
    public const string EmailSend = "email.send";
    public const string CampaignsManage = "campaigns.manage";
    public const string AutomationsRead = "automations.read";
    public const string AutomationsManage = "automations.manage";
    public const string TimeReport = "time.report";
    public const string ChatAudit = "chat.audit";

    public sealed record Definition(string Code, string Group, string Label);

    public static readonly IReadOnlyList<Definition> All =
    [
        new(CustomersRead, "Clienti", "Vedere elenco, scheda e cronologia dei clienti; usare la ricerca"),
        new(CustomersTaxProfile, "Clienti", "Vedere profilo fiscale e deleghe"),
        new(NotesWrite, "Clienti", "Scrivere note e registrare contatti"),
        new(OrganizationManage, "Organizzazione", "Gestire personale, team e micro team"),
        new(AuditRead, "Organizzazione", "Consultare il registro delle modifiche"),
        new(SupportRead, "Assistenza", "Vedere coda e conversazioni di assistenza"),
        new(SupportReply, "Assistenza", "Rispondere ai clienti, scrivere note, prendere in carico e chiudere"),
        new(SupportConfigure, "Assistenza", "Configurare categorie, tag, orari e risposte predefinite"),
        new(CasesRead, "Pratiche", "Vedere bacheca, elenco e dettaglio delle pratiche"),
        new(CasesWrite, "Pratiche", "Creare pratiche, cambiarne fase, responsabile e micro team, scrivere note"),
        new(CasesConfigure, "Pratiche", "Configurare tipi di pratica, fasi e prodotti abbinati"),
        new(TasksRead, "Attività", "Vedere le attività"),
        new(TasksWrite, "Attività", "Creare, modificare e completare attività; commentare"),
        new(CrmRead, "Vendite", "Vedere lead, opportunità, note di vendita e statistiche"),
        new(CrmWrite, "Vendite", "Creare e modificare opportunità, cambiarne fase e commerciale, scrivere note"),
        new(CrmConfigure, "Vendite", "Configurare i commerciali e importare da ActiveCampaign"),
        new(ProjectsRead, "Progetti", "Vedere spazi, progetti e il loro avanzamento"),
        new(ProjectsWrite, "Progetti", "Creare e modificare progetti e i loro stati"),
        new(ProjectsManage, "Progetti", "Creare, modificare e archiviare gli spazi (solo Super Amministratore)"),
        new(EmailSend, "Email", "Scrivere email ai clienti e ai lead con il proprio account Gmail"),
        new(CampaignsManage, "Email", "Preparare e inviare email massive (da dare solo esplicitamente)"),
        new(AutomationsRead, "Automazioni", "Vedere le automazioni e le loro esecuzioni"),
        new(AutomationsManage, "Automazioni", "Creare, simulare, attivare e sospendere automazioni (da dare solo esplicitamente)"),
        new(TimeReport, "Progetti", "Vedere il rapporto del tempo per persona (da dare solo esplicitamente, anche al Super Amministratore)"),
        new(ChatAudit, "Progetti", "Aprire in via eccezionale una conversazione diretta della chat, con motivo (da dare solo esplicitamente)"),
    ];

    public static readonly IReadOnlySet<string> Codes = All.Select(p => p.Code).ToHashSet();

    /// <summary>Not in the default role "Personale": given with a dedicated role.</summary>
    public static readonly IReadOnlySet<string> ExplicitOnly = new HashSet<string> { CampaignsManage, AutomationsManage, TimeReport, ChatAudit };

    /// <summary>Not implied by being a Super Administrator either (SECURITY §16.2): only through a role.</summary>
    public static readonly IReadOnlySet<string> RoleOnly = new HashSet<string> { TimeReport, ChatAudit };
}
