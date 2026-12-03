using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;

namespace ConsulensHub.Tests.Api;

public sealed class OrganizationApiTests : IDisposable
{
    private readonly HubApiFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    /// <summary>Signed-in Super Administrator with the anti-forgery header already set.</summary>
    private async Task<HttpClient> AdminClientAsync()
    {
        var admin = await _factory.AddStaffAsync("admin@consulens.test", isSuperAdmin: true);
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={admin.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>());

    private static HttpRequestMessage Patch(string url, object body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, url) { Content = JsonContent.Create(body) };
        if (ifMatch is not null) request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return request;
    }

    [Fact]
    public async Task Create_then_update_with_etag()
    {
        var client = await AdminClientAsync();

        var created = await client.PostAsJsonAsync("/api/v1/staff", new { email = "sara@consulens.test", displayName = "Sara" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await Json(created)).GetProperty("id").GetGuid();

        var get = await client.GetAsync($"/api/v1/staff/{id}");
        var etag = get.Headers.ETag!.Tag;
        var updated = await client.SendAsync(Patch($"/api/v1/staff/{id}", new { displayName = "Sara Ricci" }, etag));

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("Sara Ricci", (await Json(updated)).GetProperty("displayName").GetString());
        Assert.NotEqual(etag, updated.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task Missing_if_match_is_428_and_old_version_is_412()
    {
        var client = await AdminClientAsync();
        var created = await client.PostAsJsonAsync("/api/v1/staff", new { email = "sara@consulens.test", displayName = "Sara" });
        var id = (await Json(created)).GetProperty("id").GetGuid();
        await client.SendAsync(Patch($"/api/v1/staff/{id}", new { displayName = "Sara R." }, "\"1\""));

        var missing = await client.SendAsync(Patch($"/api/v1/staff/{id}", new { displayName = "X" }, null));
        var stale = await client.SendAsync(Patch($"/api/v1/staff/{id}", new { displayName = "X" }, "\"1\""));

        Assert.Equal((HttpStatusCode)428, missing.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal("application/problem+json", stale.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Business_rule_refusals_are_problems_with_italian_detail()
    {
        var client = await AdminClientAsync();

        var invalid = await client.PostAsJsonAsync("/api/v1/staff", new { email = "non-una-email", displayName = "X" });
        await client.PostAsJsonAsync("/api/v1/staff", new { email = "sara@consulens.test", displayName = "Sara" });
        var duplicate = await client.PostAsJsonAsync("/api/v1/staff", new { email = "sara@consulens.test", displayName = "Sara" });
        var missing = await client.GetAsync($"/api/v1/staff/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.Equal("Indirizzo email non valido.", (await Json(invalid)).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Same_idempotency_key_returns_the_first_response()
    {
        var client = await AdminClientAsync();
        var key = Guid.NewGuid().ToString();

        HttpRequestMessage Create() => new(HttpMethod.Post, "/api/v1/teams")
        {
            Content = JsonContent.Create(new { name = "Vendite", kind = "Sales" }),
            Headers = { { "Idempotency-Key", key } },
        };
        var first = await client.SendAsync(Create());
        var second = await client.SendAsync(Create());

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.True(second.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal((await Json(first)).GetProperty("id").GetGuid(), (await Json(second)).GetProperty("id").GetGuid());
        Assert.Single((await Json(await client.GetAsync("/api/v1/teams"))).EnumerateArray());
    }

    [Fact]
    public async Task Writes_without_the_anti_forgery_header_are_refused()
    {
        var admin = await _factory.AddStaffAsync("admin@consulens.test", isSuperAdmin: true);
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={admin.Id}")).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync("/api/v1/teams", new { name = "Vendite" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Micro_team_flow_is_visible_in_the_audit()
    {
        var client = await AdminClientAsync();
        var advisor = await _factory.AddStaffAsync("commercialista@consulens.test");
        var analyst = await _factory.AddStaffAsync("analista@consulens.test");

        var created = await client.PostAsJsonAsync("/api/v1/micro-teams", new
        {
            name = "Team Conti", advisorStaffUserId = advisor.Id, advisorPlatformUserId = 567, taxAnalystStaffUserIds = new[] { analyst.Id },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var team = await Json(created);
        var id = team.GetProperty("id").GetGuid();

        var members = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/micro-teams/{id}/members")
        { Content = JsonContent.Create(new { taxAnalystStaffUserIds = Array.Empty<Guid>() }) };
        members.Headers.TryAddWithoutValidation("If-Match", $"\"{team.GetProperty("version").GetInt32()}\"");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(members)).StatusCode);

        var audit = await Json(await client.GetAsync($"/api/v1/audit?entityType=MicroTeam&entityId={id}"));
        var actions = audit.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("action").GetString()).ToList();
        Assert.Equal(["microteam.members_changed", "microteam.created"], actions);
    }
}
