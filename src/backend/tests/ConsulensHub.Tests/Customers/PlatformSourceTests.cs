using ConsulensHub.Core.Modules.Customers;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Tests.Customers;

/// <summary>D-158: the Platform customers come from the views hub.* of the Platform database or from the local copy, same services.</summary>
public sealed class PlatformSourceTests
{
    private static PlatformDbContext Context(PlatformSource source) =>
        new(new DbContextOptionsBuilder<PlatformDbContext>().UseSqlServer("Server=localhost;Database=Nessuno").Options, source);

    [Fact]
    public void Views_read_schema_hub_without_copy_columns()
    {
        using var db = Context(PlatformSource.Views);
        var sql = db.Customers.Where(c => c.CustomerId == 1).ToQueryString();
        Assert.Contains("[hub].[Customers]", sql);
        Assert.DoesNotContain("Fingerprint", sql);
        Assert.DoesNotContain("CopiedAt", sql);
        Assert.Contains("[hub].[CustomerSearch]", db.CustomerSearch.ToQueryString());
    }

    [Fact]
    public void Copy_reads_schema_platform_and_both_models_live_side_by_side()
    {
        using var views = Context(PlatformSource.Views);
        _ = views.Customers.ToQueryString();
        using var copy = Context(PlatformSource.LocalCopy);
        var sql = copy.Customers.ToQueryString();
        Assert.Contains("[platform].[Customers]", sql);
        Assert.Contains("Fingerprint", sql);
        Assert.Contains("[platform].[Customers]", copy.CustomerSearch.ToQueryString());
    }
}
