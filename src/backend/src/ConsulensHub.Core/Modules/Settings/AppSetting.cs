using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Settings;

/// <summary>
/// A setting the Super Administrator changes without development (DATABASE_SCHEMA B.8, D-038), e.g. `Support:AutoCloseDays`.
/// A missing row means "use the default written in the code". Deploy switches (modules on/off) stay in the deploy configuration.
/// </summary>
public sealed class AppSetting
{
    public string Key { get; private set; } = "";
    public string Value { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedByStaffUserId { get; private set; }

    private AppSetting() { }

    internal static AppSetting Create(string key, string value, Guid? staffId, DateTimeOffset now) =>
        new() { Key = key, Value = value, UpdatedByStaffUserId = staffId, UpdatedAt = now };

    internal void Set(string value, Guid? staffId, DateTimeOffset now)
    {
        Value = value;
        UpdatedByStaffUserId = staffId;
        UpdatedAt = now;
    }
}

internal sealed class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> builder)
    {
        builder.ToTable("AppSettings");
        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key).HasMaxLength(100);
        builder.Property(x => x.Value).HasMaxLength(1000).IsRequired().IsConcurrencyToken(); // two saves of the same setting at once: the second fails
        builder.HasOne<Organization.StaffUser>().WithMany().HasForeignKey(x => x.UpdatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
