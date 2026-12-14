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

    public sealed record Definition(string Code, string Group, string Label);

    public static readonly IReadOnlyList<Definition> All =
    [
        new(CustomersRead, "Clienti", "Vedere elenco, scheda e cronologia dei clienti; usare la ricerca"),
        new(CustomersTaxProfile, "Clienti", "Vedere profilo fiscale e deleghe"),
        new(NotesWrite, "Clienti", "Scrivere note e registrare contatti"),
        new(OrganizationManage, "Organizzazione", "Gestire personale, team e micro team"),
        new(AuditRead, "Organizzazione", "Consultare il registro delle modifiche"),
    ];

    public static readonly IReadOnlySet<string> Codes = All.Select(p => p.Code).ToHashSet();
}
