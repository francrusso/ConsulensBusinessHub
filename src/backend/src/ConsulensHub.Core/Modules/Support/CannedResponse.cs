using System.Text.RegularExpressions;
using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>
/// A canned response (REQ-SUP-009, D-102): every operator creates and edits them, every change is audited.
/// The body may contain the variables of <see cref="Variables"/>; any other {word} is refused when saving.
/// </summary>
public sealed partial class CannedResponse : IVersioned
{
    public const int MaxTitleLength = 100;
    public const int MaxBodyLength = 5000;

    /// <summary>Variables of D-102: name and surname of the customer, subscription (plan and renewal), commercialista.</summary>
    public static readonly IReadOnlyList<string> Variables = ["nome", "cognome", "abbonamento", "rinnovo", "commercialista"];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Title { get; private set; } = "";
    public string Body { get; private set; } = "";
    public Guid CreatedByStaffUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid UpdatedByStaffUserId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public bool IsActive { get; private set; } = true;
    public int Version { get; private set; } = 1;

    private CannedResponse() { }

    internal static CannedResponse Create(Guid staffId, string title, string body, DateTimeOffset now)
    {
        var response = new CannedResponse { CreatedByStaffUserId = staffId, CreatedAt = now };
        response.Apply(staffId, title, body, now);
        return response;
    }

    internal void Update(Guid staffId, string? title, string? body, DateTimeOffset now)
    {
        if (!IsActive) throw HubException.Conflict("La risposta predefinita è stata eliminata.");
        Apply(staffId, title ?? Title, body ?? Body, now);
        Version++;
    }

    internal void Delete(Guid staffId, DateTimeOffset now)
    {
        if (!IsActive) return;
        IsActive = false;
        UpdatedByStaffUserId = staffId;
        UpdatedAt = now;
        Version++;
    }

    private void Apply(Guid staffId, string title, string body, DateTimeOffset now)
    {
        var t = (title ?? "").Trim();
        var b = (body ?? "").Trim();
        if (t.Length is 0 or > MaxTitleLength) throw HubException.Validation($"Il titolo deve avere da 1 a {MaxTitleLength} caratteri.");
        if (b.Length is 0 or > MaxBodyLength) throw HubException.Validation($"Il testo deve avere da 1 a {MaxBodyLength} caratteri.");
        var unknown = Placeholders(b).Where(v => !Variables.Contains(v)).Distinct().ToList();
        if (unknown.Count > 0)
            throw HubException.Validation($"Variabili non riconosciute: {string.Join(", ", unknown.Select(v => $"{{{v}}}"))}. " +
                                          $"Si possono usare {string.Join(", ", Variables.Select(v => $"{{{v}}}"))}.");
        Title = t;
        Body = b;
        UpdatedByStaffUserId = staffId;
        UpdatedAt = now;
    }

    public object AuditView() => new { Title, Body, IsActive };

    /// <summary>Names written as {name} in a text, lower case.</summary>
    public static IEnumerable<string> Placeholders(string text) =>
        PlaceholderPattern().Matches(text).Select(m => m.Groups[1].Value.ToLowerInvariant());

    /// <summary>
    /// Replaces the variables that have a value; those without stay as {name} in the text so the operator sees them
    /// and the caller warns before sending (D-102).
    /// </summary>
    public static (string Text, IReadOnlyList<string> Missing) Render(string body, IReadOnlyDictionary<string, string?> values)
    {
        var missing = new List<string>();
        var text = PlaceholderPattern().Replace(body, m =>
        {
            var name = m.Groups[1].Value.ToLowerInvariant();
            if (values.GetValueOrDefault(name) is { Length: > 0 } value) return value;
            if (!missing.Contains(name)) missing.Add(name);
            return m.Value;
        });
        return (text, missing);
    }

    [GeneratedRegex(@"\{([A-Za-zÀ-ÿ_]+)\}")]
    private static partial Regex PlaceholderPattern();
}

internal sealed class CannedResponseConfiguration : IEntityTypeConfiguration<CannedResponse>
{
    public void Configure(EntityTypeBuilder<CannedResponse> builder)
    {
        builder.ToTable("CannedResponses");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Title).HasMaxLength(CannedResponse.MaxTitleLength).IsRequired();
        builder.Property(x => x.Body).HasMaxLength(CannedResponse.MaxBodyLength).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.IsActive, x.Title });
        builder.HasOne<Organization.StaffUser>().WithMany().HasForeignKey(x => x.CreatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Organization.StaffUser>().WithMany().HasForeignKey(x => x.UpdatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
