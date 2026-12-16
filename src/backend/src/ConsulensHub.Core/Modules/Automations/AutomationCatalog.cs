namespace ConsulensHub.Core.Modules.Automations;

public enum FieldKind { Text, TextArea, Number, Bool, Select, MultiSelect }

/// <summary>
/// One setting of a block. <see cref="Options"/> names the list of values the editor offers and the validation checks (catalog endpoint),
/// "{caseTypeId}" in it means "depends on the value of that other field".
/// </summary>
public sealed record BlockField(string Key, string Label, FieldKind Kind, bool Required = false, string? Options = null, string? Help = null,
    int? Min = null, int? Max = null);

/// <summary>A start, condition or action the editor offers (REQ-AUT-003…006). Subjects: what the automation is about when it starts.</summary>
public sealed record BlockDefinition(string Key, string Label, string Group, IReadOnlyList<BlockField> Fields, string? Help = null,
    bool External = false, IReadOnlyList<AutomationSubject>? Subjects = null);

public static class AutomationCatalog
{
    public static class Options
    {
        public const string Channels = "channels", TaxRegimes = "taxRegimes", OpportunityStages = "opportunityStages", LostReasons = "lostReasons",
            CaseTypes = "caseTypes", CaseStages = "caseStages:{caseTypeId}", Products = "products", Staff = "staff", MicroTeams = "microTeams",
            AcTags = "acTags", AcLists = "acLists", AcFields = "acFields", AcAutomations = "acAutomations", CalendlyEventTypes = "calendlyEventTypes",
            Purposes = "purposes", Assignees = "assignees", EventKinds = "waitEvents", DateFields = "dateFields";
    }

    private static readonly BlockField Products = new("productIds", "Prodotti (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.Products);

    public static readonly IReadOnlyList<BlockDefinition> Starts =
    [
        new(AutomationEventKinds.LeadCreated, "Nuovo lead", "Vendite",
            [new("channels", "Canali (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.Channels),
             new("taxRegimes", "Regimi (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.TaxRegimes),
             new("campaignContains", "La campagna contiene", FieldKind.Text)]),
        new(AutomationEventKinds.OpportunityStageChanged, "Opportunità cambia fase", "Vendite",
            [new("toStages", "Entra in", FieldKind.MultiSelect, true, Options.OpportunityStages),
             new("taxRegimes", "Regimi (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.TaxRegimes),
             new("lostReasons", "Motivi di perdita (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.LostReasons)]),
        new(AutomationEventKinds.CaseCreated, "Nuova pratica", "Pratiche",
            [new("caseTypeId", "Tipo di pratica", FieldKind.Select, true, Options.CaseTypes)]),
        new(AutomationEventKinds.CaseStageChanged, "Pratica cambia fase", "Pratiche",
            [new("caseTypeId", "Tipo di pratica", FieldKind.Select, true, Options.CaseTypes),
             new("stageIds", "Entra in", FieldKind.MultiSelect, true, Options.CaseStages)]),
        new(AutomationEventKinds.TaskCompleted, "Attività completata", "Attività",
            [new("titleContains", "Il titolo contiene", FieldKind.Text)]),
        new(AutomationEventKinds.OrderPaid, "Ordine pagato", "Acquisti", [Products]),
        new(AutomationEventKinds.SubscriptionRenewalDue, "Rinnovo in arrivo", "Acquisti", [Products],
            "Parte una volta per ogni rinnovo, nei giorni prima della data configurata sul server."),
        new(AutomationEventKinds.SubscriptionRenewalFailed, "Rinnovo non riuscito", "Acquisti", [Products]),
        new(AutomationEventKinds.SubscriptionExpired, "Abbonamento scaduto", "Acquisti", [Products]),
        new(AutomationEventKinds.SubscriptionCancelled, "Abbonamento annullato", "Acquisti", [Products]),
        new(AutomationEventKinds.CallBooked, "Call prenotata (Calendly)", "Call",
            [new("eventTypes", "Tipi di call (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.CalendlyEventTypes)]),
        new(AutomationEventKinds.CallCanceled, "Call annullata (Calendly)", "Call",
            [new("eventTypes", "Tipi di call (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.CalendlyEventTypes)]),
        new(AutomationEventKinds.CallNoShow, "Call non svolta (Calendly)", "Call",
            [new("eventTypes", "Tipi di call (vuoto: tutti)", FieldKind.MultiSelect, Options: Options.CalendlyEventTypes)]),
        new(AutomationEventKinds.ManualStart, "Avvio manuale", "Altro", [], "Si avvia dalla scheda di un cliente o di un'opportunità."),
    ];

    public static readonly IReadOnlyList<BlockDefinition> Conditions =
    [
        new("isCustomer", "È già cliente", "Persona", []),
        new("marketingConsent", "Ha il consenso marketing", "Persona", []),
        new("taxRegime", "Regime", "Persona", [new("values", "È uno di", FieldKind.MultiSelect, true, Options.TaxRegimes)]),
        new("microTeam", "Micro team del cliente", "Persona", [new("values", "È uno di", FieldKind.MultiSelect, true, Options.MicroTeams)]),
        new("channel", "Canale del lead", "Vendite", [new("values", "È uno di", FieldKind.MultiSelect, true, Options.Channels)]),
        new("opportunityStage", "Fase attuale dell'opportunità", "Vendite",
            [new("values", "È una di", FieldKind.MultiSelect, true, Options.OpportunityStages)]),
        new("caseStage", "Fase attuale della pratica", "Pratiche",
            [new("caseTypeId", "Tipo di pratica", FieldKind.Select, true, Options.CaseTypes),
             new("values", "È una di", FieldKind.MultiSelect, true, Options.CaseStages)]),
        new("subscriptionActive", "Ha un abbonamento attivo", "Acquisti", []),
        new("acTag", "Ha il tag in ActiveCampaign", "ActiveCampaign", [new("tagId", "Tag", FieldKind.Select, true, Options.AcTags)],
            "Si controlla al momento dell'esecuzione; nella simulazione risulta \"non verificabile\".", External: true),
    ];

    public static readonly IReadOnlyList<BlockDefinition> Actions =
    [
        new("createTask", "Crea un'attività", "Hub",
            [new("title", "Titolo", FieldKind.Text, true), new("description", "Descrizione", FieldKind.TextArea),
             new("dueInDays", "Scadenza dopo giorni (vuoto: nessuna)", FieldKind.Number, Min: 0, Max: 365),
             new("assignee", "Assegnata a", FieldKind.Select, true, Options.Assignees)]),
        new("assignOwner", "Assegna il commerciale", "Hub",
            [new("staffId", "Commerciale (vuoto: a turno)", FieldKind.Select, Options: Options.Staff)],
            "Sull'opportunità aperta della persona.", Subjects: [AutomationSubject.Opportunity, AutomationSubject.Contact, AutomationSubject.Order,
                AutomationSubject.CalendlyBooking, AutomationSubject.Customer]),
        new("moveOpportunity", "Sposta l'opportunità di fase", "Hub",
            [new("stage", "Nuova fase", FieldKind.Select, true, Options.OpportunityStages),
             new("lostReason", "Motivo (se persa)", FieldKind.Select, Options: Options.LostReasons)],
            "Sull'opportunità aperta della persona."),
        new("moveCase", "Sposta la pratica di fase", "Hub",
            [new("caseTypeId", "Tipo di pratica", FieldKind.Select, true, Options.CaseTypes),
             new("stageId", "Nuova fase", FieldKind.Select, true, Options.CaseStages)],
            "La pratica da cui è partita, o l'ultima aperta di quel tipo del cliente; solo in avanti."),
        new("createCase", "Crea una pratica", "Hub",
            [new("caseTypeId", "Tipo di pratica", FieldKind.Select, true, Options.CaseTypes),
             new("serviceName", "Servizio", FieldKind.Text, true)], "Solo per chi è già cliente."),
        new("addNote", "Aggiunge una nota interna", "Hub", [new("text", "Testo", FieldKind.TextArea, true)]),
        new("notify", "Manda una notifica", "Hub",
            [new("to", "A chi", FieldKind.Select, true, Options.Assignees), new("title", "Testo", FieldKind.Text, true)]),
        new("acAddTag", "Aggiunge un tag", "ActiveCampaign", [new("tagId", "Tag", FieldKind.Select, true, Options.AcTags),
            new("purpose", "Scopo", FieldKind.Select, true, Options.Purposes, "Marketing: solo a chi ha il consenso.")], External: true),
        new("acRemoveTag", "Toglie un tag", "ActiveCampaign", [new("tagId", "Tag", FieldKind.Select, true, Options.AcTags)], External: true),
        new("acSetField", "Aggiorna un campo", "ActiveCampaign",
            [new("fieldId", "Campo", FieldKind.Select, true, Options.AcFields),
             new("value", "Valore", FieldKind.Text, true, Help: "Testo fisso, oppure {{prossimoRinnovo}}, {{regime}}, {{commerciale}}")], External: true),
        new("acAddToList", "Iscrive a una lista", "ActiveCampaign", [new("listId", "Lista", FieldKind.Select, true, Options.AcLists),
            new("purpose", "Scopo", FieldKind.Select, true, Options.Purposes, "Marketing: solo a chi ha il consenso.")], External: true),
        new("acRemoveFromList", "Toglie da una lista", "ActiveCampaign", [new("listId", "Lista", FieldKind.Select, true, Options.AcLists)], External: true),
        new("acAddToAutomation", "Inserisce in un'automazione di ActiveCampaign", "ActiveCampaign",
            [new("automationId", "Automazione AC", FieldKind.Select, true, Options.AcAutomations),
             new("purpose", "Scopo", FieldKind.Select, true, Options.Purposes, "Marketing: solo a chi ha il consenso.")], External: true),
    ];

    /// <summary>Wait modes (REQ-AUT-001): a time, until a date of the subject, until an event with a maximum time.</summary>
    public static readonly IReadOnlyList<BlockDefinition> Waits =
    [
        new("duration", "Aspetta un tempo", "Attesa",
            [new("days", "Giorni", FieldKind.Number, Min: 0, Max: 365), new("hours", "Ore", FieldKind.Number, Min: 0, Max: 23)]),
        new("untilDate", "Aspetta fino a una data", "Attesa",
            [new("dateField", "Data", FieldKind.Select, true, Options.DateFields),
             new("offsetDays", "Giorni prima (negativo) o dopo", FieldKind.Number, Min: -365, Max: 365)]),
        new("event", "Aspetta che succeda qualcosa", "Attesa",
            [new("eventKind", "Evento", FieldKind.Select, true, Options.EventKinds),
             new("timeoutDays", "Al massimo giorni", FieldKind.Number, true, Min: 1, Max: 365)],
            "Due uscite: \"è successo\" e \"tempo scaduto\"."),
    ];

    public static readonly IReadOnlyDictionary<string, string> DateFields = new Dictionary<string, string>
    {
        ["nextPaymentDate"] = "Prossimo rinnovo dell'abbonamento",
        ["callStart"] = "Inizio della call prenotata",
    };

    public static readonly IReadOnlyDictionary<string, string> Purposes = new Dictionary<string, string>
    {
        ["Service"] = "Servizio (comunicazioni necessarie)",
        ["Marketing"] = "Marketing (solo con consenso)",
    };

    public static readonly IReadOnlyDictionary<string, string> Assignees = new Dictionary<string, string>
    {
        ["owner"] = "Commerciale dell'opportunità",
        ["microTeam"] = "Micro team del cliente",
        ["creator"] = "Chi ha creato l'automazione",
    };

    public static BlockDefinition? Definition(AutomationNode n) => n.Type switch
    {
        BlockType.Start => Starts.FirstOrDefault(s => s.Key == n.Str("event")),
        BlockType.Condition => Conditions.FirstOrDefault(s => s.Key == n.Str("condition")),
        BlockType.Action => Actions.FirstOrDefault(s => s.Key == n.Str("action")),
        BlockType.Wait => Waits.FirstOrDefault(s => s.Key == n.Str("mode")),
        _ => null,
    };
}
