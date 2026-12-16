using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Projects;

public enum CustomFieldType { Text, LongText, Number, Currency, Date, Checkbox, Dropdown, MultiSelect, Person, Email, Phone, Url }

/// <summary>A choice of a dropdown or multi-select field: the id stays when the label changes.</summary>
public sealed record FieldOption(string Id, string Label, string? Color);

/// <summary>
/// A custom field (B.18, REQ-PRJ-105): of a space (valid in all its projects) or of one project. The type never changes once created, so the
/// stored values always mean the same thing.
/// </summary>
public sealed class CustomField : IVersioned
{
    public const int MaxNameLength = 100;
    public const int MaxOptions = 100;
    public const int MaxOptionLength = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid? SpaceId { get; private set; }
    public long? ProjectId { get; private set; }
    public string Name { get; private set; } = "";
    public CustomFieldType Type { get; private set; }
    public string? Options { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsArchived { get; private set; }
    public string? ClickUpId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public int Version { get; private set; } = 1;

    private CustomField() { }

    internal static CustomField Create(Guid? spaceId, long? projectId, string name, CustomFieldType type, IReadOnlyList<FieldOption>? options, int order,
        DateTimeOffset now)
    {
        if ((spaceId is null) == (projectId is null)) throw HubException.Validation("Un campo appartiene a uno spazio oppure a un progetto.");
        var f = new CustomField { SpaceId = spaceId, ProjectId = projectId, Type = type, SortOrder = order, CreatedAt = now };
        f.Name = Project.Text(name, MaxNameLength, "Il nome del campo");
        f.SetOptionsCore(options);
        return f;
    }

    public bool HasOptions => Type is CustomFieldType.Dropdown or CustomFieldType.MultiSelect;

    public IReadOnlyList<FieldOption> OptionList => Options is null ? [] : JsonSerializer.Deserialize<List<FieldOption>>(Options, Json) ?? [];

    public object AuditView() => new { SpaceId, ProjectId, Name, Type, Options = OptionList.Select(o => o.Label).ToList(), IsArchived };

    internal void Rename(string name)
    {
        Name = Project.Text(name, MaxNameLength, "Il nome del campo");
        Version++;
    }

    internal void SetOptions(IReadOnlyList<FieldOption>? options)
    {
        SetOptionsCore(options);
        Version++;
    }

    internal void Order(int order)
    {
        SortOrder = order;
        Version++;
    }

    internal void Archive(bool archived)
    {
        IsArchived = archived;
        Version++;
    }

    internal void MarkImported(string clickUpId) => ClickUpId = clickUpId;

    private void SetOptionsCore(IReadOnlyList<FieldOption>? options)
    {
        if (!HasOptions)
        {
            if (options is { Count: > 0 }) throw HubException.Validation("Le opzioni si indicano solo per i menu a tendina e le scelte multiple.");
            Options = null;
            return;
        }
        var list = (options ?? []).Select(o => new FieldOption(
            string.IsNullOrWhiteSpace(o.Id) ? Guid.CreateVersion7().ToString("N") : o.Id.Trim(),
            Project.Text(o.Label, MaxOptionLength, "Il nome dell'opzione"), Project.ColorOf(o.Color))).ToList();
        if (list.Count == 0) throw HubException.Validation("Indica almeno un'opzione.");
        if (list.Count > MaxOptions) throw HubException.Validation($"Al massimo {MaxOptions} opzioni.");
        if (list.Select(o => o.Id).Distinct().Count() != list.Count || list.Any(o => o.Id.Length > 64)) throw HubException.Validation("Opzioni non valide.");
        if (list.Select(o => o.Label.ToLowerInvariant()).Distinct().Count() != list.Count) throw HubException.Validation("Due opzioni hanno lo stesso nome.");
        Options = JsonSerializer.Serialize(list, Json);
    }
}

/// <summary>The value of a custom field on a task (B.18), stored in a normal form per type so that the table can filter and sort it.</summary>
public sealed class WorkTaskFieldValue
{
    public const int MaxValueLength = 4000;

    public long TaskId { get; private set; }
    public Guid FieldId { get; private set; }
    public string Value { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedByStaffUserId { get; private set; }

    private WorkTaskFieldValue() { }

    internal static WorkTaskFieldValue Create(long taskId, Guid fieldId, string value, Guid? by, DateTimeOffset now) =>
        new() { TaskId = taskId, FieldId = fieldId, Value = value, UpdatedByStaffUserId = by, UpdatedAt = now };

    internal void Set(string value, Guid? by, DateTimeOffset now)
    {
        Value = value;
        UpdatedByStaffUserId = by;
        UpdatedAt = now;
    }
}

/// <summary>Columns, filters, sort and grouping of the table view of a project, per person (REQ-PRJ-106).</summary>
public sealed class TableViewPreference
{
    public const int MaxSettingsLength = 8000;

    public Guid StaffUserId { get; private set; }
    public long ProjectId { get; private set; }
    public string Settings { get; private set; } = "{}";
    public DateTimeOffset UpdatedAt { get; private set; }

    private TableViewPreference() { }

    internal static TableViewPreference Create(Guid staffId, long projectId) => new() { StaffUserId = staffId, ProjectId = projectId };

    internal void Set(string settings, DateTimeOffset now)
    {
        Settings = settings;
        UpdatedAt = now;
    }
}

/// <summary>
/// Turns what a person typed into the stored form of a field (REQ-PRJ-105, SECURITY §15.3): validated on the server whatever the page sent.
/// Null means "no value" (the row is removed). People are checked by the caller, who knows the staff.
/// </summary>
public static class FieldValues
{
    public const int MaxTextLength = 500;
    public const int MaxLongTextLength = 4000;

    public static string? Normalize(CustomField field, JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())) return null;
        return field.Type switch
        {
            CustomFieldType.Text => Text(value, MaxTextLength),
            CustomFieldType.LongText => Text(value, MaxLongTextLength),
            CustomFieldType.Number => Number(value, 6),
            CustomFieldType.Currency => Number(value, 2),
            CustomFieldType.Date => Date(value),
            CustomFieldType.Checkbox => Bool(value) ? "true" : null,
            CustomFieldType.Dropdown => Option(field, Text(value, 64)),
            CustomFieldType.MultiSelect => Options(field, value),
            CustomFieldType.Person => Guid.TryParse(Text(value, 64), out var id) ? id.ToString() : throw Invalid(field),
            CustomFieldType.Email => Email(value),
            CustomFieldType.Phone => Phone(value),
            CustomFieldType.Url => Url(value),
            _ => throw Invalid(field),
        };
    }

    /// <summary>The stored form back as JSON for the pages: numbers as numbers, multi-select as a list, the rest as text.</summary>
    public static object? Display(CustomFieldType type, string? stored) => stored is null ? null : type switch
    {
        CustomFieldType.Number or CustomFieldType.Currency => decimal.Parse(stored, CultureInfo.InvariantCulture),
        CustomFieldType.Checkbox => stored == "true",
        CustomFieldType.MultiSelect => JsonSerializer.Deserialize<List<string>>(stored) ?? [],
        _ => stored,
    };

    private static HubException Invalid(CustomField f) => HubException.Validation($"Valore non valido per il campo «{f.Name}».");

    private static string Text(JsonElement v, int max)
    {
        var t = (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString())?.Trim() ?? "";
        if (t.Length > max) throw HubException.Validation($"Il valore supera i {max} caratteri.");
        return t;
    }

    private static string Number(JsonElement v, int decimals)
    {
        decimal n;
        if (v.ValueKind == JsonValueKind.Number) n = v.GetDecimal();
        else if (!decimal.TryParse(Text(v, 40).Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out n))
            throw HubException.Validation("Il valore deve essere un numero.");
        if (Math.Abs(n) >= 1_000_000_000_000m) throw HubException.Validation("Il numero è troppo grande.");
        return Math.Round(n, decimals, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
    }

    private static string Date(JsonElement v)
    {
        var t = Text(v, 40);
        if (DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)) return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        throw HubException.Validation("La data va indicata come AAAA-MM-GG.");
    }

    private static bool Bool(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => v.GetString()?.Trim().ToLowerInvariant() is "true" or "1" or "sì" or "si",
        JsonValueKind.Number => v.GetDecimal() != 0,
        _ => false,
    };

    private static string Option(CustomField f, string id) =>
        f.OptionList.Any(o => o.Id == id) ? id : throw HubException.Validation($"L'opzione scelta non esiste più nel campo «{f.Name}».");

    private static string? Options(CustomField f, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array) throw Invalid(f);
        var ids = v.EnumerateArray().Select(x => Option(f, Text(x, 64))).Distinct().Order(StringComparer.Ordinal).ToList();
        return ids.Count == 0 ? null : JsonSerializer.Serialize(ids);
    }

    private static string Email(JsonElement v)
    {
        var t = Text(v, 254);
        if (!MailAddress.TryCreate(t, out var a) || a.Address != t || !t.Contains('.', StringComparison.Ordinal)) throw HubException.Validation("Indirizzo email non valido.");
        return t.ToLowerInvariant();
    }

    private static string Phone(JsonElement v)
    {
        var t = Text(v, 30);
        if (t.Count(char.IsDigit) < 5 || t.Any(c => !char.IsDigit(c) && " +()-./".IndexOf(c) < 0)) throw HubException.Validation("Numero di telefono non valido.");
        return t;
    }

    private static string Url(JsonElement v)
    {
        var t = Text(v, 2000);
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
            throw HubException.Validation("Il link deve iniziare con http:// o https://.");
        return u.ToString();
    }
}

internal sealed class CustomFieldModel : IEntityTypeConfiguration<CustomField>, IEntityTypeConfiguration<WorkTaskFieldValue>,
    IEntityTypeConfiguration<TableViewPreference>
{
    public void Configure(EntityTypeBuilder<CustomField> builder)
    {
        builder.ToTable("CustomFields", t => t.HasCheckConstraint("CK_CustomFields_Owner", "([SpaceId] IS NULL AND [ProjectId] IS NOT NULL) OR ([SpaceId] IS NOT NULL AND [ProjectId] IS NULL)"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(CustomField.MaxNameLength).IsRequired();
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ClickUpId).HasMaxLength(64);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.Ignore(x => x.OptionList);
        builder.Ignore(x => x.HasOptions);
        builder.HasIndex(x => new { x.SpaceId, x.SortOrder });
        builder.HasIndex(x => new { x.ProjectId, x.SortOrder });
        builder.HasIndex(x => x.ClickUpId).IsUnique().HasFilter("[ClickUpId] IS NOT NULL");
        builder.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<WorkTaskFieldValue> builder)
    {
        builder.ToTable("WorkTaskFieldValues");
        builder.HasKey(x => new { x.TaskId, x.FieldId });
        builder.Property(x => x.Value).HasMaxLength(WorkTaskFieldValue.MaxValueLength).IsRequired();
        builder.HasIndex(x => x.FieldId);
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomField>().WithMany().HasForeignKey(x => x.FieldId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.UpdatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<TableViewPreference> builder)
    {
        builder.ToTable("TableViewPreferences");
        builder.HasKey(x => new { x.StaffUserId, x.ProjectId });
        builder.Property(x => x.Settings).HasMaxLength(TableViewPreference.MaxSettingsLength).IsRequired();
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }
}
