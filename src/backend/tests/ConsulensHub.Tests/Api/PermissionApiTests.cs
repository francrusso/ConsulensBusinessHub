using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Access;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Tests.Api;

/// <summary>Granular permissions (REQ-ORG-004, D-025): open by default, restricting them is configuration.</summary>
public sealed class PermissionApiTests : IDisposable
{
    private readonly HubApiFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> ClientAsync(string email, bool isSuperAdmin = false)
    {
        var staff = await _factory.AddStaffAsync(email, isSuperAdmin);
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<string[]> MyPermissions(HttpClient client) =>
        (await Json(await client.GetAsync("/api/v1/me"))).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToArray();

    private static HttpRequestMessage Put(Guid roleId, string[] permissions, int? version)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/roles/{roleId}/permissions") { Content = JsonContent.Create(new { permissions }) };
        if (version is not null) request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        return request;
    }

    [Fact]
    public async Task Everyone_has_every_permission_by_default_except_bulk_email_and_automations()
    {
        var client = await ClientAsync("operatore@consulens.test");

        // Bulk email reaches thousands of people: it is given explicitly (SECURITY §13.2).
        Assert.Equal(Permissions.Codes.Where(c => !Permissions.ExplicitOnly.Contains(c)).Order(), await MyPermissions(client));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/audit")).StatusCode);
        var role = Assert.Single((await Json(await client.GetAsync("/api/v1/roles"))).EnumerateArray());
        Assert.True(role.GetProperty("isDefault").GetBoolean());
        Assert.Equal(1, role.GetProperty("memberCount").GetInt32());
    }

    [Fact]
    public async Task Only_a_super_admin_changes_permissions()
    {
        var client = await ClientAsync("operatore@consulens.test");

        var response = await client.SendAsync(Put(Role.DefaultRoleId, [Permissions.CustomersRead], 1));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Restricting_the_default_role_blocks_staff_but_never_a_super_admin()
    {
        var admin = await ClientAsync("admin@consulens.test", isSuperAdmin: true);
        var saved = await admin.SendAsync(Put(Role.DefaultRoleId, [Permissions.CustomersRead, Permissions.NotesWrite], 1));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("\"2\"", saved.Headers.ETag?.Tag);

        var staff = await ClientAsync("operatore@consulens.test");
        Assert.Equal([Permissions.CustomersRead, Permissions.NotesWrite], await MyPermissions(staff));
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/v1/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/v1/staff")).StatusCode); // reading stays open
        var create = await staff.PostAsJsonAsync("/api/v1/staff", new { email = "nuova@consulens.test", displayName = "Nuova" });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/audit")).StatusCode);
        var audited = await _factory.WithHubAsync(db => db.AuditLog.SingleAsync(a => a.Action == "role.permissions_changed"));
        Assert.Contains("audit.read", audited.BeforeJson);
        Assert.DoesNotContain("audit.read", audited.AfterJson);
    }

    [Fact]
    public async Task Unknown_permissions_and_stale_versions_are_refused()
    {
        var admin = await ClientAsync("admin@consulens.test", isSuperAdmin: true);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.SendAsync(Put(Role.DefaultRoleId, ["customers.delete"], 1))).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await admin.SendAsync(Put(Role.DefaultRoleId, [], null))).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await admin.SendAsync(Put(Role.DefaultRoleId, [], 7))).StatusCode);
    }
}
