using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Modules.Commerce;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Commerce;

/// <summary>Orders and subscriptions read from WooCommerce (D-129, REQ-AUT-009). All data is fictitious.</summary>
public sealed class CommerceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);
    public CommerceTests() => _factory.Clock.SetUtcNow(Now);
    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> StaffAsync()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var staff = await _factory.AddStaffAsync("anna@consulens.test", isSuperAdmin: true, displayName: "Anna Admin");
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return client;
    }

    private Task<T> SyncAsync<T>(Func<CommerceSyncService, Task<T>> work)
    {
        var scope = _factory.Services.CreateScope();
        return work(scope.ServiceProvider.GetRequiredService<CommerceSyncService>()).ContinueWith(t => { scope.Dispose(); return t.Result; });
    }

    private static WooSubscriptionData Sub(long id, string status, DateTimeOffset modified, DateTimeOffset? next = null, string email = "giulia@esempio.it") =>
        new(id, 9101, email, status, 7000, "Forfettario annuale", 55, "year", 1, 390, "Carta", Now.AddMonths(-11), next ?? Now.AddDays(30), Now.AddMonths(-11),
            null, null, modified);

    [Fact]
    public async Task The_copy_follows_WooCommerce_and_raises_each_change_once()
    {
        var client = await StaffAsync();
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9101, FirstName = "Giulia", LastName = "Verdi", Email = "giulia@esempio.it" }));
        _factory.Commerce.Subscriptions.Add(Sub(80, "active", Now.AddDays(-20)));
        _factory.Commerce.Orders.Add(new WooOrderData(7000, 9101, "Giulia@Esempio.it", "completed", "7000", 390, "Carta", Now.AddMonths(-11), Now.AddMonths(-11),
            Now.AddMonths(-11), [new WooOrderItemData(1, 55, null, "Forfettario annuale", 1, 390)]));

        // First read: history only, no events for what happened before the Hub.
        var first = await SyncAsync(s => s.SyncAsync(CancellationToken.None));
        Assert.Equal((1, 1), (first.Orders, first.Subscriptions));
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<AutomationEvent>().CountAsync()));
        Assert.Equal(80, await _factory.WithHubAsync(db => db.Set<WooOrder>().Select(o => o.SubscriptionId).SingleAsync()));

        // A failed renewal: on-hold once, whatever the number of reads and webhooks.
        _factory.Commerce.Subscriptions.Add(Sub(80, "on-hold", Now.AddMinutes(-5)));
        await SyncAsync(s => s.SyncAsync(CancellationToken.None));
        await SyncAsync(s => s.SyncAsync(CancellationToken.None));
        await SyncAsync(s => s.RefreshAsync("subscription.updated", 80, CancellationToken.None));
        var e = await _factory.WithHubAsync(db => db.Set<AutomationEvent>().SingleAsync());
        Assert.Equal((AutomationEventKinds.SubscriptionRenewalFailed, 101), (e.Kind, e.CustomerId));

        // Back to active with the renewal in 5 days: "renewal due" once for that date.
        _factory.Commerce.Subscriptions.Add(Sub(80, "active", Now.AddMinutes(-1), next: Now.AddDays(5)));
        await SyncAsync(s => s.SyncAsync(CancellationToken.None));
        await SyncAsync(s => s.SyncAsync(CancellationToken.None));
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Set<AutomationEvent>().CountAsync(x => x.Kind == AutomationEventKinds.SubscriptionRenewalDue)));

        var card = await (await client.GetAsync("/api/v1/customers/101/commerce")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("active", card.GetProperty("subscriptions")[0].GetProperty("status").GetString());
        Assert.Equal("Forfettario annuale", card.GetProperty("orders")[0].GetProperty("items")[0].GetString());
    }

    [Fact]
    public async Task A_paid_order_raises_once_and_a_new_subscription_wins_the_open_sale()
    {
        var client = await StaffAsync();
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 102, WordPressId = 9102, FirstName = "Luca", LastName = "Neri", Email = "luca@esempio.it" }));
        (await client.PostAsJsonAsync("/api/v1/opportunities", new { email = "luca@esempio.it", firstName = "Luca", lastName = "Neri", taxRegime = "Forfettario" }))
            .EnsureSuccessStatusCode();
        await SyncAsync(s => s.SyncAsync(CancellationToken.None)); // nothing yet: sets the starting point

        _factory.Commerce.Orders.Add(new WooOrderData(7100, 9102, "luca@esempio.it", "pending", "7100", 390, null, Now, null, Now.AddMinutes(1), [new WooOrderItemData(5, 55, null, "Forfettario annuale", 1, 390)]));
        await SyncAsync(s => s.SyncAsync(CancellationToken.None));
        _factory.Commerce.Orders.Add(new WooOrderData(7100, 9102, "luca@esempio.it", "processing", "7100", 390, "Carta", Now, Now.AddMinutes(2), Now.AddMinutes(2), [new WooOrderItemData(5, 55, null, "Forfettario annuale", 1, 390)]));
        _factory.Commerce.Subscriptions.Add(Sub(81, "active", Now.AddMinutes(2), email: "luca@esempio.it") with { WooCustomerId = 9102, ParentOrderId = 7100 });
        await SyncAsync(s => s.SyncAsync(CancellationToken.None));
        await SyncAsync(s => s.RefreshAsync("order.updated", 7100, CancellationToken.None));

        var paid = await _factory.WithHubAsync(db => db.Set<AutomationEvent>().Where(x => x.Kind == AutomationEventKinds.OrderPaid).ToListAsync());
        Assert.Equal(102, Assert.Single(paid).CustomerId);
        Assert.Contains("55", paid[0].Payload);
        var sale = await _factory.WithHubAsync(db => db.Set<Opportunity>().SingleAsync());
        Assert.Equal((OpportunityStage.Won, 102, 7100), (sale.Stage, sale.WonCustomerId, sale.WonOrderId));
        Assert.NotNull(sale.ActivationCaseId);
    }

    [Fact]
    public async Task The_webhook_needs_the_signature_and_reads_the_object_again()
    {
        await StaffAsync();
        _factory.Commerce.Orders.Add(new WooOrderData(7200, null, "x@esempio.it", "processing", "7200", 10, null, Now, Now, Now, []));
        var anon = _factory.CreateClient();
        var body = """{"id":7200,"status":"cancelled"}""";
        HttpRequestMessage Request(string signature)
        {
            var r = new HttpRequestMessage(HttpMethod.Post, "/api/public/v1/woocommerce/webhook") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            r.Headers.Add("X-WC-Webhook-Topic", "order.updated");
            r.Headers.Add("X-WC-Webhook-Signature", signature);
            return r;
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.SendAsync(Request("firma-falsa"))).StatusCode);
        var signature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes("segreto-woo-di-prova"), Encoding.UTF8.GetBytes(body)));
        (await anon.SendAsync(Request(signature))).EnsureSuccessStatusCode();
        // The status comes from the API, not from the body.
        Assert.Equal("processing", await _factory.WithHubAsync(db => db.Set<WooOrder>().Select(o => o.Status).SingleAsync()));
    }

    [Fact]
    public void The_REST_shapes_are_read_in_GMT()
    {
        using var doc = JsonDocument.Parse("""
            {"id":81,"customer_id":0,"status":"active","parent_id":7100,"billing_period":"month","billing_interval":"1","total":"32.50",
             "billing":{"email":" Luca@Esempio.IT "},"date_modified_gmt":"2026-12-16T08:00:00","next_payment_date_gmt":"2027-01-16T08:00:00",
             "end_date_gmt":"","line_items":[{"id":3,"product_id":56,"name":"Forfettario mensile","quantity":1,"total":"32.50"}]}
            """);
        var s = WooJson.Subscription(doc.RootElement);
        Assert.Equal((81L, (long?)null, "luca@esempio.it", 32.50m, 56L), (s.Id, s.WooCustomerId, s.Email, s.Total, s.ProductId!.Value));
        Assert.Equal(new DateTimeOffset(2027, 1, 16, 8, 0, 0, TimeSpan.Zero), s.NextPaymentDate);
        Assert.Null(s.EndDate);
    }
}
