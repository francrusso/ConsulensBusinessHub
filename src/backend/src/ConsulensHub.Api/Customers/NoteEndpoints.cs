using System.Globalization;
using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Notes;

namespace ConsulensHub.Api.Customers;

/// <summary>Notes, contact logs and timeline of a customer (API_SPECIFICATION "Note e contatti", REQ-CLI-004, 008, D-034).</summary>
public static class NoteEndpoints
{
    public static void MapNoteEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/customers/{customerId:int}/timeline", async (int customerId, string? types, string? cursor, int? limit, bool? includeDeleted,
            NotesService notes, ClaimsPrincipal user, CancellationToken ct) =>
        {
            DateTimeOffset? before = null;
            if (!string.IsNullOrEmpty(cursor))
            {
                if (!DateTimeOffset.TryParse(cursor, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
                    throw HubException.Validation("Cursore non valido.");
                before = at;
            }
            return TypedResults.Ok(await notes.GetTimelineAsync(user.StaffId(), customerId, ParseTypes(types), includeDeleted == true, before, limit ?? 30, ct));
        }).RequirePermission(Permissions.CustomersRead);

        api.MapPost("/customers/{customerId:int}/notes", async (int customerId, NoteRequest body, NotesService notes, ClaimsPrincipal user,
            HttpResponse response, CancellationToken ct) =>
        {
            var note = await notes.CreateNoteAsync(user.StaffId(), customerId, body.Body ?? "", body.MentionedStaffUserIds, ct);
            response.SetETag(note);
            return TypedResults.Created($"/api/v1/notes/{note.Id}", NoteDto.From(note));
        }).RequirePermission(Permissions.NotesWrite).AddEndpointFilter<IdempotencyFilter>();

        api.MapPatch("/notes/{id:guid}", async (Guid id, NoteRequest body, NotesService notes, ClaimsPrincipal user,
            HttpRequest request, HttpResponse response, CancellationToken ct) =>
        {
            var note = await notes.EditNoteAsync(user.StaffId(), id, request.IfMatchVersion(), body.Body ?? "", body.MentionedStaffUserIds, ct);
            response.SetETag(note);
            return TypedResults.Ok(NoteDto.From(note));
        }).RequirePermission(Permissions.NotesWrite);

        api.MapDelete("/notes/{id:guid}", async (Guid id, NotesService notes, ClaimsPrincipal user, HttpRequest request, CancellationToken ct) =>
        {
            await notes.DeleteNoteAsync(user.StaffId(), id, request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.NotesWrite);

        api.MapPost("/notes/{id:guid}/restore", async (Guid id, NotesService notes, ClaimsPrincipal user, HttpRequest request,
            HttpResponse response, CancellationToken ct) =>
        {
            var note = await notes.RestoreNoteAsync(user.StaffId(), id, request.IfMatchVersion(), ct);
            response.SetETag(note);
            return TypedResults.Ok(NoteDto.From(note));
        }).RequirePermission(Permissions.NotesWrite);

        api.MapPost("/customers/{customerId:int}/contact-logs", async (int customerId, ContactLogRequest body, NotesService notes,
            ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (body.Reason is null || body.Channel is null || body.Outcome is null)
                throw HubException.Validation("Motivo, canale ed esito del contatto sono obbligatori.");
            var log = await notes.LogContactAsync(user.StaffId(), customerId, body.Reason.Value, body.Channel.Value, body.Outcome.Value, body.Notes, ct);
            return TypedResults.Created($"/api/v1/customers/{customerId}/timeline", new { log.Id, log.CreatedAt });
        }).RequirePermission(Permissions.NotesWrite).AddEndpointFilter<IdempotencyFilter>();
    }

    private static HashSet<TimelineType>? ParseTypes(string? types)
    {
        if (string.IsNullOrWhiteSpace(types)) return null;
        var result = new HashSet<TimelineType>();
        foreach (var t in types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result.Add(t switch
            {
                "note" => TimelineType.Note,
                "contact" => TimelineType.Contact,
                _ => throw HubException.Validation($"Tipo di cronologia non valido: {t}. Usa note o contact."),
            });
        }
        return result;
    }
}

public sealed record NoteRequest(string? Body, IReadOnlyCollection<Guid>? MentionedStaffUserIds);

public sealed record ContactLogRequest(ContactReason? Reason, ContactChannel? Channel, ContactOutcome? Outcome, string? Notes);

public sealed record NoteDto(Guid Id, int CustomerId, Guid? AuthorStaffUserId, string Body, IReadOnlyList<Guid> MentionedStaffUserIds,
    DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, DateTimeOffset? DeletedAt, int Version)
{
    public static NoteDto From(CustomerNote n) => new(n.Id, n.CustomerId, n.AuthorStaffUserId, n.Body,
        n.Mentions.Select(m => m.StaffUserId).ToList(), n.CreatedAt, n.EditedAt, n.DeletedAt, n.Version);
}
