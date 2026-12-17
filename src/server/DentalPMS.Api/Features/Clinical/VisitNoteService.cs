using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal sealed class VisitNoteService(PmsDbContext database, BookingService bookings, ResourceRegistry resources, TimeProvider clock)
{
    public async Task<IResult> CreateAsync(CreateVisitNote request, HttpContext context, CancellationToken token)
    {
        if (!Valid(request.Content)) return ApiProblem.Invalid(context, "Enter at most 4,000 characters per SOAP field.");
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        var appointment = await bookings.LockAppointmentAsync(request.AppointmentId, token);
        if (appointment is null) return Results.NotFound();

        var providerResource = await database.Providers.Where(item => item.Id == appointment.ProviderId)
            .Select(item => item.Staff.ResourceId).SingleAsync(token);
        await resources.LockAsync(providerResource, token);

        if (await ClinicalAccess.ProviderIdAsync(context, database, token) != appointment.ProviderId) return Denied(context);
        if (!CanDocument(appointment.Status)) return ApiProblem.Result(context, 409,
            "Documentation is available once treatment begins.", "INVALID_APPOINTMENT_STATE");
        if (await database.VisitNotes.AnyAsync(item => item.AppointmentId == appointment.Id, token))
            return ApiProblem.Result(context, 409, "This visit already has a note. Reload the visit.", "NOTE_EXISTS");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        var note = new VisitNote { Id = Guid.NewGuid(), PatientId = appointment.PatientId, AppointmentId = appointment.Id, AuthorId = actor };
        note.Initialize(actor, now);
        note.TryEdit(Normalize(request.Content), actor, now);
        database.VisitNotes.Add(note);
        await database.SaveChangesAsync(token);
        var response = await VisitNoteQueries.ReadAsync(database, note.Id, actor, token);
        await transaction.CommitAsync(token);
        return Results.Created($"/api/v1/appointments/{appointment.Id}/clinical-note", response);
    }

    public Task<IResult> EditAsync(Guid id, EditVisitNote request, HttpContext context, CancellationToken token)
    {
        if (!Valid(request.Content))
            return Task.FromResult(ApiProblem.Invalid(context, "Enter at most 4,000 characters per SOAP field."));

        return ChangeDraftAsync(id, request.ExpectedVersion,
            (note, actor, now) => note.TryEdit(Normalize(request.Content), actor, now), context, token);
    }

    public Task<IResult> SignAsync(Guid id, SignVisitNote request, HttpContext context, CancellationToken token)
    {
        return ChangeDraftAsync(id, request.ExpectedVersion, (note, actor, now) => note.TrySign(actor, now), context, token);
    }

    private async Task<IResult> ChangeDraftAsync(Guid id, Guid expected,
        Func<VisitNote, Guid, DateTimeOffset, bool> apply, HttpContext context, CancellationToken token)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null) return Denied(context);
        var note = await database.VisitNotes.SingleOrDefaultAsync(item => item.Id == id, token);
        if (note is null) return Results.NotFound();
        var actor = ApiProblem.ActorId(context);
        if (note.AuthorId != actor) return Denied(context);
        if (note.SignedAt is not null) return ApiProblem.Result(context, 409,
            "The signed note is locked. Record corrections as an addendum.", "NOTE_SIGNED");
        if (note.Version != expected) return ApiProblem.Stale(context);
        if (!apply(note, actor, clock.GetUtcNow())) return ApiProblem.Invalid(context, "Enter note content before signing.");

        // EF includes the same draft version in the UPDATE predicate for edits and signing.
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await database.SaveChangesAsync(token);
        var response = await VisitNoteQueries.ReadAsync(database, id, actor, token);
        await transaction.CommitAsync(token);
        return Results.Ok(response);
    }

    public async Task<IResult> AddendumAsync(Guid id, AddVisitNoteAddendum request, HttpContext context, CancellationToken token)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null) return Denied(context);
        if (request.RequestId == Guid.Empty || !FieldValues.Required(request.Content, 4000))
            return ApiProblem.Invalid(context, "Enter an addendum of up to 4,000 characters.");
        var actor = ApiProblem.ActorId(context);
        var content = request.Content.Trim();

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await RequestIdentity.LockAsync(database, "note-addendum", request.RequestId, token);
        var note = await database.VisitNotes.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (note is null) return Results.NotFound();
        if (note.SignedAt is null) return ApiProblem.Result(context, 409, "Sign the note before adding an addendum.", "NOTE_UNSIGNED");
        var existing = await database.VisitNoteAddenda.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.RequestId, token);
        if (existing is not null)
        {
            if (existing.NoteId != id || existing.AuthorId != actor || existing.Content != content) return RequestIdentity.Mismatch(context);
        }
        else
        {
            database.VisitNoteAddenda.Add(new VisitNoteAddendum
            {
                Id = request.RequestId,
                NoteId = id,
                AuthorId = actor,
                CreatedAt = clock.GetUtcNow(),
                Content = content
            });
            await database.SaveChangesAsync(token);
        }

        var result = await VisitNoteQueries.ReadAsync(database, id, actor, token);
        await transaction.CommitAsync(token);
        return Results.Ok(result);
    }

    internal static bool CanDocument(AppointmentStatus status) =>
        status is AppointmentStatus.InTreatment or AppointmentStatus.Completed or AppointmentStatus.CheckedOut;

    internal static IResult Denied(HttpContext context) =>
        ApiProblem.Result(context, 403, "An authorized clinical provider is required for this note action.", "ACCESS_DENIED");

    private static bool Valid(VisitNoteContent? item) => item is not null &&
        FieldValues.Optional(item.Subjective, 4000) && FieldValues.Optional(item.Objective, 4000) &&
        FieldValues.Optional(item.Assessment, 4000) && FieldValues.Optional(item.Plan, 4000);

    private static VisitNoteContent Normalize(VisitNoteContent? item) =>
        new(item?.Subjective?.Trim() ?? "", item?.Objective?.Trim() ?? "", item?.Assessment?.Trim() ?? "", item?.Plan?.Trim() ?? "");
}
