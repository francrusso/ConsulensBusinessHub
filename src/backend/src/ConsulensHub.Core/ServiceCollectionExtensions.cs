using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Organization;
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

        services.AddSingleton(TimeProvider.System);
        services.Configure<StaffAccessOptions>(configuration.GetSection(StaffAccessOptions.SectionName));
        // Services that need the Hub database: without it the app still starts (health, pages), they fail only when used.
        AddWithDatabase<AuditTrail>(services);
        AddWithDatabase<StaffDirectory>(services);
        AddWithDatabase<OrganizationService>(services);

        return services;
    }

    private static void AddWithDatabase<T>(IServiceCollection services) where T : class =>
        services.AddScoped(sp => sp.GetService<HubDbContext>() is { } db
            ? ActivatorUtilities.CreateInstance<T>(sp, db)
            : throw new InvalidOperationException("ConnectionStrings:Hub non configurata: questa funzione richiede il database del Hub."));
}
