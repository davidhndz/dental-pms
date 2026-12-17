using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal static class VisitNoteEndpoints
{
    public static void MapVisitNoteEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Visit notes");
        group.MapGet("/patients/{id:guid}/clinical-notes", ListAsync);
        group.MapGet("/appointments/{id:guid}/clinical-note", ReadForVisitAsync);
        group.MapPost("/clinical-notes", (CreateVisitNote request, HttpContext context, VisitNoteService service, CancellationToken token) =>
            service.CreateAsync(request, context, token));
        group.MapPut("/clinical-notes/{id:guid}", (Guid id, EditVisitNote request, HttpContext context, VisitNoteService service, CancellationToken token) =>
            service.EditAsync(id, request, context, token));
        group.MapPost("/clinical-notes/{id:guid}/sign", (Guid id, SignVisitNote request, HttpContext context, VisitNoteService service, CancellationToken token) =>
            service.SignAsync(id, request, context, token));
        group.MapPost("/clinical-notes/{id:guid}/addenda", (Guid id, AddVisitNoteAddendum request, HttpContext context,
            VisitNoteService service, CancellationToken token) => service.AddendumAsync(id, request, context, token));
    }

    private static async Task<IResult> ListAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token, int page = 1)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null) return VisitNoteService.Denied(context);
        if (page is < 1 or > 10000) return ApiProblem.Invalid(context, "Choose a valid notes page.");
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();

        const int pageSize = 25;
        var actor = ApiProblem.ActorId(context);
        var notes = database.VisitNotes.Where(item => item.PatientId == id && (item.AuthorId == actor || item.SignedAt != null))
            .OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id)
            .Skip((page - 1) * pageSize).Take(pageSize + 1);
        var result = await VisitNoteQueries.Project(database, notes, actor).ToListAsync(token);
        return Results.Ok(new
        {
            items = result.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id).Take(pageSize),
            hasMore = result.Count > pageSize
        });
    }

    private static async Task<IResult> ReadForVisitAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        var provider = await ClinicalAccess.ProviderIdAsync(context, database, token);
        if (provider is null) return VisitNoteService.Denied(context);
        var appointment = await database.Appointments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (appointment is null) return Results.NotFound();

        var actor = ApiProblem.ActorId(context);
        var note = await VisitNoteQueries.Project(database, database.VisitNotes.Where(item => item.AppointmentId == id &&
            (item.AuthorId == actor || item.SignedAt != null)), actor).SingleOrDefaultAsync(token);
        var canCreate = note is null && provider == appointment.ProviderId && VisitNoteService.CanDocument(appointment.Status) &&
            !await database.VisitNotes.AnyAsync(item => item.AppointmentId == id, token);
        return Results.Ok(new { note, canCreate });
    }
}
