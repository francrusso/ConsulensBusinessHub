using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Modules.Settings;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Customers;

public sealed record PlatformCopyResult(int Customers, int DetailsRead, int Removed, int Advisors);

/// <summary>
/// Keeps the local copy of the Platform customers up to date from the Platform read API (API_SPECIFICATION §2bis, D-157):
/// - full run (Worker, every 15 minutes): every page of customers and the advisors; the detail (tax profile, delegations) only of the new
///   customers and of those whose fingerprint changed; customers no longer listed are removed from the copy;
/// - single customer (customer card, after a Hub write): re-reads that customer.
/// A failed call leaves the copy as it is. A listing far smaller than the copy is refused (a Platform fault must not wipe the copy).
/// </summary>
public sealed class PlatformCopySync(HubDbContext db, IOptions<PlatformApiOptions> options, TimeProvider clock, ILogger<PlatformCopySync> logger)
{
    public const string SyncedAtKey = "Platform:Copy:SyncedAt";
    internal const int PageSize = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PlatformCopyResult> SyncAllAsync(HttpClient http, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.IsConfigured) return new PlatformCopyResult(0, 0, 0, 0);

        var listed = new List<PlatformCustomerDto>();
        for (var page = 1; ; page++)
        {
            var batch = await GetAsync<PlatformList<PlatformCustomerDto>>(http, o, $"/customers?page={page}&pageSize={PageSize}", ct)
                ?? throw new InvalidOperationException("Risposta vuota dall'elenco clienti della Piattaforma.");
            listed.AddRange(batch.Items);
            if (batch.Items.Count < PageSize) break;
        }
        var advisors = (await GetAsync<PlatformList<PlatformAdvisorDto>>(http, o, "/advisors", ct))?.Items
            ?? throw new InvalidOperationException("Risposta vuota dall'elenco commercialisti della Piattaforma.");

        var existing = await db.Set<PlatformCustomer>().ToDictionaryAsync(c => c.CustomerId, ct);
        var listedIds = listed.Select(c => c.CustomerId).ToHashSet();
        if (existing.Count >= 20 && listedIds.Count < existing.Count / 2)
            throw new InvalidOperationException($"La Piattaforma ha elencato {listedIds.Count} clienti contro i {existing.Count} della copia: aggiornamento annullato.");

        var now = clock.GetUtcNow();
        await db.Set<PlatformCustomerAdvisor>().LoadAsync(ct); // tracked: the assignments are then looked up in memory
        await ReplaceAdvisorsAsync(advisors, ct);
        var details = 0;
        foreach (var dto in listed)
        {
            existing.TryGetValue(dto.CustomerId, out var current);
            var needsDetail = current is null || current.Fingerprint != dto.Fingerprint || string.IsNullOrEmpty(dto.Fingerprint);
            if (needsDetail)
            {
                var detail = await GetAsync<PlatformCustomerDetailDto>(http, o, $"/customers/{dto.CustomerId}", ct, allowNotFound: true);
                if (detail is null) continue; // gone between the listing and the detail: the next run removes it
                await ApplyAsync(detail, current, now, ct);
                details++;
            }
            else
            {
                Copy(dto, current!, now, keepFingerprint: true);
                await SetAdvisorAsync(dto, preloaded: true, ct);
            }
        }

        var removed = existing.Keys.Where(id => !listedIds.Contains(id)).ToList();
        foreach (var id in removed) await RemoveAsync(id, ct);
        await SetSyncedAtAsync(now, ct);
        await db.SaveChangesAsync(ct);
        return new PlatformCopyResult(listed.Count, details, removed.Count, advisors.Count);
    }

    /// <summary>Re-reads one customer; removes it from the copy when the Platform no longer has it. False when the API is not configured.</summary>
    public async Task<bool> RefreshCustomerAsync(HttpClient http, int customerId, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.IsConfigured) return false;
        var detail = await GetAsync<PlatformCustomerDetailDto>(http, o, $"/customers/{customerId}", ct, allowNotFound: true);
        if (detail is null) await RemoveAsync(customerId, ct);
        else await ApplyAsync(detail, await db.Set<PlatformCustomer>().SingleOrDefaultAsync(c => c.CustomerId == customerId, ct), clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<DateTimeOffset?> GetSyncedAtAsync(CancellationToken ct)
    {
        var value = await db.Set<AppSetting>().Where(s => s.Key == SyncedAtKey).Select(s => s.Value).SingleOrDefaultAsync(ct);
        return DateTimeOffset.TryParse(value, out var at) ? at : null;
    }

    private async Task ApplyAsync(PlatformCustomerDetailDto d, PlatformCustomer? current, DateTimeOffset now, CancellationToken ct)
    {
        if (current is null)
        {
            current = new PlatformCustomer { CustomerId = d.CustomerId };
            db.Add(current);
        }
        Copy(d, current, now, keepFingerprint: false);
        await SetAdvisorAsync(d, preloaded: false, ct);

        var profile = await db.Set<PlatformTaxProfile>().SingleOrDefaultAsync(p => p.CustomerId == d.CustomerId, ct);
        if (d.TaxProfile is null)
        {
            if (profile is not null) db.Remove(profile);
        }
        else
        {
            if (profile is null) db.Add(profile = new PlatformTaxProfile { CustomerId = d.CustomerId });
            profile.TaxRegimeCode = d.TaxProfile.TaxRegimeCode;
            profile.AccountingRegime = d.TaxProfile.AccountingRegime;
            profile.LegalForm = d.TaxProfile.LegalForm;
            profile.ActivityStartDate = d.TaxProfile.ActivityStartDate;
            profile.PensionFund = d.TaxProfile.PensionFund;
            profile.VatRegime = d.TaxProfile.VatRegime;
            profile.PrimaryAtecoCode = d.TaxProfile.PrimaryAtecoCode;
            profile.PrimaryAtecoDescription = d.TaxProfile.PrimaryAtecoDescription;
        }

        db.RemoveRange(await db.Set<PlatformDelegation>().Where(x => x.CustomerId == d.CustomerId).ToListAsync(ct));
        foreach (var x in (d.Delegations ?? []).DistinctBy(x => x.DelegationId))
        {
            db.Add(new PlatformDelegation
            {
                CustomerId = d.CustomerId, DelegationId = x.DelegationId, DelegationType = x.DelegationType, Status = x.Status,
                StatusDescription = x.StatusDescription, StartDate = x.StartDate, EndDate = x.EndDate, IsActive = x.IsActive,
            });
        }
    }

    private static void Copy(PlatformCustomerDto d, PlatformCustomer c, DateTimeOffset now, bool keepFingerprint)
    {
        c.WordPressId = d.WordPressId;
        c.FirstName = d.FirstName ?? "";
        c.LastName = d.LastName ?? "";
        c.BusinessName = d.BusinessName;
        c.Email = d.Email ?? "";
        c.Phone = d.Phone;
        c.VatNumber = d.VatNumber;
        c.TaxCode = d.TaxCode;
        c.IsDisabled = d.IsDisabled;
        c.AcquiredAt = d.AcquiredAt;
        c.LastLoginAt = d.LastLoginAt;
        if (!keepFingerprint) c.Fingerprint = d.Fingerprint;
        c.CopiedAt = now;
    }

    private async Task SetAdvisorAsync(PlatformCustomerDto d, bool preloaded, CancellationToken ct)
    {
        var set = db.Set<PlatformCustomerAdvisor>();
        var assignment = set.Local.FirstOrDefault(a => a.CustomerId == d.CustomerId)
            ?? (preloaded ? null : await set.SingleOrDefaultAsync(a => a.CustomerId == d.CustomerId, ct));
        if (d.AdvisorId is not { } advisorId)
        {
            if (assignment is not null) db.Remove(assignment);
            return;
        }
        if (assignment is null) db.Add(assignment = new PlatformCustomerAdvisor { CustomerId = d.CustomerId });
        assignment.AdvisorId = advisorId;
        assignment.AssignedAt = d.AdvisorAssignedAt ?? assignment.AssignedAt;
    }

    private async Task ReplaceAdvisorsAsync(IReadOnlyList<PlatformAdvisorDto> advisors, CancellationToken ct)
    {
        var current = await db.Set<PlatformAdvisor>().ToDictionaryAsync(a => a.AdvisorId, ct);
        foreach (var a in advisors.DistinctBy(a => a.AdvisorId))
        {
            if (!current.Remove(a.AdvisorId, out var row)) db.Add(row = new PlatformAdvisor { AdvisorId = a.AdvisorId });
            row.FirstName = a.FirstName ?? "";
            row.LastName = a.LastName ?? "";
            row.Email = a.Email ?? "";
            row.IsMainAdvisor = a.IsMainAdvisor;
        }
        db.RemoveRange(current.Values);
    }

    private async Task RemoveAsync(int customerId, CancellationToken ct)
    {
        db.RemoveRange(await db.Set<PlatformDelegation>().Where(x => x.CustomerId == customerId).ToListAsync(ct));
        db.RemoveRange(await db.Set<PlatformTaxProfile>().Where(x => x.CustomerId == customerId).ToListAsync(ct));
        db.RemoveRange(await db.Set<PlatformCustomerAdvisor>().Where(x => x.CustomerId == customerId).ToListAsync(ct));
        db.RemoveRange(await db.Set<PlatformCustomer>().Where(x => x.CustomerId == customerId).ToListAsync(ct));
    }

    private async Task SetSyncedAtAsync(DateTimeOffset now, CancellationToken ct)
    {
        var setting = await db.Set<AppSetting>().SingleOrDefaultAsync(s => s.Key == SyncedAtKey, ct);
        if (setting is null) db.Add(AppSetting.Create(SyncedAtKey, now.ToString("O"), null, now));
        else setting.Set(now.ToString("O"), null, now);
    }

    private async Task<T?> GetAsync<T>(HttpClient http, PlatformApiOptions o, string path, CancellationToken ct, bool allowNotFound = false) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{o.BaseUrl!.TrimEnd('/')}{PlatformSyncDispatcher.ApiPrefix}{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);
        using var response = await http.SendAsync(request, ct);
        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            logger.LogError("Platform read API refused the BusinessHub key (401): check PlatformApi:ApiKey");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(Json, ct);
    }
}

/// <summary>
/// Customer card: re-reads the customer from the Platform before showing it, at most once a minute per customer and within 5 seconds;
/// any failure leaves the copy as it is (API_SPECIFICATION §2bis).
/// </summary>
public sealed class PlatformCopyRefresher(IServiceScopeFactory scopes, IOptions<PlatformApiOptions> options, TimeProvider clock,
    ILogger<PlatformCopyRefresher> logger) : IDisposable
{
    private static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<int, DateTimeOffset> _lastRefresh = new();
    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(5) };

    public async Task TryRefreshAsync(int customerId, CancellationToken ct)
    {
        if (!options.Value.IsConfigured) return;
        using var scope = scopes.CreateScope();
        if (scope.ServiceProvider.GetService<PlatformSource>() is { UsesViews: true }) return;   // views are always current
        var now = clock.GetUtcNow();
        if (_lastRefresh.TryGetValue(customerId, out var last) && now - last < MinInterval) return;
        _lastRefresh[customerId] = now;
        try
        {
            if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
            await scope.ServiceProvider.GetRequiredService<PlatformCopySync>().RefreshCustomerAsync(_http, customerId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Customer {CustomerId} not refreshed from the Platform; showing the copy", customerId);
        }
    }

    public void Dispose() => _http.Dispose();
}

internal sealed record PlatformList<T>(IReadOnlyList<T> Items);

internal record PlatformCustomerDto(
    int CustomerId, int WordPressId, string? FirstName, string? LastName, string? BusinessName, string? Email, string? Phone,
    string? VatNumber, string? TaxCode, bool IsDisabled, DateTime? AcquiredAt, DateTime? LastLoginAt, int? AdvisorId,
    DateTime? AdvisorAssignedAt, string? Fingerprint);

internal sealed record PlatformCustomerDetailDto(
    int CustomerId, int WordPressId, string? FirstName, string? LastName, string? BusinessName, string? Email, string? Phone,
    string? VatNumber, string? TaxCode, bool IsDisabled, DateTime? AcquiredAt, DateTime? LastLoginAt, int? AdvisorId,
    DateTime? AdvisorAssignedAt, string? Fingerprint, PlatformTaxProfileDto? TaxProfile, IReadOnlyList<PlatformDelegationDto>? Delegations)
    : PlatformCustomerDto(CustomerId, WordPressId, FirstName, LastName, BusinessName, Email, Phone, VatNumber, TaxCode, IsDisabled,
        AcquiredAt, LastLoginAt, AdvisorId, AdvisorAssignedAt, Fingerprint);

internal sealed record PlatformTaxProfileDto(
    string? TaxRegimeCode, string? AccountingRegime, string? LegalForm, DateTime? ActivityStartDate, string? PensionFund, string? VatRegime,
    string? PrimaryAtecoCode, string? PrimaryAtecoDescription);

internal sealed record PlatformDelegationDto(
    int DelegationId, string? DelegationType, string? Status, string? StatusDescription, DateTime StartDate, DateTime EndDate, bool IsActive);

internal sealed record PlatformAdvisorDto(int AdvisorId, string? FirstName, string? LastName, string? Email, bool IsMainAdvisor);
