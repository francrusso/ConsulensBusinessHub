using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Access;

public sealed record RoleView(Guid Id, string Name, string? Description, bool IsDefault, IReadOnlyList<string> Permissions, int MemberCount, int Version);

/// <summary>Roles and effective permissions (REQ-ORG-004, 005). Only a Super Administrator changes them (SECURITY.md §3).</summary>
public sealed class AccessService(HubDbContext db, AuditTrail audit)
{
    /// <summary>Permissions of an active staff member; empty for anyone else.</summary>
    public async Task<IReadOnlySet<string>> GetPermissionsAsync(Guid staffId, CancellationToken ct)
    {
        var staff = await db.StaffUsers.AsNoTracking().Where(s => s.Id == staffId && s.IsActive)
            .Select(s => new { s.IsSuperAdmin }).SingleOrDefaultAsync(ct);
        if (staff is null) return new HashSet<string>();
        var assigned = db.Set<StaffUserRole>().Where(r => r.StaffUserId == staffId).Select(r => r.RoleId);
        var fromRoles = (await db.Set<RolePermission>()
                .Where(p => db.Set<Role>().Any(r => r.Id == p.RoleId && (r.IsDefault || assigned.Contains(r.Id))))
                .Select(p => p.Permission).Distinct().ToListAsync(ct))
            .Where(Permissions.Codes.Contains).ToHashSet();
        // A Super Administrator has everything except what only a role gives (time.report, SECURITY §16.2).
        if (staff.IsSuperAdmin) fromRoles.UnionWith(Permissions.Codes.Except(Permissions.RoleOnly));
        return fromRoles;
    }

    public async Task<IReadOnlyList<RoleView>> ListRolesAsync(CancellationToken ct)
    {
        var roles = await db.Set<Role>().AsNoTracking().Include(r => r.Permissions).OrderByDescending(r => r.IsDefault).ThenBy(r => r.Name).ToListAsync(ct);
        var active = await db.StaffUsers.CountAsync(s => s.IsActive, ct);
        var counts = await db.Set<StaffUserRole>().GroupBy(r => r.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return roles.Select(r => View(r, r.IsDefault ? active : counts.GetValueOrDefault(r.Id))).ToList();
    }

    public async Task<RoleView> SetRolePermissionsAsync(Guid actorId, Guid roleId, int? expectedVersion, IReadOnlyCollection<string> permissions, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == actorId && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Solo un Super Amministratore può cambiare ruoli e permessi.");
        var role = await db.Set<Role>().Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == roleId, ct) ?? throw HubException.NotFound("Ruolo");
        VersionCheck.Ensure(role, expectedVersion);
        var before = role.AuditView();
        if (role.SetPermissions(permissions.ToHashSet()))
        {
            audit.Record(actorId, "role.permissions_changed", "Role", role.Id, before, role.AuditView());
            await db.SaveChangesAsync(ct);
        }
        return View(role, role.IsDefault ? await db.StaffUsers.CountAsync(s => s.IsActive, ct)
            : await db.Set<StaffUserRole>().CountAsync(r => r.RoleId == role.Id, ct));
    }

    private static RoleView View(Role r, int members) =>
        new(r.Id, r.Name, r.Description, r.IsDefault, r.PermissionCodes.Order().ToList(), members, r.Version);
}
