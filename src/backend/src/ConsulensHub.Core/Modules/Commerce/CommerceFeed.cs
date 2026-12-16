using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Commerce;

public sealed record WooOrderItemData(long LineId, long ProductId, long? VariationId, string Name, int Quantity, decimal Total);
public sealed record WooOrderData(long Id, long? WooCustomerId, string Email, string Status, string? Number, decimal Total, string? PaymentMethodTitle,
    DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, DateTimeOffset ModifiedAt, IReadOnlyList<WooOrderItemData> Items);
public sealed record WooSubscriptionData(long Id, long? WooCustomerId, string Email, string Status, long? ParentOrderId, string? PlanName, long? ProductId,
    string? BillingPeriod, int BillingInterval, decimal Total, string? PaymentMethodTitle, DateTimeOffset? StartDate, DateTimeOffset? NextPaymentDate,
    DateTimeOffset? LastPaymentDate, DateTimeOffset? PaymentRetryDate, DateTimeOffset? EndDate, DateTimeOffset ModifiedAt);

public sealed record FeedPage<T>(IReadOnlyList<T> Items, bool HasMore);

/// <summary>
/// Where orders and subscriptions come from (D-129): WooCommerce today, the Platform later. Only this interface changes when the source changes.
/// </summary>
public interface ICommerceFeed
{
    bool IsConfigured { get; }
    Task<FeedPage<WooOrderData>> OrdersModifiedAfterAsync(DateTimeOffset after, int page, CancellationToken ct);
    Task<FeedPage<WooSubscriptionData>> SubscriptionsModifiedAfterAsync(DateTimeOffset after, int page, CancellationToken ct);
    Task<WooOrderData?> OrderAsync(long id, CancellationToken ct);
    Task<WooSubscriptionData?> SubscriptionAsync(long id, CancellationToken ct);
}

public sealed class CommerceOptions
{
    public const string SectionName = "Modules:Commerce";
    /// <summary>Shop address, e.g. https://www.consulens.it. Empty: the copy is not refreshed.</summary>
    public string? WooBaseUrl { get; set; }
    /// <summary>REST key with **read** permission only (SECURITY §14.3). Secrets of the server.</summary>
    public string? WooConsumerKey { get; set; }
    public string? WooConsumerSecret { get; set; }
    /// <summary>Secret of the WooCommerce webhooks (signature X-WC-Webhook-Signature).</summary>
    public string? WooWebhookSecret { get; set; }
    /// <summary>The first refresh reads orders modified in the last N days (subscriptions: all).</summary>
    public int FirstOrderLookBackDays { get; set; } = 730;
    /// <summary>"Renewal due" is raised this many days before the next payment (REQ-AUT-003).</summary>
    public int RenewalDueDays { get; set; } = 7;
}

/// <summary>WooCommerce REST API v3, read only (D-129). Dates asked and read in GMT.</summary>
public sealed class WooCommerceFeed(HttpClient http, IOptions<CommerceOptions> options) : ICommerceFeed
{
    private const int PageSize = 100;
    private readonly CommerceOptions _o = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_o.WooBaseUrl) && !string.IsNullOrWhiteSpace(_o.WooConsumerKey)
                                && !string.IsNullOrWhiteSpace(_o.WooConsumerSecret);

    public async Task<FeedPage<WooOrderData>> OrdersModifiedAfterAsync(DateTimeOffset after, int page, CancellationToken ct)
    {
        var items = await ListAsync("orders", after, page, ct);
        return new FeedPage<WooOrderData>(items.Select(WooJson.Order).ToList(), items.Count == PageSize);
    }

    public async Task<FeedPage<WooSubscriptionData>> SubscriptionsModifiedAfterAsync(DateTimeOffset after, int page, CancellationToken ct)
    {
        var items = await ListAsync("subscriptions", after, page, ct);
        return new FeedPage<WooSubscriptionData>(items.Select(WooJson.Subscription).ToList(), items.Count == PageSize);
    }

    public async Task<WooOrderData?> OrderAsync(long id, CancellationToken ct) => await GetAsync($"orders/{id}", ct) is { } j ? WooJson.Order(j) : null;
    public async Task<WooSubscriptionData?> SubscriptionAsync(long id, CancellationToken ct) =>
        await GetAsync($"subscriptions/{id}", ct) is { } j ? WooJson.Subscription(j) : null;

    private async Task<List<JsonElement>> ListAsync(string resource, DateTimeOffset after, int page, CancellationToken ct)
    {
        var query = $"{resource}?modified_after={Uri.EscapeDataString(after.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture))}"
                    + $"&dates_are_gmt=true&orderby=modified&order=asc&per_page={PageSize}&page={page}&status=any";
        var json = await GetAsync(query, ct) ?? throw new InvalidOperationException($"WooCommerce: {resource} non trovati");
        return json.EnumerateArray().Select(e => e.Clone()).ToList();
    }

    private async Task<JsonElement?> GetAsync(string path, CancellationToken ct)
    {
        if (!IsConfigured) throw new InvalidOperationException("WooCommerce non configurato (Modules:Commerce).");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{_o.WooBaseUrl!.TrimEnd('/')}/wp-json/wc/v3/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_o.WooConsumerKey}:{_o.WooConsumerSecret}")));
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.Clone();
    }
}

/// <summary>Reads the REST shapes of WooCommerce and WooCommerce Subscriptions, tolerant of missing fields.</summary>
public static class WooJson
{
    public static WooOrderData Order(JsonElement o) => new(
        Long(o, "id") ?? 0, NonZero(Long(o, "customer_id")), Email(o), Str(o, "status") ?? "", Str(o, "number"), Dec(o, "total"),
        Str(o, "payment_method_title"), Date(o, "date_created_gmt") ?? DateTimeOffset.MinValue, Date(o, "date_paid_gmt"),
        Date(o, "date_modified_gmt") ?? DateTimeOffset.MinValue,
        o.TryGetProperty("line_items", out var lines) && lines.ValueKind == JsonValueKind.Array
            ? lines.EnumerateArray().Select(l => new WooOrderItemData(Long(l, "id") ?? 0, Long(l, "product_id") ?? 0, NonZero(Long(l, "variation_id")),
                Str(l, "name") ?? "", (int)(Long(l, "quantity") ?? 1), Dec(l, "total"))).ToList()
            : []);

    public static WooSubscriptionData Subscription(JsonElement s)
    {
        var first = s.TryGetProperty("line_items", out var lines) && lines.ValueKind == JsonValueKind.Array && lines.GetArrayLength() > 0
            ? lines[0] : (JsonElement?)null;
        return new WooSubscriptionData(Long(s, "id") ?? 0, NonZero(Long(s, "customer_id")), Email(s), Str(s, "status") ?? "", NonZero(Long(s, "parent_id")),
            first is { } f ? Str(f, "name") : null, first is { } g ? NonZero(Long(g, "product_id")) : null, Str(s, "billing_period"),
            (int)(Long(s, "billing_interval") ?? 1), Dec(s, "total"), Str(s, "payment_method_title"),
            Date(s, "start_date_gmt") ?? Date(s, "date_created_gmt"), Date(s, "next_payment_date_gmt"), Date(s, "last_payment_date_gmt"),
            Date(s, "payment_retry_date_gmt"), Date(s, "end_date_gmt"), Date(s, "date_modified_gmt") ?? DateTimeOffset.MinValue);
    }

    private static string Email(JsonElement o) =>
        (o.TryGetProperty("billing", out var b) && b.ValueKind == JsonValueKind.Object ? Str(b, "email") : null)?.Trim().ToLowerInvariant() ?? "";

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() is { Length: > 0 } s ? s : null,
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        } : null;

    private static long? Long(JsonElement o, string name) =>
        Str(o, name) is { } s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static long? NonZero(long? v) => v is null or 0 ? null : v;

    private static decimal Dec(JsonElement o, string name) =>
        Str(o, name) is { } s && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m;

    /// <summary>The *_gmt fields have no zone: they are UTC. Empty or "0000-…" is no date.</summary>
    private static DateTimeOffset? Date(JsonElement o, string name) =>
        Str(o, name) is { } s && !s.StartsWith("0000", StringComparison.Ordinal)
        && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? new DateTimeOffset(d, TimeSpan.Zero) : null;
}
