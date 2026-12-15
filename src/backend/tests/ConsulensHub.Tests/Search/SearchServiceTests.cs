using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Search;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ConsulensHub.Tests.Search;

public sealed class SearchServiceTests
{
    private readonly HubDbContext _db = new(new DbContextOptionsBuilder<HubDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly PlatformDbContext _platform = new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly SearchService _search;

    public SearchServiceTests() => _search = new SearchService(_db, _clock);

    private async Task SeedAsync(params PlatformCustomerSearch[] rows)
    {
        foreach (var r in rows) _platform.Add(r);
        await _platform.SeedAsync();
    }

    private async Task<string[]> Titles(string q) =>
        (await _search.SearchAsync(q, null, 20, false, default)).Groups.SelectMany(g => g.Items).Select(i => i.Title).ToArray();

    [Theory]
    [InlineData("Società  D'Amico", "societa d amico")]
    [InlineData("  ÈLÈNA.Gallo@Esempio.IT ", "elena.gallo@esempio.it")]
    [InlineData(null, "")]
    public void Normalize(string? input, string expected) => Assert.Equal(expected, SearchService.Normalize(input));

    [Fact]
    public async Task Every_word_must_match_and_phone_digits_match_without_spaces()
    {
        await SeedAsync(
            new PlatformCustomerSearch { CustomerId = 1, FirstName = "Nicolò", LastName = "Bianchi", Email = "nb@esempio.it", Phone = "+39 333 123 4567" },
            new PlatformCustomerSearch { CustomerId = 2, FirstName = "Paolo", LastName = "Bianchi", BusinessName = "Bianchi Design srl", Email = "pb@esempio.it", VatNumber = "01234567890" });
        await _search.RefreshCustomersAsync(_platform, default);

        Assert.Equal(["Nicolò Bianchi", "Paolo Bianchi"], await Titles("bianchi"));
        Assert.Equal(["Nicolò Bianchi"], await Titles("nicolo BIANCHI"));
        Assert.Equal(["Nicolò Bianchi"], await Titles("3331234"));
        Assert.Equal(["Paolo Bianchi"], await Titles("design 0123"));
        Assert.Empty(await Titles("x"));
        Assert.Equal(HubErrorKind.Validation, (await Assert.ThrowsAsync<HubException>(() => _search.SearchAsync("bianchi", new HashSet<string> { "ordini" }, 5, false, default))).Kind);
    }

    [Fact]
    public async Task Refresh_adds_updates_and_removes()
    {
        await SeedAsync(
            new PlatformCustomerSearch { CustomerId = 1, FirstName = "Giulia", LastName = "Neri", Email = "g@esempio.it" },
            new PlatformCustomerSearch { CustomerId = 2, FirstName = "Paolo", LastName = "Gallo", Email = "p@esempio.it" });
        Assert.Equal((2, 0, 0), await _search.RefreshCustomersAsync(_platform, default));
        Assert.Equal((0, 0, 0), await _search.RefreshCustomersAsync(_platform, default));

        var giulia = await _platform.Set<PlatformCustomerSearch>().SingleAsync(c => c.CustomerId == 1);
        giulia.LastName = "Ferri";
        _platform.Remove(await _platform.Set<PlatformCustomerSearch>().SingleAsync(c => c.CustomerId == 2));
        await _platform.SeedAsync();

        Assert.Equal((0, 1, 1), await _search.RefreshCustomersAsync(_platform, default));
        Assert.Equal(["Giulia Ferri"], await Titles("giulia"));
        Assert.Empty(await Titles("gallo"));
    }

    [Fact]
    public void Links_are_filled_encoded_and_https_only()
    {
        var c = new PlatformCustomer { CustomerId = 7, WordPressId = 42, Email = "a+b@esempio.it" };
        Assert.Equal("https://p.test/sel?q=a%2Bb%40esempio.it", CustomerLinks.Fill("https://p.test/sel?q={email}", c));
        Assert.Equal("https://w.test/u?id=42", CustomerLinks.Fill("https://w.test/u?id={wordPressId}", c));
        Assert.Null(CustomerLinks.Fill("http://w.test/u?id={wordPressId}", c));
        Assert.Null(CustomerLinks.Fill("javascript:alert({customerId})", c));
        Assert.Null(CustomerLinks.Fill("", c));
    }

    [Fact]
    public async Task Links_hide_wordpress_without_id()
    {
        _platform.Add(new PlatformCustomer { CustomerId = 8, WordPressId = 0, Email = "x@esempio.it" });
        await _platform.SeedAsync();
        var links = new CustomerLinks(_platform, Options.Create(new CustomerLinksOptions
        {
            PlatformCustomer = "https://p.test/sel?q={email}",
            WooCommerceOrders = "https://w.test/o?c={wordPressId}",
        }));
        Assert.Equal(["platform"], (await links.GetAsync(8, default)).Select(l => l.Kind));
    }
}
