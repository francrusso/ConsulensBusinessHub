using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Commerce;

/// <summary>
/// Copy of a WooCommerce order (D-129, DATABASE_SCHEMA B.17): read directly from WooCommerce for now, later from the Platform, always through
/// <see cref="ICommerceFeed"/>. Customer page, cases of plus services, won sales and automations read this copy.
/// </summary>
public sealed class WooOrder
{
    public static readonly string[] PaidStatuses = ["processing", "completed"];

    public long Id { get; private set; }
    public long? WooCustomerId { get; private set; }
    public int? CustomerId { get; private set; }
    public string Email { get; private set; } = "";
    public string Status { get; private set; } = "";
    public string? Number { get; private set; }
    public decimal Total { get; private set; }
    public string? PaymentMethodTitle { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public long? SubscriptionId { get; private set; }
    public DateTimeOffset ModifiedAt { get; private set; }
    public DateTimeOffset SyncedAt { get; private set; }
    public List<WooOrderItem> Items { get; private set; } = [];

    public bool IsPaid => PaidAt is not null && PaidStatuses.Contains(Status);

    internal static WooOrder Create(long id) => new() { Id = id };

    /// <summary>Copies the fields; true when the order has just become paid (the event starts automations once).</summary>
    internal bool Apply(WooOrderData d, int? customerId, DateTimeOffset now)
    {
        var wasPaid = IsPaid;
        WooCustomerId = d.WooCustomerId; CustomerId = customerId; Email = d.Email; Status = d.Status; Number = d.Number; Total = d.Total;
        PaymentMethodTitle = d.PaymentMethodTitle; CreatedAt = d.CreatedAt; PaidAt = d.PaidAt; ModifiedAt = d.ModifiedAt; SyncedAt = now;
        Items.RemoveAll(i => d.Items.All(x => x.LineId != i.LineId));
        foreach (var x in d.Items)
        {
            var item = Items.FirstOrDefault(i => i.LineId == x.LineId);
            if (item is null) Items.Add(item = new WooOrderItem { OrderId = Id, LineId = x.LineId });
            item.Set(x);
        }
        return !wasPaid && IsPaid;
    }

    internal void LinkSubscription(long subscriptionId) => SubscriptionId = subscriptionId;
    internal void LinkCustomer(int? customerId) => CustomerId = customerId;
}

public sealed class WooOrderItem
{
    public long OrderId { get; internal set; }
    public long LineId { get; internal set; }
    public long ProductId { get; private set; }
    public long? VariationId { get; private set; }
    public string Name { get; private set; } = "";
    public int Quantity { get; private set; }
    public decimal Total { get; private set; }

    internal void Set(WooOrderItemData d)
    {
        ProductId = d.ProductId; VariationId = d.VariationId is 0 ? null : d.VariationId; Name = d.Name.Length > 300 ? d.Name[..300] : d.Name;
        Quantity = d.Quantity; Total = d.Total;
    }
}

/// <summary>Copy of a WooCommerce Subscriptions subscription (D-129). Status values as WooCommerce: active, on-hold, cancelled, expired, pending-cancel…</summary>
public sealed class WooSubscription
{
    public long Id { get; private set; }
    public long? WooCustomerId { get; private set; }
    public int? CustomerId { get; private set; }
    public string Email { get; private set; } = "";
    public string Status { get; private set; } = "";
    public long? ParentOrderId { get; private set; }
    public string? PlanName { get; private set; }
    public long? ProductId { get; private set; }
    public string? BillingPeriod { get; private set; }
    public int BillingInterval { get; private set; }
    public decimal Total { get; private set; }
    public string? PaymentMethodTitle { get; private set; }
    public DateTimeOffset? StartDate { get; private set; }
    public DateTimeOffset? NextPaymentDate { get; private set; }
    public DateTimeOffset? LastPaymentDate { get; private set; }
    public DateTimeOffset? PaymentRetryDate { get; private set; }
    public DateTimeOffset? EndDate { get; private set; }
    public DateTimeOffset ModifiedAt { get; private set; }
    public DateTimeOffset SyncedAt { get; private set; }
    /// <summary>The NextPaymentDate the "renewal due" event was raised for: once per renewal (REQ-AUT-003).</summary>
    public DateTimeOffset? RenewalDueRaisedFor { get; private set; }

    internal static WooSubscription Create(long id) => new() { Id = id };

    /// <summary>Copies the fields and returns the status before (null when new).</summary>
    internal string? Apply(WooSubscriptionData d, int? customerId, bool isNew, DateTimeOffset now)
    {
        var before = isNew ? null : Status;
        WooCustomerId = d.WooCustomerId; CustomerId = customerId; Email = d.Email; Status = d.Status; ParentOrderId = d.ParentOrderId;
        PlanName = d.PlanName; ProductId = d.ProductId; BillingPeriod = d.BillingPeriod; BillingInterval = d.BillingInterval; Total = d.Total;
        PaymentMethodTitle = d.PaymentMethodTitle; StartDate = d.StartDate; NextPaymentDate = d.NextPaymentDate; LastPaymentDate = d.LastPaymentDate;
        PaymentRetryDate = d.PaymentRetryDate; EndDate = d.EndDate; ModifiedAt = d.ModifiedAt; SyncedAt = now;
        return before;
    }

    internal void RenewalDueRaised() => RenewalDueRaisedFor = NextPaymentDate;
    internal void LinkCustomer(int? customerId) => CustomerId = customerId;
}

internal sealed class CommerceConfiguration :
    IEntityTypeConfiguration<WooOrder>, IEntityTypeConfiguration<WooOrderItem>, IEntityTypeConfiguration<WooSubscription>
{
    public void Configure(EntityTypeBuilder<WooOrder> e)
    {
        e.ToTable("WooOrders");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Email).HasMaxLength(320);
        e.Property(x => x.Status).HasMaxLength(40);
        e.Property(x => x.Number).HasMaxLength(40);
        e.Property(x => x.Total).HasPrecision(18, 2);
        e.Property(x => x.PaymentMethodTitle).HasMaxLength(200);
        e.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.OrderId).OnDelete(DeleteBehavior.Cascade);
        e.Navigation(x => x.Items).AutoInclude();
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.Email);
        e.HasIndex(x => x.PaidAt);
    }

    public void Configure(EntityTypeBuilder<WooOrderItem> e)
    {
        e.ToTable("WooOrderItems");
        e.HasKey(x => new { x.OrderId, x.LineId });
        e.Property(x => x.Name).HasMaxLength(300);
        e.Property(x => x.Total).HasPrecision(18, 2);
        e.HasIndex(x => x.ProductId);
    }

    public void Configure(EntityTypeBuilder<WooSubscription> e)
    {
        e.ToTable("WooSubscriptions");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Email).HasMaxLength(320);
        e.Property(x => x.Status).HasMaxLength(40);
        e.Property(x => x.PlanName).HasMaxLength(300);
        e.Property(x => x.BillingPeriod).HasMaxLength(20);
        e.Property(x => x.Total).HasPrecision(18, 2);
        e.Property(x => x.PaymentMethodTitle).HasMaxLength(200);
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.Email);
        e.HasIndex(x => new { x.Status, x.NextPaymentDate });
    }
}
