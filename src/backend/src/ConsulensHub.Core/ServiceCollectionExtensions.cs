using Microsoft.Extensions.Options;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Search;
using ConsulensHub.Core.Modules.Support;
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
        var hubConnection = configuration.GetConnectionString("Hub");
        if (!string.IsNullOrWhiteSpace(hubConnection))
        {
            services.AddDbContext<HubDbContext>(options =>
                options.UseSqlServer(hubConnection, sql => sql.EnableRetryOnFailure()));
        }

        // Platform contract views (D-079): read-only SQL user; optional, as for the Hub database.
        var platformConnection = configuration.GetConnectionString("Platform");
        if (!string.IsNullOrWhiteSpace(platformConnection))
        {
            services.AddDbContext<PlatformDbContext>(options => options
                .UseSqlServer(platformConnection, sql => sql.EnableRetryOnFailure())
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        }

        services.AddSingleton(TimeProvider.System);
        services.Configure<StaffAccessOptions>(configuration.GetSection(StaffAccessOptions.SectionName));
        services.Configure<CustomerLinksOptions>(configuration.GetSection(CustomerLinksOptions.SectionName));
        services.Configure<PlatformApiOptions>(configuration.GetSection(PlatformApiOptions.SectionName));
        services.AddOptions<SupportOptions>().Bind(configuration.GetSection(SupportOptions.SectionName))
            .Validate(o => o.AutoCloseDays is >= 1 and <= 90, "Modules:Support:AutoCloseDays deve essere tra 1 e 90.");
        services.TryAddSingleton<ISupportRealtime, NoSupportRealtime>();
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
        AddWithDatabase<AccessService>(services);
        AddWithDatabase<SearchService>(services);
        AddWithDatabase<PlatformSyncDispatcher>(services);
        AddWithDatabase<SupportSettingsService>(services);
        AddWithDatabase<CannedResponseService>(services);
        AddWithDatabase<SupportStatsService>(services);
        AddWithDatabase<AttachmentService>(services);
        AddWithDatabase<SupportService>(services);
        AddWithDatabase<WidgetService>(services);
        AddWithPlatform<CustomerDirectory>(services);
        AddWithPlatform<NotesService>(services);
        AddWithPlatform<CustomerLinks>(services);

        return services;
    }

    private static void AddWithDatabase<T>(IServiceCollection services) where T : class =>
        services.AddScoped(sp => sp.GetService<HubDbContext>() is { } db
            ? ActivatorUtilities.CreateInstance<T>(sp, db)
            : throw new InvalidOperationException("ConnectionStrings:Hub non configurata: questa funzione richiede il database del Hub."));

    /// <summary>Services that need both the Hub database and the Platform views; 503 when the Platform is not connected.</summary>
    private static void AddWithPlatform<T>(IServiceCollection services) where T : class =>
        services.AddScoped(sp => sp.GetService<PlatformDbContext>() is not null && sp.GetService<HubDbContext>() is not null
            ? ActivatorUtilities.CreateInstance<T>(sp)
            : throw HubException.Unavailable("I dati dei clienti non sono ancora collegati: manca la connessione alle viste della Piattaforma."));
}
