using ConsulensHub.Core.Modules.Customers;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Tests.Customers;

public sealed class CustomerDirectoryTests
{
    [Theory]
    [InlineData("FF", "Forfettario")]
    [InlineData(" or ", "Ordinario")]
    [InlineData("SP", "Semplificato")]
    [InlineData("XX", "XX")]
    [InlineData(null, null)]
    public void Accounting_regime_labels(string? code, string? label) => Assert.Equal(label, CustomerDirectory.AccountingRegimeLabel(code));

    [Theory]
    [InlineData("DI", "Ditta individuale")]
    [InlineData("SC", "Società di capitali")]
    [InlineData("", null)]
    public void Legal_form_labels(string? code, string? label) => Assert.Equal(label, CustomerDirectory.LegalFormLabel(code));

    [Fact]
    public async Task Platform_views_cannot_be_written()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var platform = new PlatformDbContext(options);
        platform.Add(new PlatformAdvisor { AdvisorId = 1 });
        await Assert.ThrowsAsync<InvalidOperationException>(() => platform.SaveChangesAsync());
    }
}
