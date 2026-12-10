using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Customers;

/// <summary>
/// Configuration section "CustomerLinks" (REQ-CLI-010): address templates of the quick links on the customer card.
/// Placeholders: {customerId}, {wordPressId}, {email}, {taxCode}, {vatNumber}; values are URL-encoded.
/// An empty template hides the link. Only https addresses are accepted.
/// </summary>
public sealed class CustomerLinksOptions
{
    public const string SectionName = "CustomerLinks";

    /// <summary>The Platform has no page per customer: the consultant picks the customer from a list kept in session.</summary>
    public string? PlatformCustomer { get; set; }
    public string? WooCommerceOrders { get; set; }
    public string? WordPressUser { get; set; }
}

public sealed record CustomerLink(string Kind, string Label, string Url);

public sealed class CustomerLinks(PlatformDbContext platform, IOptions<CustomerLinksOptions> options)
{
    public async Task<IReadOnlyList<CustomerLink>> GetAsync(int customerId, CancellationToken ct)
    {
        var c = await platform.Customers.SingleOrDefaultAsync(x => x.CustomerId == customerId, ct) ?? throw HubException.NotFound("Cliente");
        var o = options.Value;
        var links = new List<CustomerLink>();
        void Add(string kind, string label, string? template)
        {
            var url = Fill(template, c);
            if (url is not null) links.Add(new CustomerLink(kind, label, url));
        }
        Add("platform", "Cerca il cliente nella Piattaforma", o.PlatformCustomer);
        Add("wooOrders", "Ordini in WooCommerce", c.WordPressId > 0 ? o.WooCommerceOrders : null);
        Add("wordPressUser", "Utente in WordPress", c.WordPressId > 0 ? o.WordPressUser : null);
        return links;
    }

    internal static string? Fill(string? template, PlatformCustomer c)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        var url = template
            .Replace("{customerId}", c.CustomerId.ToString(), StringComparison.Ordinal)
            .Replace("{wordPressId}", c.WordPressId.ToString(), StringComparison.Ordinal)
            .Replace("{email}", Uri.EscapeDataString(c.Email), StringComparison.Ordinal)
            .Replace("{taxCode}", Uri.EscapeDataString(c.TaxCode ?? ""), StringComparison.Ordinal)
            .Replace("{vatNumber}", Uri.EscapeDataString(c.VatNumber ?? ""), StringComparison.Ordinal);
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : null;
    }
}
