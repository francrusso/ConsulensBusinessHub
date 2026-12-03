using System.Net;
using System.Net.Http.Json;
using ConsulensHub.Api.Auth;

namespace ConsulensHub.Tests.Api;

public sealed class AuthTests : IDisposable
{
    private readonly HubApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private async Task<(HttpClient Client, Guid StaffId)> SignedInClientAsync()
    {
        var staff = await _factory.AddStaffAsync("mario@consulens.test");
        var client = _factory.CreateClient(); // keeps cookies between requests
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        return (client, staff.Id);
    }

    [Fact]
    public async Task Without_a_session_the_api_answers_401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/v1/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Signed_in_staff_gets_its_profile_and_an_anti_forgery_token()
    {
        var (client, staffId) = await SignedInClientAsync();

        var response = await client.GetAsync("/api/v1/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.Equal(staffId, me!.Id);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("XSRF-TOKEN="));
    }

    [Fact]
    public async Task Session_cookie_is_http_only_and_same_site_strict()
    {
        var staff = await _factory.AddStaffAsync("mario@consulens.test");

        var response = await _factory.CreateClient().GetAsync($"/__test/sign-in?staffId={staff.Id}");

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("hub.session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Deactivated_staff_loses_access_at_the_next_request()
    {
        var (client, staffId) = await SignedInClientAsync();
        await _factory.DeactivateAsync(staffId);

        var response = await client.GetAsync("/api/v1/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Session_expires_after_8_hours_even_when_active()
    {
        var (client, _) = await SignedInClientAsync();
        _factory.Clock.Advance(TimeSpan.FromHours(8) + TimeSpan.FromMinutes(1));

        var response = await client.GetAsync("/api/v1/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_without_anti_forgery_token_is_rejected()
    {
        var (client, _) = await SignedInClientAsync();

        var response = await client.PostAsync("/api/v1/auth/logout", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Logout_with_anti_forgery_token_ends_the_session()
    {
        var (client, _) = await SignedInClientAsync();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        var logout = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Login_is_unavailable_when_google_is_not_configured()
    {
        var response = await _factory.CreateClient().GetAsync("/api/v1/auth/login");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Theory]
    [InlineData("//evil.example/path", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/clienti/123", "/clienti/123")]
    public void Return_url_stays_inside_the_hub(string requested, string expected)
    {
        Assert.Equal(expected, AuthEndpoints.SafeReturnUrl(requested));
    }
}
