using Microsoft.Extensions.Options;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Search;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Modules.Support.Email;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Hub core services. The connection string "Hub" comes from environment
    /// variables or user secrets, never from files in the repository (docs/SECURITY.md §5).
    /// </summary>
    public static IServiceCollection AddHubCore(this IServiceCollection services, IConfiguration configuration)
    {
        // SQL Server on the .21 is 2019 (compatibility level 150): EF Core must not use functions that exist only from 2022 (e.g. GREATEST).
        // "Database:CompatibilityLevel" raises it when the server is upgraded.
        var compatibilityLevel = configuration.GetValue("Database:CompatibilityLevel", 150);
        var hubConnection = configuration.GetConnectionString("Hub");
        var platformConnection = configuration.GetConnectionString("Platform");
        if (!string.IsNullOrWhiteSpace(hubConnection))
        {
            services.AddDbContext<HubDbContext>(options =>
                options.UseSqlServer(hubConnection, sql => sql.ExecutionStrategy(d => new HubExecutionStrategy(d)).UseCompatibilityLevel(compatibilityLevel)));
            // Platform customers (D-158): the read-only contract views hub.* of the Platform database when ConnectionStrings:Platform
            // is set (login in role hub_reader only), otherwise the local copy in schema `platform` of the Hub database (D-157).
            var useViews = !string.IsNullOrWhiteSpace(platformConnection);
            services.AddSingleton(useViews ? PlatformSource.Views : PlatformSource.LocalCopy);
            services.AddDbContext<PlatformDbContext>(options => options
                // Short retries: a read the Platform refuses (e.g. login not in the database, error 4060) must fail in seconds, not keep
                // the customer pages loading for a minute.
                .UseSqlServer(useViews ? platformConnection : hubConnection, sql => sql
                    .EnableRetryOnFailure(maxRetryCount: 2, maxRetryDelay: TimeSpan.FromSeconds(2), errorNumbersToAdd: null)
                    .CommandTimeout(30).UseCompatibilityLevel(compatibilityLevel))
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        }

        services.AddSingleton(TimeProvider.System);
        services.Configure<StaffAccessOptions>(configuration.GetSection(StaffAccessOptions.SectionName));
        services.Configure<CustomerLinksOptions>(configuration.GetSection(CustomerLinksOptions.SectionName));
        services.Configure<PlatformApiOptions>(configuration.GetSection(PlatformApiOptions.SectionName));
        services.Configure<Modules.Cases.PlatformInboundOptions>(configuration.GetSection(Modules.Cases.PlatformInboundOptions.SectionName));
        services.AddOptions<SupportOptions>().Bind(configuration.GetSection(SupportOptions.SectionName))
            .Validate(o => o.AutoCloseDays is >= 1 and <= 90, "Modules:Support:AutoCloseDays deve essere tra 1 e 90.");
        services.TryAddSingleton<ISupportRealtime, NoSupportRealtime>();
        services.TryAddSingleton<Modules.Chat.IChatRealtime, Modules.Chat.NoChatRealtime>();
        // Mailboxes (D-097, D-100): the Google client of the staff sign-in unless a dedicated one is configured.
        services.AddOptions<SupportEmailOptions>().Bind(configuration.GetSection(SupportEmailOptions.SectionName)).PostConfigure(o =>
        {
            if (string.IsNullOrWhiteSpace(o.ClientId)) o.ClientId = configuration["Authentication:Google:ClientId"];
            if (string.IsNullOrWhiteSpace(o.ClientSecret)) o.ClientSecret = configuration["Authentication:Google:ClientSecret"];
        });
        services.TryAddSingleton<IGmailClient>(sp =>
            new HttpGmailClient(sp.GetRequiredService<IOptions<SupportEmailOptions>>().Value, sp.GetRequiredService<TimeProvider>()));
        AddHubDataProtection(services, configuration);
        // Email (base of phase 6): Brevo for bulk email, behind a replaceable interface (D-058).
        services.AddOptions<Modules.Email.EmailOptions>().Bind(configuration.GetSection(Modules.Email.EmailOptions.SectionName));
        services.TryAddSingleton<Modules.Email.IBulkEmailSender>(sp =>
            new Modules.Email.BrevoEmailSender(sp.GetRequiredService<IOptions<Modules.Email.EmailOptions>>().Value));
        services.AddSingleton<DefenderAttachmentScanner>();
        services.TryAddSingleton<IAttachmentScanner>(sp =>
            string.Equals(sp.GetRequiredService<IOptions<SupportOptions>>().Value.Antivirus, "None", StringComparison.OrdinalIgnoreCase)
                ? new NoAttachmentScanner()
                : sp.GetRequiredService<DefenderAttachmentScanner>());
        // Services that need the Hub database: without it the app still starts (health, pages), they fail only when used.
        AddWithDatabase<AuditTrail>(services);
        AddWithDatabase<StaffDirectory>(services);
        AddWithDatabase<OrganizationService>(services);
        AddWithDatabase<NotificationService>(services);
        services.TryAddSingleton<PresenceTracker>();
        AddWithDatabase<PresenceService>(services);
        AddWithDatabase<AccessService>(services);
        AddWithDatabase<SearchService>(services);
        AddWithDatabase<PlatformSyncDispatcher>(services);
        AddWithDatabase<PlatformCopySync>(services);
        services.TryAddSingleton<PlatformCopyRefresher>();
        AddWithDatabase<SupportSettingsService>(services);
        AddWithDatabase<CannedResponseService>(services);
        AddWithDatabase<SupportStatsService>(services);
        AddWithDatabase<AttachmentService>(services);
        AddWithDatabase<Modules.Tasks.WorkAttachmentService>(services);
        AddWithDatabase<Modules.Projects.ProjectService>(services);
        AddWithDatabase<Modules.Projects.ProjectFeatureService>(services);
        AddWithPlatform<Modules.Projects.TemplateService>(services);
        AddWithDatabase<MailboxService>(services);
        AddWithDatabase<OutboundEmailService>(services);
        AddWithDatabase<SupportService>(services);
        AddWithDatabase<InboundEmailService>(services);
        AddWithDatabase<WidgetService>(services);
        AddWithDatabase<SupportLinkReader>(services);
        services.AddOptions<Modules.Commerce.CommerceOptions>().Bind(configuration.GetSection(Modules.Commerce.CommerceOptions.SectionName));
        services.TryAddSingleton<Modules.Commerce.ICommerceFeed>(sp => new Modules.Commerce.WooCommerceFeed(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, sp.GetRequiredService<IOptions<Modules.Commerce.CommerceOptions>>()));
        services.AddOptions<Modules.Crm.CrmOptions>().Bind(configuration.GetSection(Modules.Crm.CrmOptions.SectionName));
        services.AddOptions<Modules.Crm.Import.AcImportOptions>().Bind(configuration.GetSection(Modules.Crm.Import.AcImportOptions.SectionName));
        services.AddOptions<Modules.Support.Import.TidioImportOptions>().Bind(configuration.GetSection(Modules.Support.Import.TidioImportOptions.SectionName));
        services.TryAddSingleton<Modules.Support.Import.ITidioFileSource, Modules.Support.Import.HttpTidioFileSource>();
        AddWithDatabase<Modules.Support.Import.TidioImportService>(services);
        AddWithPlatform<CustomerDirectory>(services);
        AddWithPlatform<NotesService>(services);
        AddWithPlatform<CustomerLinks>(services);
        AddWithPlatform<Modules.Cases.CaseService>(services);
        AddWithPlatform<Modules.Cases.CaseOrderImporter>(services);
        AddWithDatabase<Modules.Tasks.TaskPlanner>(services);
        AddWithPlatform<Modules.Tasks.WorkTaskService>(services);
        AddWithPlatform<Modules.Tasks.TimeTrackingService>(services);
        AddWithDatabase<Modules.Chat.ChatService>(services);
        AddWithDatabase<Modules.Tasks.RecurrenceService>(services);
        AddWithDatabase<Modules.Projects.GoalService>(services);
        AddWithPlatform<Modules.Projects.DashboardService>(services);
        services.AddOptions<Modules.Chat.ChatOptions>().Bind(configuration.GetSection(Modules.Chat.ChatOptions.SectionName));
        services.AddOptions<Modules.Tasks.ProjectsOptions>().Bind(configuration.GetSection(Modules.Tasks.ProjectsOptions.SectionName));
        AddWithPlatform<Modules.Crm.CrmService>(services);
        AddWithPlatform<Modules.Crm.LeadFormService>(services);
        AddWithPlatform<Modules.Crm.Import.AcImportService>(services);
        services.AddOptions<Modules.Sync.SyncOptions>().Bind(configuration.GetSection(Modules.Sync.SyncOptions.SectionName));
        services.TryAddSingleton<Modules.Sync.SourceGuard>();
        AddWithPlatform<Modules.Sync.AcSyncService>(services);
        AddWithPlatform<Modules.Sync.ClickUpSyncService>(services);
        AddWithDatabase<Modules.Sync.SyncRunner>(services);
        AddWithPlatform<Modules.Projects.ClickUpImportService>(services);
        AddWithPlatform<Modules.Email.DirectEmailService>(services);
        AddWithPlatform<Modules.Email.CampaignService>(services);
        AddWithPlatform<Modules.Commerce.CommerceSyncService>(services);
        AddWithPlatform<Modules.Automations.AutomationFactsLoader>(services);
        AddWithPlatform<Modules.Automations.AutomationService>(services);
        AddWithPlatform<Modules.Automations.AutomationExecutor>(services);
        AddWithDatabase<Modules.Automations.AutomationDispatcher>(services);
        services.AddOptions<Modules.ActiveCampaign.ActiveCampaignOptions>().Bind(configuration.GetSection(Modules.ActiveCampaign.ActiveCampaignOptions.SectionName));
        services.TryAddSingleton<Modules.ActiveCampaign.IActiveCampaignClient>(sp => new Modules.ActiveCampaign.ActiveCampaignClient(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, sp.GetRequiredService<IOptions<Modules.ActiveCampaign.ActiveCampaignOptions>>(),
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<Modules.ActiveCampaign.IAcReader>(sp => (Modules.ActiveCampaign.IAcReader)sp.GetRequiredService<Modules.ActiveCampaign.IActiveCampaignClient>());
        services.AddOptions<Modules.Sync.ClickUpOptions>().Bind(configuration.GetSection(Modules.Sync.ClickUpOptions.SectionName));
        services.TryAddSingleton<Modules.Sync.IClickUpReader>(sp => new Modules.Sync.ClickUpReader(
            new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, sp.GetRequiredService<IOptions<Modules.Sync.ClickUpOptions>>(), sp.GetRequiredService<TimeProvider>()));
        services.AddOptions<Modules.Calendly.CalendlyOptions>().Bind(configuration.GetSection(Modules.Calendly.CalendlyOptions.SectionName));
        services.TryAddSingleton<Modules.Calendly.ICalendlyClient>(sp => new Modules.Calendly.CalendlyClient(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, sp.GetRequiredService<IOptions<Modules.Calendly.CalendlyOptions>>()));
        AddWithDatabase<Modules.ActiveCampaign.AcOutbox>(services);
        AddWithDatabase<Modules.ActiveCampaign.AcCommandSender>(services);
        AddWithDatabase<Modules.ActiveCampaign.AcWebhookService>(services);
        AddWithPlatform<Modules.Calendly.CalendlyService>(services);
        AddWithDatabase<Modules.Automations.ExternalCatalogSource>(services);
        services.AddScoped<Modules.Automations.IExternalCatalogSource>(sp => sp.GetRequiredService<Modules.Automations.ExternalCatalogSource>());
        services.AddScoped<Modules.Automations.IAcTagLookup>(sp => sp.GetRequiredService<Modules.Automations.ExternalCatalogSource>());

        return services;
    }

    /// <summary>
    /// Keys that encrypt the sign-in cookies and the mailbox tokens (SECURITY §11.6). API and Worker must share them: on the server
    /// "DataProtection:KeysPath" is a folder readable only by their two identities, the keys protected with DPAPI of the machine.
    /// </summary>
    private static void AddHubDataProtection(IServiceCollection services, IConfiguration configuration)
    {
        var protection = services.AddDataProtection().SetApplicationName("ConsulensHub");
        var keys = configuration["DataProtection:KeysPath"];
        if (string.IsNullOrWhiteSpace(keys)) return;
        protection.PersistKeysToFileSystem(new DirectoryInfo(keys));
        if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi(protectToLocalMachine: true);
    }

    private static void AddWithDatabase<T>(IServiceCollection services) where T : class =>
        services.AddScoped(sp => sp.GetService<HubDbContext>() is { } db
            ? ActivatorUtilities.CreateInstance<T>(sp, db)
            : throw new InvalidOperationException("ConnectionStrings:Hub non configurata: questa funzione richiede il database del Hub."));

    /// <summary>Services that need the Hub database and the copy of the Platform customers (same database).</summary>
    private static void AddWithPlatform<T>(IServiceCollection services) where T : class =>
        services.AddScoped(sp => sp.GetService<PlatformDbContext>() is not null && sp.GetService<HubDbContext>() is not null
            ? ActivatorUtilities.CreateInstance<T>(sp)
            : throw HubException.Unavailable("I dati dei clienti non sono disponibili: manca il database del Hub."));
}
