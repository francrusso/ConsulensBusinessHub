using System.Net;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ConsulensHub.Tests.PlatformSync;

public sealed class PlatformSyncDispatcherTests
{
    private readonly HubDbContext _db = new(new DbContextOptionsBuilder<HubDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly PlatformApiOptions _options = new() { BaseUrl = "https://piattaforma.test/", ApiKey = "chiave-di-prova", MaxAttempts = 3 };
    private readonly FakeHandler _handler = new();
    private readonly Guid _team = Guid.NewGuid();
    private readonly StaffUser _admin = StaffUser.Create("admin@consulens.test", "Sara Admin", isSuperAdmin: true);

    public PlatformSyncDispatcherTests()
    {
        _db.StaffUsers.Add(_admin);
        _db.SaveChanges();
    }

    private PlatformSyncDispatcher Dispatcher() =>
        new(_db, new NotificationService(_db, _clock), Options.Create(_options), _clock, NullLogger<PlatformSyncDispatcher>.Instance);

    private Task<int> RunAsync() => Dispatcher().DispatchDueAsync(new HttpClient(_handler), 20, default);

    private PlatformSyncMessage Change(int version)
    {
        var m = PlatformSyncMessage.Create("MicroTeamChanged",
            new { microTeamId = _team, advisorId = 567, memberEmails = new[] { "sara@consulens.test" }, isActive = true, version },
            $"microteam:{_team}:v{version}", priority: false, _clock.GetUtcNow());
        _db.PlatformSyncOutbox.Add(m);
        _db.SaveChanges();
        return m;
    }

    private PlatformSyncMessage Revoke(string email)
    {
        var m = PlatformSyncMessage.Create("MicroTeamMemberRevoked", new { microTeamId = _team, email, version = 3 },
            $"microteam:{_team}:revoke:{email}", priority: true, _clock.GetUtcNow());
        _db.PlatformSyncOutbox.Add(m);
        _db.SaveChanges();
        return m;
    }

    [Fact]
    public async Task Revocations_go_first_with_key_and_idempotency_header()
    {
        var change = Change(2);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var revoke = Revoke("luca+test@consulens.test");

        Assert.Equal(2, await RunAsync());

        Assert.Equal(["DELETE", "PUT"], _handler.Requests.Select(r => r.Method));
        Assert.Equal($"https://piattaforma.test/api/hub/v1/micro-teams/{_team}/members/luca%2Btest%40consulens.test", _handler.Requests[0].Url);
        Assert.Equal($"https://piattaforma.test/api/hub/v1/micro-teams/{_team}", _handler.Requests[1].Url);
        Assert.All(_handler.Requests, r => Assert.Equal("Bearer chiave-di-prova", r.Authorization));
        Assert.Equal(revoke.IdempotencyKey, _handler.Requests[0].IdempotencyKey);
        Assert.DoesNotContain("microTeamId", _handler.Requests[1].Body);
        Assert.Contains("\"memberEmails\":[\"sara@consulens.test\"]", _handler.Requests[1].Body);
        Assert.All([change, revoke], m => Assert.Equal(PlatformSyncStatus.Sent, m.Status));
        Assert.Equal(0, await RunAsync());
    }

    [Fact]
    public async Task Conflict_means_already_newer_and_counts_as_sent()
    {
        var m = Change(1);
        _handler.Status = HttpStatusCode.Conflict;
        await RunAsync();
        Assert.Equal(PlatformSyncStatus.Sent, m.Status);
        Assert.Empty(await _db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task Temporary_errors_are_retried_later_then_fail_and_notify()
    {
        var m = Change(1);
        _handler.Status = HttpStatusCode.ServiceUnavailable;

        await RunAsync();
        Assert.Equal((PlatformSyncStatus.Pending, 1), (m.Status, m.Attempts));
        Assert.Equal(_clock.GetUtcNow().AddSeconds(30), m.NextAttemptAt);
        Assert.Equal(0, await RunAsync()); // not due yet

        _clock.Advance(TimeSpan.FromSeconds(30));
        await RunAsync();
        Assert.Equal(_clock.GetUtcNow().AddMinutes(1), m.NextAttemptAt);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await RunAsync();
        Assert.Equal((PlatformSyncStatus.Failed, 3), (m.Status, m.Attempts));
        var n = await _db.Notifications.SingleAsync();
        Assert.Equal((_admin.Id, NotificationKind.MicroTeamSyncError), (n.RecipientStaffUserId, n.Kind));
    }

    [Fact]
    public async Task Refusal_is_permanent_and_network_errors_are_retried()
    {
        var refused = Change(1);
        _handler.Status = HttpStatusCode.UnprocessableEntity;
        await RunAsync();
        Assert.Equal(PlatformSyncStatus.Failed, refused.Status);

        var offline = Change(2);
        _handler.Throw = true;
        await RunAsync();
        Assert.Equal((PlatformSyncStatus.Pending, 1), (offline.Status, offline.Attempts));
    }

    [Fact]
    public async Task Nothing_is_sent_without_https_address_and_key()
    {
        Change(1);
        _options.BaseUrl = "http://piattaforma.test";
        Assert.Equal(0, await RunAsync());
        _options.BaseUrl = "https://piattaforma.test";
        _options.ApiKey = "";
        Assert.Equal(0, await RunAsync());
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(1, 60)]
    [InlineData(3, 240)]
    [InlineData(20, 3600)]
    public void Backoff_grows_and_is_capped(int attempts, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PlatformSyncDispatcher.Backoff(attempts));

    private sealed class FakeHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public bool Throw { get; set; }
        public List<(string Method, string Url, string? Authorization, string? IdempotencyKey, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Throw) throw new HttpRequestException("Rete non raggiungibile");
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("Idempotency-Key", out var v) ? v.Single() : null, body));
            return new HttpResponseMessage(Status) { Content = new StringContent("{\"detail\":\"Dati non validi\"}") };
        }
    }
}
