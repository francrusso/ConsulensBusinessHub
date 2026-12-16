using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Access;

/// <summary>
/// A set of permissions. A default role applies to every active staff member; other roles apply to the people
/// assigned to them (StaffUserRoles). Effective permissions = union of the roles; Super Administrator = all.
/// </summary>
public sealed class Role : IVersioned
{
    /// <summary>Seeded in the migration: every staff member, all permissions (D-024, D-025).</summary>
    public static readonly Guid DefaultRoleId = new("0193a7c0-0000-7000-8000-000000000001");

    private readonly List<RolePermission> _permissions = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }
    public bool IsDefault { get; private set; }
    public int Version { get; private set; } = 1;
    public IReadOnlyCollection<RolePermission> Permissions => _permissions;

    private Role() { }

    public IReadOnlySet<string> PermissionCodes => _permissions.Select(p => p.Permission).ToHashSet();

    public object AuditView() => new { Name, IsDefault, Permissions = _permissions.Select(p => p.Permission).Order().ToList() };

    internal bool SetPermissions(IReadOnlySet<string> codes)
    {
        var unknown = codes.Except(Access.Permissions.Codes).ToList();
        if (unknown.Count > 0) throw HubException.Validation($"Permessi sconosciuti: {string.Join(", ", unknown)}.");
        var current = PermissionCodes;
        if (current.SetEquals(codes)) return false;
        _permissions.RemoveAll(p => !codes.Contains(p.Permission));
        foreach (var code in codes.Except(current)) _permissions.Add(new RolePermission(Id, code));
        Version++;
        return true;
    }
}

public sealed class RolePermission(Guid roleId, string permission)
{
    public Guid RoleId { get; private set; } = roleId;
    public string Permission { get; private set; } = permission;
}

/// <summary>Assignment of a non-default role to a person (used when roles other than the default are created).</summary>
public sealed class StaffUserRole(Guid staffUserId, Guid roleId)
{
    public Guid StaffUserId { get; private set; } = staffUserId;
    public Guid RoleId { get; private set; } = roleId;
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Roles");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.Name).IsUnique();
        builder.Property(x => x.Description).HasMaxLength(300);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasMany(x => x.Permissions).WithOne().HasForeignKey(p => p.RoleId);
        builder.Navigation(x => x.Permissions).HasField("_permissions");
        builder.HasData(new
        {
            Id = Role.DefaultRoleId, Name = "Personale", Description = (string?)"Tutto il personale: vede e può fare tutto (D-024, D-025).",
            IsDefault = true, Version = 1,
        });
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("RolePermissions");
        builder.HasKey(x => new { x.RoleId, x.Permission });
        builder.Property(x => x.Permission).HasMaxLength(60);
        // Bulk email and automations are never part of the default role: they are given explicitly (SECURITY §13.2, §14.1).
        builder.HasData(Permissions.All.Where(p => !Permissions.ExplicitOnly.Contains(p.Code))
            .Select(p => new { RoleId = Role.DefaultRoleId, Permission = p.Code }).ToArray());
    }
}

internal sealed class StaffUserRoleConfiguration : IEntityTypeConfiguration<StaffUserRole>
{
    public void Configure(EntityTypeBuilder<StaffUserRole> builder)
    {
        builder.ToTable("StaffUserRoles");
        builder.HasKey(x => new { x.StaffUserId, x.RoleId });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
    }
}
