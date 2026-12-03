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

        return services;
    }
}
