using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Cases;

/// <summary>
/// A kind of case with its own stages (D-053, REQ-PRA-002): "Servizio plus" and "Dichiarazione dei redditi" are created by the
/// migration (D-114); a Super Administrator may add others without development.
/// </summary>
public sealed class CaseType : IVersioned
{
    public const string ServicePlusCode = "ServicePlus";
    public const string TaxReturnCode = "TaxReturn";
    public static readonly Guid ServicePlusId = new("0193a7c0-0000-7000-8000-000000000101");
    public static readonly Guid TaxReturnId = new("0193a7c0-0000-7000-8000-000000000102");
    /// <summary>
    /// Client activation (REQ-ATV-001, B.14): from the won sale to the operative customer. One type per tax regime (D-162), each with its own
    /// board and stages; the first one keeps the id it had when there was a single type, so the activations of the forfettario stay where they are.
    /// </summary>
    public const string ActivationCode = "Activation";
    public static readonly Guid ActivationId = new("0193a7c0-0000-7000-8000-000000000103");
    public const string ActivationSemplificatoCode = "ActivationSemplificato";
    public static readonly Guid ActivationSemplificatoId = new("0193a7c0-0000-7000-8000-000000000105");
    public const string ActivationOrdinarioCode = "ActivationOrdinario";
    public static readonly Guid ActivationOrdinarioId = new("0193a7c0-0000-7000-8000-000000000106");
    public static readonly IReadOnlyList<Guid> ActivationIds = [ActivationId, ActivationSemplificatoId, ActivationOrdinarioId];

    /// <summary>The activation type of a regime; null without a known regime (D-162: the activation waits for it).</summary>
    public static Guid? ActivationFor(Crm.TaxRegime? regime) => regime switch
    {
        Crm.TaxRegime.Forfettario => ActivationId,
        Crm.TaxRegime.Semplificato => ActivationSemplificatoId,
        Crm.TaxRegime.Ordinario => ActivationOrdinarioId,
        _ => null,
    };
    /// <summary>Cancellation of a subscription (D-135, REQ-PRJ-108): it ends in one of two final stages.</summary>
    public const string CancellationCode = "Cancellation";
    public static readonly Guid CancellationId = new("0193a7c0-0000-7000-8000-000000000104");
    public static readonly Guid CancellationStageToProcess = new("0193a7c0-0000-7000-8000-000000000231");
    public static readonly Guid CancellationStageInProgress = new("0193a7c0-0000-7000-8000-000000000232");
    public static readonly Guid CancellationStageEnded = new("0193a7c0-0000-7000-8000-000000000233");
    public static readonly Guid CancellationStageRefused = new("0193a7c0-0000-7000-8000-000000000234");

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    public int Version { get; private set; } = 1;

    private CaseType() { }

    internal static CaseType Create(string code, string name) => new() { Code = ValidateCode(code), Name = ValidateName(name) };

    /// <summary>The tax return has one case per customer and year (D-117): the year is required.</summary>
    public bool RequiresTaxYear => Code == TaxReturnCode;

    public object AuditView() => new { Code, Name, IsActive };

    internal void Update(string? name, bool? isActive)
    {
        if (name is not null) Name = ValidateName(name);
        if (isActive is { } active) IsActive = active;
        Version++;
    }

    internal void Touch() => Version++;

    private static string ValidateName(string name)
    {
        var text = (name ?? "").Trim();
        if (text.Length is 0 or > 100) throw HubException.Validation("Il nome del tipo di pratica è obbligatorio (massimo 100 caratteri).");
        return text;
    }

    private static string ValidateCode(string code)
    {
        var text = (code ?? "").Trim();
        if (text.Length is 0 or > 40 || !text.All(char.IsAsciiLetterOrDigit))
            throw HubException.Validation("Il codice del tipo di pratica è obbligatorio: solo lettere e cifre, massimo 40.");
        return text;
    }
}

/// <summary>
/// A stage of a case type, in order. <see cref="IsFinal"/> closes the case; <see cref="WaitingOnCustomer"/> suspends the
/// "stuck case" alert; <see cref="PlatformStep"/> is the Platform event that moves a case here (D-116).
/// </summary>
public sealed class CaseStage
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid CaseTypeId { get; private set; }
    public string Name { get; private set; } = "";
    public int SortOrder { get; private set; }
    public bool IsFinal { get; private set; }
    public bool WaitingOnCustomer { get; private set; }
    public string? PlatformStep { get; private set; }
    public bool IsActive { get; private set; } = true;

    private CaseStage() { }

    internal static CaseStage Create(Guid typeId, string name, int order, bool isFinal, bool waitingOnCustomer, string? platformStep) => new()
    {
        CaseTypeId = typeId, Name = ValidateName(name), SortOrder = order, IsFinal = isFinal, WaitingOnCustomer = waitingOnCustomer,
        PlatformStep = string.IsNullOrWhiteSpace(platformStep) ? null : platformStep.Trim(),
    };

    internal void Update(string name, int order, bool isFinal, bool waitingOnCustomer, string? platformStep, bool isActive)
    {
        Name = ValidateName(name);
        SortOrder = order;
        IsFinal = isFinal;
        WaitingOnCustomer = waitingOnCustomer;
        PlatformStep = string.IsNullOrWhiteSpace(platformStep) ? null : platformStep.Trim();
        IsActive = isActive;
    }

    internal void Deactivate() => IsActive = false;

    private static string ValidateName(string name)
    {
        var text = (name ?? "").Trim();
        if (text.Length is 0 or > 100) throw HubException.Validation("Il nome della fase è obbligatorio (massimo 100 caratteri).");
        return text;
    }
}

/// <summary>WooCommerce product (and variation) → case type and service (REQ-PRA-001): a paid order line of it opens a case.</summary>
public sealed class CaseProduct : IVersioned
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public int WooProductId { get; private set; }
    public int? WooVariationId { get; private set; }
    public Guid CaseTypeId { get; private set; }
    public string ServiceName { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    public int Version { get; private set; } = 1;

    private CaseProduct() { }

    internal static CaseProduct Create(int productId, int? variationId, Guid typeId, string serviceName)
    {
        if (productId <= 0) throw HubException.Validation("Indica il prodotto WooCommerce.");
        return new() { WooProductId = productId, WooVariationId = variationId is > 0 ? variationId : null, CaseTypeId = typeId,
            ServiceName = Case.ValidateService(serviceName) };
    }

    public object AuditView() => new { WooProductId, WooVariationId, CaseTypeId, ServiceName, IsActive };

    internal void Update(Guid? typeId, string? serviceName, bool? isActive)
    {
        if (typeId is { } t) CaseTypeId = t;
        if (serviceName is not null) ServiceName = Case.ValidateService(serviceName);
        if (isActive is { } a) IsActive = a;
        Version++;
    }
}

internal sealed class CaseConfigurationModel : IEntityTypeConfiguration<CaseType>, IEntityTypeConfiguration<CaseStage>, IEntityTypeConfiguration<CaseProduct>
{
    public void Configure(EntityTypeBuilder<CaseType> builder)
    {
        builder.ToTable("CaseTypes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Code).HasMaxLength(40).IsRequired();
        builder.HasIndex(x => x.Code).IsUnique();
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasData(
            new { Id = CaseType.ServicePlusId, Code = CaseType.ServicePlusCode, Name = "Servizio plus", IsActive = true, Version = 1 },
            new { Id = CaseType.TaxReturnId, Code = CaseType.TaxReturnCode, Name = "Dichiarazione dei redditi", IsActive = true, Version = 1 },
            new { Id = CaseType.ActivationId, Code = CaseType.ActivationCode, Name = "Attivazione forfettario", IsActive = true, Version = 1 },
            new { Id = CaseType.ActivationSemplificatoId, Code = CaseType.ActivationSemplificatoCode, Name = "Attivazione semplificato", IsActive = true, Version = 1 },
            new { Id = CaseType.ActivationOrdinarioId, Code = CaseType.ActivationOrdinarioCode, Name = "Attivazione ordinario", IsActive = true, Version = 1 },
            new { Id = CaseType.CancellationId, Code = CaseType.CancellationCode, Name = "Disdetta", IsActive = true, Version = 1 });
    }

    public void Configure(EntityTypeBuilder<CaseStage> builder)
    {
        builder.ToTable("CaseStages");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.Property(x => x.PlatformStep).HasMaxLength(60);
        builder.HasIndex(x => new { x.CaseTypeId, x.SortOrder });
        builder.HasOne<CaseType>().WithMany().HasForeignKey(x => x.CaseTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasData(Seed());
    }

    public void Configure(EntityTypeBuilder<CaseProduct> builder)
    {
        builder.ToTable("CaseProducts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ServiceName).HasMaxLength(Case.MaxServiceLength).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.WooProductId, x.WooVariationId }).IsUnique();
        builder.HasOne<CaseType>().WithMany().HasForeignKey(x => x.CaseTypeId).OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>Stages of D-053 (servizio plus), D-116 (tax return, the six stages of the ActiveCampaign pipeline) and B.14 (activation).</summary>
    private static object[] Seed()
    {
        object Stage(int n, Guid type, string name, int order, bool isFinal = false, bool waiting = false, string? step = null) => new
        {
            Id = new Guid($"0193a7c0-0000-7000-8000-000000000{n:D3}"), CaseTypeId = type, Name = name, SortOrder = order, IsFinal = isFinal,
            WaitingOnCustomer = waiting, PlatformStep = step, IsActive = true,
        };
        var plus = CaseType.ServicePlusId;
        var tax = CaseType.TaxReturnId;
        var activation = CaseType.ActivationId;
        return
        [
            Stage(201, plus, "Presa in carico", 1),
            Stage(202, plus, "In lavorazione", 2),
            Stage(203, plus, "Evasa", 3, isFinal: true),
            Stage(211, tax, "Questionario firmato", 1, waiting: true, step: PlatformEventKinds.QuestionnaireSigned),
            Stage(212, tax, "Delega firmata", 2, step: PlatformEventKinds.DelegationSigned),
            Stage(213, tax, "Precompilata richiesta", 3),
            Stage(214, tax, "Precompilata scaricata", 4),
            Stage(215, tax, "Dichiarazione in lavorazione", 5),
            Stage(216, tax, "Evasa", 6, isFinal: true),
            // B.14: "Cambio commercialista" and "Apertura P.IVA" are alternatives, the one not needed is skipped.
            Stage(221, activation, "Affidamento", 1),
            Stage(222, activation, "Cambio commercialista", 2, waiting: true),
            Stage(223, activation, "Apertura P.IVA", 3),
            Stage(224, activation, "Deleghe", 4, waiting: true),
            Stage(225, activation, "Operativo", 5, isFinal: true),
            // D-162: the semplificato and the ordinario start with the same stages; they can then change apart.
            Stage(241, CaseType.ActivationSemplificatoId, "Affidamento", 1),
            Stage(242, CaseType.ActivationSemplificatoId, "Cambio commercialista", 2, waiting: true),
            Stage(243, CaseType.ActivationSemplificatoId, "Apertura P.IVA", 3),
            Stage(244, CaseType.ActivationSemplificatoId, "Deleghe", 4, waiting: true),
            Stage(245, CaseType.ActivationSemplificatoId, "Operativo", 5, isFinal: true),
            Stage(251, CaseType.ActivationOrdinarioId, "Affidamento", 1),
            Stage(252, CaseType.ActivationOrdinarioId, "Cambio commercialista", 2, waiting: true),
            Stage(253, CaseType.ActivationOrdinarioId, "Apertura P.IVA", 3),
            Stage(254, CaseType.ActivationOrdinarioId, "Deleghe", 4, waiting: true),
            Stage(255, CaseType.ActivationOrdinarioId, "Operativo", 5, isFinal: true),
            // D-135: the cancellation ends either way.
            Stage(231, CaseType.CancellationId, "Da elaborare", 1),
            Stage(232, CaseType.CancellationId, "In elaborazione", 2),
            Stage(233, CaseType.CancellationId, "Abbonamento concluso", 3, isFinal: true),
            Stage(234, CaseType.CancellationId, "Disdetta rifiutata", 4, isFinal: true),
        ];
    }
}

/// <summary>Kinds of event the Platform sends (API §7). Adding one does not change the API: a stage points to it with PlatformStep.</summary>
public static class PlatformEventKinds
{
    public const string QuestionnaireSigned = "TaxReturnQuestionnaireSigned";
    public const string DelegationSigned = "TaxReturnDelegationSigned";
    public const string DocumentsUploaded = "TaxReturnDocumentsUploaded";

    public static readonly IReadOnlySet<string> All = new HashSet<string> { QuestionnaireSigned, DelegationSigned, DocumentsUploaded };
}
