using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Tasks;

public enum WorkTaskStatus { Todo, InProgress, Done }

/// <summary>Priority of a task (REQ-PRJ-104).</summary>
public enum TaskPriority { None, Low, Normal, High, Urgent }

/// <summary>
/// An operational task (DATABASE_SCHEMA B.11, REQ-ATT-001…007): with a structured customer (D-047), linked to a case or a ticket when it comes
/// from one, assigned to a person or a micro team. "Task" is taken by .NET, hence WorkTask. Deletion is logical.
/// </summary>
public sealed class WorkTask : IVersioned
{
    public const int MaxTitleLength = 300;
    public const int MaxDescriptionLength = 10_000;
    public const int MaxChecklistItems = 50;
    private readonly List<WorkTaskChecklistItem> _checklist = [];

    public long Id { get; private set; }
    public string Title { get; private set; } = "";
    public string? Description { get; private set; }
    public WorkTaskStatus Status { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public TimeOnly? DueTime { get; private set; }
    /// <summary>Start of the task for the Gantt (REQ-PRJ-201): never after the due date.</summary>
    public DateOnly? StartDate { get; private set; }
    /// <summary>Estimate in minutes (REQ-PRJ-207).</summary>
    public int? EstimateMinutes { get; private set; }
    public Guid? AssigneeStaffUserId { get; private set; }
    public Guid? AssigneeMicroTeamId { get; private set; }
    public int? CustomerId { get; private set; }
    public long? CaseId { get; private set; }
    public long? ConversationId { get; private set; }
    /// <summary>Sale the task belongs to (B.13): its contact is not a customer yet, so no CustomerId comes with it.</summary>
    public long? OpportunityId { get; private set; }
    /// <summary>Project of the task (B.15): at most one; its status is one of the project's own, and gives Status through its category.</summary>
    public long? ProjectId { get; private set; }
    public Guid? ProjectStatusId { get; private set; }
    /// <summary>Parent of a subtask (REQ-PRJ-102): one level only, in the same project as the parent.</summary>
    public long? ParentTaskId { get; private set; }
    /// <summary>The task this one was copied from by a recurrence (B.20).</summary>
    public long? RecurrenceSourceTaskId { get; private set; }
    public TaskPriority Priority { get; private set; }
    /// <summary>Task of ClickUp it was imported from (REQ-PRJ-109): a new import run skips it.</summary>
    public string? ClickUpId { get; private set; }
    public Guid CreatedByStaffUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public Guid? CompletedByStaffUserId { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    /// <summary>Last change in the system it comes from: an unchanged item is not written again (B.21).</summary>
    public DateTimeOffset? SourceUpdatedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceUpdated(DateTimeOffset at) => SourceUpdatedAt = at;
    public IReadOnlyCollection<WorkTaskChecklistItem> Checklist => _checklist;

    private WorkTask() { }

    internal static WorkTask Create(string title, string? description, DateOnly? dueDate, TimeOnly? dueTime, Guid? assigneeStaffId, Guid? assigneeTeamId,
        int? customerId, long? caseId, long? conversationId, Guid createdBy, DateTimeOffset now, long? opportunityId = null, bool allowUnassigned = false)
    {
        var task = new WorkTask { CustomerId = customerId, CaseId = caseId, ConversationId = conversationId, OpportunityId = opportunityId, CreatedByStaffUserId = createdBy, CreatedAt = now };
        task.SetFields(title, description, dueDate, dueTime);
        task.SetAssignee(assigneeStaffId, assigneeTeamId, allowUnassigned);
        task.Version = 1;
        return task;
    }

    public object AuditView() => new
    {
        Title, Description, Status, StartDate, DueDate, DueTime, EstimateMinutes, AssigneeStaffUserId, AssigneeMicroTeamId, CustomerId, CaseId, ConversationId, OpportunityId, ProjectId,
        ProjectStatusId, ParentTaskId, Priority, DeletedAt,
    };

    internal void SetFields(string title, string? description, DateOnly? dueDate, TimeOnly? dueTime)
    {
        var t = (title ?? "").Trim();
        if (t.Length == 0) throw HubException.Validation("Il titolo dell'attività è obbligatorio.");
        if (t.Length > MaxTitleLength) throw HubException.Validation($"Il titolo supera i {MaxTitleLength} caratteri.");
        var d = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (d?.Length > MaxDescriptionLength) throw HubException.Validation($"La descrizione supera i {MaxDescriptionLength} caratteri.");
        if (dueTime is not null && dueDate is null) throw HubException.Validation("L'ora di scadenza richiede la data.");
        if (StartDate is { } start && dueDate is { } due && start > due) throw HubException.Validation("La scadenza non può essere prima della data di inizio.");
        Title = t;
        Description = d;
        DueDate = dueDate;
        DueTime = dueTime;
        Version++;
    }

    /// <summary>At least a person or a micro team (B.11); a project task may wait to be assigned (lists like "Da assegnare").</summary>
    internal void SetAssignee(Guid? staffId, Guid? microTeamId, bool allowUnassigned = false)
    {
        if (staffId is null && microTeamId is null && !allowUnassigned) throw HubException.Validation("Assegna l'attività a una persona o a un micro team.");
        AssigneeStaffUserId = staffId;
        AssigneeMicroTeamId = microTeamId;
        Version++;
    }

    internal void SetCustomer(int? customerId)
    {
        CustomerId = customerId;
        Version++;
    }

    internal void MarkRecurrenceOf(long sourceTaskId) => RecurrenceSourceTaskId = sourceTaskId;

    internal void SetStatus(WorkTaskStatus status, Guid me, DateTimeOffset now)
    {
        if (status == Status) return;
        Status = status;
        (CompletedAt, CompletedByStaffUserId) = status == WorkTaskStatus.Done ? (now, me) : ((DateTimeOffset?)null, (Guid?)null);
        Version++;
    }

    internal void Delete(DateTimeOffset now)
    {
        DeletedAt = now;
        Version++;
    }

    /// <summary>Into a project, at one of its statuses (or out of it with nulls); Status follows the status's category.</summary>
    internal void SetProject(long? projectId, Guid? statusId, WorkTaskStatus? category, Guid me, DateTimeOffset now)
    {
        if ((projectId is null) != (statusId is null)) throw HubException.Validation("Un'attività di progetto ha uno stato del progetto.");
        ProjectId = projectId;
        ProjectStatusId = statusId;
        if (category is { } c) SetStatus(c, me, now);
        Version++;
    }

    internal WorkTaskChecklistItem AddItem(string text)
    {
        if (_checklist.Count >= MaxChecklistItems) throw HubException.Validation($"Al massimo {MaxChecklistItems} voci nella checklist.");
        var item = WorkTaskChecklistItem.Create(Id, text, _checklist.Count == 0 ? 1 : _checklist.Max(i => i.SortOrder) + 1);
        _checklist.Add(item);
        Version++;
        return item;
    }

    internal void RemoveItem(WorkTaskChecklistItem item)
    {
        _checklist.Remove(item);
        Version++;
    }

    public const int MaxEstimateMinutes = 100_000;

    /// <summary>Start and due date together (REQ-PRJ-201): the start is never after the due date.</summary>
    internal void SetSchedule(DateOnly? start, DateOnly? due, TimeOnly? dueTime)
    {
        if (start is { } s && due is { } d && s > d) throw HubException.Validation("La data di inizio non può essere dopo la scadenza.");
        if (dueTime is not null && due is null) throw HubException.Validation("L'ora di scadenza richiede la data.");
        StartDate = start;
        DueDate = due;
        DueTime = dueTime;
        Version++;
    }

    internal void SetEstimate(int? minutes)
    {
        if (minutes is < 1 or > MaxEstimateMinutes) throw HubException.Validation("La stima va da 1 minuto a 100.000 minuti.");
        EstimateMinutes = minutes;
        Version++;
    }

    /// <summary>First and last day of the task in the Gantt: a task with one date is one day long; null without dates.</summary>
    public (DateOnly First, DateOnly Last)? Span => (StartDate, DueDate) switch
    {
        ({ } s, { } d) => (s, d),
        ({ } s, null) => (s, s),
        (null, { } d) => (d, d),
        _ => null,
    };

    /// <summary>Moves the dates forward by some days, keeping the length (REQ-PRJ-205).</summary>
    internal void Shift(int days)
    {
        if (days <= 0) return;
        StartDate = StartDate?.AddDays(days);
        DueDate = DueDate?.AddDays(days);
        Version++;
    }

    /// <summary>The start date read from ClickUp, only when the Hub has none (REQ-PRJ-109, B.19).</summary>
    internal void ImportStart(DateOnly start)
    {
        if (StartDate is not null || (DueDate is { } d && start > d)) return;
        StartDate = start;
    }

    internal void SetPriority(TaskPriority priority)
    {
        Priority = priority;
        Version++;
    }

    internal void SetParent(long? parentId)
    {
        ParentTaskId = parentId;
        Version++;
    }

    /// <summary>A task imported from ClickUp keeps its id there and its original dates (REQ-PRJ-109).</summary>
    internal void MarkImported(string clickUpId, DateTimeOffset createdAt, DateTimeOffset? completedAt)
    {
        ClickUpId = clickUpId;
        CreatedAt = createdAt;
        if (Status == WorkTaskStatus.Done) CompletedAt = completedAt ?? CompletedAt;
    }

    internal void Touch() => Version++;

    /// <summary>
    /// The task as it is now in ClickUp (D-159, REQ-SYN-004): text, project and status, priority, dates, responsible. Values the Hub would refuse
    /// are cut or left out rather than failing the alignment. A task that comes back in ClickUp leaves the trash. Returns whether it changed.
    /// </summary>
    internal bool FollowClickUp(string title, string? description, long projectId, Guid statusId, WorkTaskStatus category, TaskPriority priority,
        DateOnly? start, DateOnly? due, Guid? responsible, DateTimeOffset? completedAt)
    {
        var t = title.Trim() is { Length: > 0 } x ? (x.Length > MaxTitleLength ? x[..MaxTitleLength] : x) : "(senza titolo)";
        var d = string.IsNullOrWhiteSpace(description) ? null : description.Trim() is var y && y.Length > MaxDescriptionLength ? y[..MaxDescriptionLength] : description.Trim();
        if (start is { } s0 && due is { } d0 && s0 > d0) start = null;
        var done = category == WorkTaskStatus.Done;
        var completed = done ? completedAt ?? CompletedAt : null;
        var changed = Title != t || Description != d || ProjectId != projectId || ProjectStatusId != statusId || Status != category || Priority != priority
                      || StartDate != start || DueDate != due || AssigneeStaffUserId != responsible || CompletedAt != completed || DeletedAt is not null;
        if (!changed) return false;
        (Title, Description, ProjectId, ProjectStatusId, Status, Priority) = (t, d, projectId, statusId, category, priority);
        (StartDate, DueDate) = (start, due);
        if (due is null) DueTime = null;
        if (AssigneeStaffUserId != responsible) (AssigneeStaffUserId, AssigneeMicroTeamId) = (responsible, null);
        CompletedAt = completed;
        if (!done) CompletedByStaffUserId = null;
        DeletedAt = null;
        Version++;
        return true;
    }
}

/// <summary>A person who follows a task without being its assignee (D-138, REQ-PRJ-103): notified of comments and status changes.</summary>
public sealed class WorkTaskParticipant
{
    public long TaskId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }
    public Guid? AddedByStaffUserId { get; private set; }

    private WorkTaskParticipant() { }

    internal static WorkTaskParticipant Create(long taskId, Guid staffId, Guid? addedBy, DateTimeOffset now) =>
        new() { TaskId = taskId, StaffUserId = staffId, AddedByStaffUserId = addedBy, AddedAt = now };
}

/// <summary>"This task waits for that one" (B.18): filled by the ClickUp import, edited and shown from the second release.</summary>
public sealed class WorkTaskDependency
{
    public long TaskId { get; private set; }
    public long DependsOnTaskId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    /// <summary>Null for the dependencies imported from ClickUp (B.19).</summary>
    public Guid? CreatedByStaffUserId { get; private set; }

    private WorkTaskDependency() { }

    internal static WorkTaskDependency Create(long taskId, long dependsOn, DateTimeOffset now, Guid? createdBy = null)
    {
        if (taskId == dependsOn) throw HubException.Validation("Un'attività non dipende da sé stessa.");
        return new() { TaskId = taskId, DependsOnTaskId = dependsOn, CreatedAt = now, CreatedByStaffUserId = createdBy };
    }
}

public sealed class WorkTaskChecklistItem
{
    public const int MaxTextLength = 500;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long TaskId { get; private set; }
    public string Text { get; private set; } = "";
    public bool IsDone { get; private set; }
    public int SortOrder { get; private set; }
    public DateTimeOffset? DoneAt { get; private set; }
    public Guid? DoneByStaffUserId { get; private set; }

    private WorkTaskChecklistItem() { }

    internal static WorkTaskChecklistItem Create(long taskId, string text, int order) => new() { TaskId = taskId, Text = Validate(text), SortOrder = order };

    internal void Update(string? text, bool? isDone, Guid me, DateTimeOffset now)
    {
        if (text is not null) Text = Validate(text);
        if (isDone is { } done && done != IsDone)
        {
            IsDone = done;
            (DoneAt, DoneByStaffUserId) = done ? (now, me) : ((DateTimeOffset?)null, (Guid?)null);
        }
    }

    private static string Validate(string text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) throw HubException.Validation("Il testo della voce è obbligatorio.");
        if (t.Length > MaxTextLength) throw HubException.Validation($"La voce supera i {MaxTextLength} caratteri.");
        return t;
    }
}

public sealed class WorkTaskComment : IVersioned
{
    public const int MaxBodyLength = 10_000;
    private readonly List<WorkTaskCommentMention> _mentions = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long TaskId { get; private set; }
    /// <summary>Null only for a comment imported from ClickUp whose author is not on the staff (ImportedAuthorName).</summary>
    public Guid? AuthorStaffUserId { get; private set; }
    public string? ImportedAuthorName { get; private set; }
    public string? ClickUpId { get; private set; }
    public string Body { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;
    public IReadOnlyCollection<WorkTaskCommentMention> Mentions => _mentions;

    private WorkTaskComment() { }

    internal static WorkTaskComment Create(long taskId, Guid author, string body, DateTimeOffset now) =>
        new() { TaskId = taskId, AuthorStaffUserId = author, Body = Validate(body), CreatedAt = now };

    public object AuditView() => new { TaskId, Body, Mentions = _mentions.Select(m => m.StaffUserId).Order().ToList(), DeletedAt };

    internal static WorkTaskComment Imported(long taskId, Guid? author, string? authorName, string body, DateTimeOffset at, string clickUpId) => new()
    {
        TaskId = taskId, AuthorStaffUserId = author, ImportedAuthorName = author is null ? Cut(authorName, 200) ?? "ClickUp" : null,
        Body = Validate(body.Length > MaxBodyLength ? body[..MaxBodyLength] : body), CreatedAt = at, ClickUpId = clickUpId,
    };

    private static string? Cut(string? text, int max) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var t && t.Length > max ? t[..max] : text.Trim();

    internal void Edit(string body, DateTimeOffset now)
    {
        Body = Validate(body);
        EditedAt = now;
        Version++;
    }

    internal IReadOnlyList<Guid> SetMentions(IReadOnlySet<Guid> staffIds)
    {
        var current = _mentions.Select(m => m.StaffUserId).ToHashSet();
        _mentions.RemoveAll(m => !staffIds.Contains(m.StaffUserId));
        var added = staffIds.Except(current).ToList();
        foreach (var id in added) _mentions.Add(new WorkTaskCommentMention(Id, id));
        return added;
    }

    internal void Delete(DateTimeOffset now)
    {
        DeletedAt = now;
        Version++;
    }

    private static string Validate(string body)
    {
        var t = (body ?? "").Trim();
        if (t.Length == 0) throw HubException.Validation("Il testo del commento è obbligatorio.");
        if (t.Length > MaxBodyLength) throw HubException.Validation($"Il commento supera i {MaxBodyLength} caratteri.");
        return t;
    }
}

public sealed class WorkTaskCommentMention(Guid commentId, Guid staffUserId)
{
    public Guid CommentId { get; private set; } = commentId;
    public Guid StaffUserId { get; private set; } = staffUserId;
}

internal sealed class WorkTaskModel :
    IEntityTypeConfiguration<WorkTask>, IEntityTypeConfiguration<WorkTaskChecklistItem>, IEntityTypeConfiguration<WorkTaskComment>,
    IEntityTypeConfiguration<WorkTaskCommentMention>, IEntityTypeConfiguration<WorkTaskParticipant>, IEntityTypeConfiguration<WorkTaskDependency>
{
    public void Configure(EntityTypeBuilder<WorkTaskParticipant> builder)
    {
        builder.ToTable("WorkTaskParticipants");
        builder.HasKey(x => new { x.TaskId, x.StaffUserId });
        builder.HasIndex(x => x.StaffUserId);
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AddedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<WorkTaskDependency> builder)
    {
        builder.ToTable("WorkTaskDependencies");
        builder.HasKey(x => new { x.TaskId, x.DependsOnTaskId });
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.DependsOnTaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.DependsOnTaskId);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CreatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(t => t.HasCheckConstraint("CK_WorkTaskDependencies_NotSelf", "[TaskId] <> [DependsOnTaskId]"));
    }

    public void Configure(EntityTypeBuilder<WorkTask> builder)
    {
        builder.ToTable("WorkTasks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Title).HasMaxLength(WorkTask.MaxTitleLength).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(WorkTask.MaxDescriptionLength);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.AssigneeStaffUserId, x.Status, x.DueDate });
        builder.HasIndex(x => new { x.AssigneeMicroTeamId, x.Status, x.DueDate });
        builder.HasIndex(x => x.CustomerId);
        builder.HasIndex(x => x.CaseId);
        builder.HasIndex(x => x.OpportunityId);
        builder.HasIndex(x => new { x.ProjectId, x.ProjectStatusId });
        builder.HasIndex(x => new { x.ProjectId, x.StartDate, x.DueDate });
        builder.ToTable(t => t.HasCheckConstraint("CK_WorkTasks_StartBeforeDue", "[StartDate] IS NULL OR [DueDate] IS NULL OR [StartDate] <= [DueDate]"));
        builder.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.ClickUpId).HasMaxLength(30);
        builder.HasIndex(x => x.ClickUpId).IsUnique().HasFilter("[ClickUpId] IS NOT NULL");
        builder.HasIndex(x => x.ParentTaskId);
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.ParentTaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.ConversationId);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AssigneeStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MicroTeam>().WithMany().HasForeignKey(x => x.AssigneeMicroTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CreatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CompletedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Cases.Case>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Crm.Opportunity>().WithMany().HasForeignKey(x => x.OpportunityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Projects.Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Projects.ProjectStatus>().WithMany().HasForeignKey(x => x.ProjectStatusId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Checklist).WithOne().HasForeignKey(i => i.TaskId);
        builder.Navigation(x => x.Checklist).HasField("_checklist");
    }

    public void Configure(EntityTypeBuilder<WorkTaskChecklistItem> builder)
    {
        builder.ToTable("WorkTaskChecklistItems");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Text).HasMaxLength(WorkTaskChecklistItem.MaxTextLength).IsRequired();
        builder.HasIndex(x => new { x.TaskId, x.SortOrder });
    }

    public void Configure(EntityTypeBuilder<WorkTaskComment> builder)
    {
        builder.ToTable("WorkTaskComments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Body).HasMaxLength(WorkTaskComment.MaxBodyLength).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.TaskId, x.CreatedAt });
        builder.Property(x => x.ImportedAuthorName).HasMaxLength(200);
        builder.Property(x => x.ClickUpId).HasMaxLength(30);
        builder.HasIndex(x => x.ClickUpId).IsUnique().HasFilter("[ClickUpId] IS NOT NULL");
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Mentions).WithOne().HasForeignKey(m => m.CommentId);
        builder.Navigation(x => x.Mentions).HasField("_mentions");
    }

    public void Configure(EntityTypeBuilder<WorkTaskCommentMention> builder)
    {
        builder.ToTable("WorkTaskCommentMentions");
        builder.HasKey(x => new { x.CommentId, x.StaffUserId });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
