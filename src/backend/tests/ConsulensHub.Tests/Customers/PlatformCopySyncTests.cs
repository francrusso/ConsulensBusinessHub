using System.Net;
using System.Text;
using System.Text.Json;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ConsulensHub.Tests.Customers;

/// <summary>Local copy of the Platform customers from the read API (D-157, API_SPECIFICATION §2bis), against a fake Platform.</summary>
public sealed class PlatformCopySyncTests
{
    private readonly HubDbContext _db = new(new DbContextOptionsBuilder<HubDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));
    private readonly FakePlatform _platform = new();

    private PlatformCopySync Sync() => new(_db, Options.Create(new PlatformApiOptions { BaseUrl = "https://piattaforma.test", ApiKey = "chiave-di-prova" }),
        _clock, NullLogger<PlatformCopySync>.Instance);

    private Task<PlatformCopyResult> RunAsync() => Sync().SyncAllAsync(new HttpClient(_platform), default);

    [Fact]
    public async Task First_run_copies_customers_details_and_advisors_with_the_key()
    {
        _platform.Add(101, "Giulia", "giulia@example.test", advisorId: 7, fingerprint: "a1");
        _platform.Add(102, "Marco", "marco@example.test", advisorId: null, fingerprint: "b1");

        var r = await RunAsync();

        Assert.Equal(new PlatformCopyResult(2, 2, 0, 1), r);
        Assert.All(_platform.Requests, h => Assert.Equal("Bearer chiave-di-prova", h));
        var giulia = await _db.Set<PlatformCustomer>().SingleAsync(c => c.CustomerId == 101);
        Assert.Equal(("Giulia", "a1"), (giulia.FirstName, giulia.Fingerprint));
        Assert.Equal(7, (await _db.Set<PlatformCustomerAdvisor>().SingleAsync()).AdvisorId);
        Assert.Equal("RF01", (await _db.Set<PlatformTaxProfile>().SingleAsync(p => p.CustomerId == 101)).TaxRegimeCode);
        Assert.Single(await _db.Set<PlatformDelegation>().Where(d => d.CustomerId == 101).ToListAsync());
        Assert.NotNull(await Sync().GetSyncedAtAsync(default));
    }

    [Fact]
    public async Task Later_runs_reread_the_detail_only_when_the_fingerprint_changes_and_remove_customers_no_longer_listed()
    {
        _platform.Add(101, "Giulia", "giulia@example.test", advisorId: 7, fingerprint: "a1");
        _platform.Add(102, "Marco", "marco@example.test", advisorId: null, fingerprint: "b1");
        await RunAsync();

        _platform.Customers[101] = _platform.Customers[101] with { FirstName = "Giulia Maria", Fingerprint = "a2", TaxRegime = "RF19" };
        _platform.Customers[102] = _platform.Customers[102] with { AdvisorId = 7 };   // listing data only: no detail needed
        var r = await RunAsync();
        Assert.Equal(1, r.DetailsRead);
        Assert.Equal("RF19", (await _db.Set<PlatformTaxProfile>().SingleAsync(p => p.CustomerId == 101)).TaxRegimeCode);
        Assert.Equal(2, await _db.Set<PlatformCustomerAdvisor>().CountAsync());

        _platform.Customers.Remove(102);
        r = await RunAsync();
        Assert.Equal(1, r.Removed);
        Assert.False(await _db.Set<PlatformCustomer>().AnyAsync(c => c.CustomerId == 102));
        Assert.False(await _db.Set<PlatformCustomerAdvisor>().AnyAsync(a => a.CustomerId == 102));
    }

    [Fact]
    public async Task A_listing_far_smaller_than_the_copy_is_refused_and_the_copy_is_kept()
    {
        for (var id = 1; id <= 30; id++) _platform.Add(id, $"Cliente {id}", $"c{id}@example.test", advisorId: null, fingerprint: "x");
        await RunAsync();

        foreach (var id in Enumerable.Range(1, 25)) _platform.Customers.Remove(id);
        await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
        Assert.Equal(30, await _db.Set<PlatformCustomer>().CountAsync());
    }

    [Fact]
    public async Task Refreshing_one_customer_updates_it_and_removes_it_when_the_platform_no_longer_has_it()
    {
        _platform.Add(101, "Giulia", "giulia@example.test", advisorId: 7, fingerprint: "a1");
        await Sync().RefreshCustomerAsync(new HttpClient(_platform), 101, default);
        Assert.True(await _db.Set<PlatformCustomer>().AnyAsync(c => c.CustomerId == 101));

        _platform.Customers.Remove(101);
        await Sync().RefreshCustomerAsync(new HttpClient(_platform), 101, default);
        Assert.False(await _db.Set<PlatformCustomer>().AnyAsync(c => c.CustomerId == 101));
        Assert.False(await _db.Set<PlatformTaxProfile>().AnyAsync());
    }

    private sealed record FakeCustomer(int Id, string FirstName, string Email, int? AdvisorId, string Fingerprint, string TaxRegime);

    private sealed class FakePlatform : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        public readonly SortedDictionary<int, FakeCustomer> Customers = new();
        public readonly List<string?> Requests = [];

        public void Add(int id, string name, string email, int? advisorId, string fingerprint) =>
            Customers[id] = new FakeCustomer(id, name, email, advisorId, fingerprint, "RF01");

        private static object Listing(FakeCustomer c) => new
        {
            customerId = c.Id, wordPressId = c.Id + 1000, firstName = c.FirstName, lastName = "Rossi", email = c.Email, isDisabled = false,
            advisorId = c.AdvisorId, advisorAssignedAt = c.AdvisorId is null ? (DateTime?)null : new DateTime(2026, 1, 10), fingerprint = c.Fingerprint,
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.Headers.Authorization?.ToString());
            var path = request.RequestUri!.AbsolutePath;
            object? body = null;
            if (path == "/api/hub/v1/customers")
            {
                var page = int.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["page"]!);
                body = new { items = Customers.Values.Skip((page - 1) * 500).Take(500).Select(Listing).ToList() };
            }
            else if (path == "/api/hub/v1/advisors")
                body = new { items = new[] { new { advisorId = 7, firstName = "Luca", lastName = "Bianchi", email = "luca@consulens.test", isMainAdvisor = true } } };
            else if (path.StartsWith("/api/hub/v1/customers/") && Customers.TryGetValue(int.Parse(path[22..]), out var c))
            {
                var listing = JsonSerializer.SerializeToNode(Listing(c), Json)!.AsObject();
                listing["taxProfile"] = JsonSerializer.SerializeToNode(new { taxRegimeCode = c.TaxRegime, legalForm = "Ditta individuale" }, Json);
                listing["delegations"] = JsonSerializer.SerializeToNode(new[] { new { delegationId = 1, status = "ATT", startDate = new DateTime(2026, 1, 1), endDate = new DateTime(2027, 1, 1), isActive = true } }, Json);
                body = listing;
            }
            var response = body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json") };
            return Task.FromResult(response);
        }
    }
}
