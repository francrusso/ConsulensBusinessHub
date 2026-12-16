using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ConsulensHub.Core.Persistence;

/// <summary>
/// Used only by "dotnet ef migrations add" to build the model; it never connects.
/// Migrations are applied with a dedicated SQL user at release time (docs/SECURITY.md §5).
/// </summary>
internal sealed class DesignTimeHubDbContextFactory : IDesignTimeDbContextFactory<HubDbContext>
{
    public HubDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<HubDbContext>()
            .UseSqlServer("Server=design-time-only;Database=ConsulensHub;Integrated Security=true;TrustServerCertificate=true", sql => sql.UseCompatibilityLevel(150))
            .Options);
}
