using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Core.Modules.Customers;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Tests.Api;

/// <summary>Customers come from the Platform views; all data here is fictitious.</summary>
public sealed class CustomerApiTests : IDisposable
{
    private readonly HubApiFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    private async Task<(HttpClient Client, Guid StaffId)> SignedInAsync()
    {
        var staff = await _factory.AddStaffAsync("operatore@consulens.test");
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        return (client, staff.Id);
    }

    private Task SeedAsync() => _factory.SeedPlatformAsync(p =>
    {
        p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9001, FirstName = "Giulia", LastName = "Bianchi", Email = "giulia@esempio.it", VatNumber = "01234567890" });
        p.Add(new PlatformCustomer { CustomerId = 102, WordPressId = 9002, FirstName = "Paolo", LastName = "Neri", BusinessName = "Neri Design", Email = "paolo@esempio.it", IsDisabled = true });
        p.Add(new PlatformCustomer { CustomerId = 103, WordPressId = 9003, FirstName = "Elena", LastName = "Gallo", Email = "elena@esempio.it" });
        p.Add(new PlatformAdvisor { AdvisorId = 7, FirstName = "Marco", LastName = "Conti", Email = "marco@esempio.it" });
        p.Add(new PlatformCustomerAdvisor { CustomerId = 101, AdvisorId = 7, AssignedAt = new DateTime(2026, 1, 15) });
        p.Add(new PlatformTaxProfile { CustomerId = 101, AccountingRegime = "FF", LegalForm = "DI", PrimaryAtecoCode = "62.01.00" });
        p.Add(new PlatformDelegation { CustomerId = 101, DelegationId = 1, Status = "Attiva", StartDate = new DateTime(2025, 1, 1), EndDate = new DateTime(2099, 1, 1), IsActive = true });
    });

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task List_is_newest_first_with_cursor_and_advisor_name()
    {
        await SeedAsync();
        var (client, _) = await SignedInAsync();

        var first = await Json(await client.GetAsync("/api/v1/customers?limit=2"));
        var items = first.GetProperty("items");
        Assert.Equal([103, 102], items.EnumerateArray().Select(i => i.GetProperty("customerId").GetInt32()));
        var cursor = first.GetProperty("nextCursor").GetString();

        var second = await Json(await client.GetAsync($"/api/v1/customers?limit=2&cursor={cursor}"));
        var last = Assert.Single(second.GetProperty("items").EnumerateArray());
        Assert.Equal("Marco Conti", last.GetProperty("advisorName").GetString());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Search_and_filters()
    {
        await SeedAsync();
        var (client, _) = await SignedInAsync();

        async Task<int[]> Ids(string query) => (await Json(await client.GetAsync($"/api/v1/customers?{query}")))
            .GetProperty("items").EnumerateArray().Select(i => i.GetProperty("customerId").GetInt32()).ToArray();

        Assert.Equal(new[] { 102 }, await Ids("q=Neri"));
        Assert.Equal(new[] { 101 }, await Ids("q=0123456"));
        Assert.Equal(new[] { 102 }, await Ids("filter=disabled"));
        Assert.Equal(new[] { 103, 102 }, await Ids("filter=unassigned"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.GetAsync("/api/v1/customers?filter=x")).StatusCode);

        var summary = await Json(await client.GetAsync("/api/v1/customers/summary"));
        Assert.Equal(3, summary.GetProperty("total").GetInt32());
        Assert.Equal(1, summary.GetProperty("disabled").GetInt32());
        Assert.Equal(2, summary.GetProperty("unassigned").GetInt32());
    }

    [Fact]
    public async Task Opening_card_and_tax_profile_is_logged()
    {
        await SeedAsync();
        var (client, staffId) = await SignedInAsync();

        var header = await Json(await client.GetAsync("/api/v1/customers/101"));
        var profile = await Json(await client.GetAsync("/api/v1/customers/101/tax-profile"));

        Assert.Equal("Marco Conti", header.GetProperty("advisor").GetProperty("name").GetString());
        Assert.Equal("Forfettario", profile.GetProperty("accountingRegimeLabel").GetString());
        Assert.Equal("Ditta individuale", profile.GetProperty("legalFormLabel").GetString());
        Assert.True(profile.GetProperty("hasActiveDelegation").GetBoolean());

        var log = await _factory.WithHubAsync(db => db.AccessLog.OrderBy(a => a.Id).ToListAsync());
        Assert.Equal(["Header", "TaxProfile"], log.Select(a => a.Section));
        Assert.All(log, a => { Assert.Equal(staffId, a.StaffUserId); Assert.Equal(101, a.CustomerId); });
    }

    [Fact]
    public async Task Unknown_customer_is_404_and_not_logged()
    {
        await SeedAsync();
        var (client, _) = await SignedInAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/customers/999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/customers/999/tax-profile")).StatusCode);
        Assert.Empty(await _factory.WithHubAsync(db => db.AccessLog.ToListAsync()));
    }

    [Fact]
    public async Task Requires_sign_in()
    {
        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/customers")).StatusCode);
    }
}
