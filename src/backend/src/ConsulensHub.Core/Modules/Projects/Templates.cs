using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Projects;

public sealed record TemplateSubtask(string Title, int? DueInDays = null, Guid? AssigneeStaffUserId = null);

/// <summary>What a task template creates (REQ-PRJ-107). Due dates are relative: "N days after the day it is created".</summary>
public sealed record TaskTemplateContent(string Title, string? Description = null, IReadOnlyList<string>? Checklist = null,
    IReadOnlyList<TemplateSubtask>? Subtasks = null, TaskPriority Priority = TaskPriority.None, Guid? AssigneeStaffUserId = null,
    Guid? AssigneeMicroTeamId = null, IReadOnlyList<Guid>? Participants = null, int? DueInDays = null,
    IReadOnlyDictionary<Guid, JsonElement>? Fields = null);

public sealed record TemplateStatus(string Name, string? Color, WorkTaskStatus Category);

public sealed record TemplateField(string Name, CustomFieldType Type, IReadOnlyList<FieldOption>? Options = null);

/// <summary>A task of a project template: its status by position in the template's statuses, due date from the project's start.</summary>
public sealed record TemplateTask(string Title, string? Description = null, IReadOnlyList<string>? Checklist = null,
    IReadOnlyList<TemplateSubtask>? Subtasks = null, TaskPriority Priority = TaskPriority.None, int? DueInDays = null, int StatusIndex = 0);

/// <summary>What a project template creates (REQ-PRJ-107): statuses, project fields and tasks.</summary>
public sealed record ProjectTemplateContent(IReadOnlyList<TemplateStatus> Statuses, IReadOnlyList<TemplateField>? Fields = null,
    IReadOnlyList<TemplateTask>? Tasks = null);

public enum TemplateKind { Task, Project }

/// <summary>
/// A task or project template (B.18). The content is JSON validated with the same limits as tasks (SECURITY §15.4); creating from a template
/// makes one thing at a time (mass creation stays excluded, D-049). A template of no space is valid everywhere and is managed with projects.manage.
/// </summary>
public sealed class WorkTemplate : IVersioned
{
    public const int MaxNameLength = 150;
    public const int MaxContentLength = 200_000;
    public const int MaxTasks = 200;
    public const int MaxSubtasks = 50;
    public const int MaxDueInDays = 3650;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public TemplateKind Kind { get; private set; }
    public Guid? SpaceId { get; private set; }
    public string Name { get; private set; } = "";
    public string Content { get; private set; } = "{}";
    public Guid CreatedByStaffUserId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public bool IsArchived { get; private set; }
    public int Version { get; private set; } = 1;

    private WorkTemplate() { }

    internal static WorkTemplate Create(TemplateKind kind, Guid? spaceId, string name, string content, Guid by, DateTimeOffset now)
    {
        var t = new WorkTemplate { Kind = kind, SpaceId = spaceId, CreatedByStaffUserId = by };
        t.Set(name, content, now);
        t.Version = 1;
        return t;
    }

    public object AuditView() => new { Kind, SpaceId, Name, IsArchived };

    internal void Set(string name, string content, DateTimeOffset now)
    {
        Name = Project.Text(name, MaxNameLength, "Il nome del modello");
        if (content.Length > MaxContentLength) throw HubException.Validation("Il modello è troppo grande.");
        Content = content;
        UpdatedAt = now;
        Version++;
    }

    internal void Archive(bool archived)
    {
        IsArchived = archived;
        Version++;
    }

    public TaskTemplateContent TaskContent() => JsonSerializer.Deserialize<TaskTemplateContent>(Content, Json)!;

    public ProjectTemplateContent ProjectContent() => JsonSerializer.Deserialize<ProjectTemplateContent>(Content, Json)!;

    /// <summary>Checks a task template and returns its stored form.</summary>
    internal static string Validate(TaskTemplateContent c)
    {
        Project.Text(c.Title, WorkTask.MaxTitleLength, "Il titolo dell'attività");
        if (c.Description?.Length > WorkTask.MaxDescriptionLength) throw HubException.Validation("La descrizione è troppo lunga.");
        Checklist(c.Checklist);
        Subtasks(c.Subtasks);
        Due(c.DueInDays);
        if (c.Participants?.Count > 50) throw HubException.Validation("Al massimo 50 partecipanti.");
        if (c.Fields?.Count > 100) throw HubException.Validation("Troppi campi.");
        return JsonSerializer.Serialize(c, Json);
    }

    internal static string Validate(ProjectTemplateContent c)
    {
        if (c.Statuses is null || c.Statuses.Count is 0 or > ProjectService.MaxStatuses) throw HubException.Validation($"Da 1 a {ProjectService.MaxStatuses} stati.");
        if (!c.Statuses.Any(s => s.Category == WorkTaskStatus.Todo) || !c.Statuses.Any(s => s.Category == WorkTaskStatus.Done))
            throw HubException.Validation("Serve almeno uno stato «da fare» e uno «fatto».");
        foreach (var s in c.Statuses) Project.Text(s.Name, ProjectStatus.MaxNameLength, "Il nome dello stato");
        if (c.Fields?.Count > 50) throw HubException.Validation("Al massimo 50 campi.");
        foreach (var f in c.Fields ?? []) Project.Text(f.Name, CustomField.MaxNameLength, "Il nome del campo");
        if (c.Tasks?.Count > MaxTasks) throw HubException.Validation($"Al massimo {MaxTasks} attività.");
        foreach (var t in c.Tasks ?? [])
        {
            Project.Text(t.Title, WorkTask.MaxTitleLength, "Il titolo dell'attività");
            if (t.Description?.Length > WorkTask.MaxDescriptionLength) throw HubException.Validation("La descrizione è troppo lunga.");
            if (t.StatusIndex < 0 || t.StatusIndex >= c.Statuses.Count) throw HubException.Validation("Lo stato di un'attività del modello non esiste.");
            Checklist(t.Checklist);
            Subtasks(t.Subtasks);
            Due(t.DueInDays);
        }
        return JsonSerializer.Serialize(c, Json);
    }

    private static void Checklist(IReadOnlyList<string>? items)
    {
        if (items?.Count > WorkTask.MaxChecklistItems) throw HubException.Validation($"Al massimo {WorkTask.MaxChecklistItems} voci nella checklist.");
        foreach (var i in items ?? []) Project.Text(i, WorkTaskChecklistItem.MaxTextLength, "La voce della checklist");
    }

    private static void Subtasks(IReadOnlyList<TemplateSubtask>? items)
    {
        if (items?.Count > MaxSubtasks) throw HubException.Validation($"Al massimo {MaxSubtasks} sotto-attività.");
        foreach (var s in items ?? [])
        {
            Project.Text(s.Title, WorkTask.MaxTitleLength, "Il titolo della sotto-attività");
            Due(s.DueInDays);
        }
    }

    private static void Due(int? days)
    {
        if (days is < 0 or > MaxDueInDays) throw HubException.Validation($"La scadenza relativa va da 0 a {MaxDueInDays} giorni.");
    }
}

internal sealed class WorkTemplateModel : IEntityTypeConfiguration<WorkTemplate>
{
    public void Configure(EntityTypeBuilder<WorkTemplate> builder)
    {
        builder.ToTable("WorkTemplates");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Name).HasMaxLength(WorkTemplate.MaxNameLength).IsRequired();
        builder.Property(x => x.Content).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.Kind, x.SpaceId, x.IsArchived });
        builder.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CreatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
