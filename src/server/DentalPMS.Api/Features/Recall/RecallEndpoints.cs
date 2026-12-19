using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Recall;

public sealed record RecallTypeRequest(string Name, int IntervalMonths, string Codes, Guid? AppointmentTypeId, bool Active, Guid? Version);
public sealed record RecallTypeResponse(Guid Id, string Name, int IntervalMonths, IReadOnlyList<string> Codes,
    Guid? AppointmentTypeId, bool Active, Guid Version);
public sealed record PatientRecallRequest(DateOnly DueOn, bool Paused, string? Note);
public sealed record PatientRecallResponse(Guid Id, Guid RecallTypeId, string Name, int IntervalMonths, DateOnly DueOn,
    DateOnly? LastDoneOn, bool Paused, string? Note, string Status, Guid? AppointmentTypeId, BookedVisit? NextVisit);
public sealed record BookedVisit(Guid Id, DateTimeOffset Start, string Type);
public sealed record RecallListRow(Guid PatientId, string PatientName, string? Phone, string RecallName, Guid RecallTypeId,
    DateOnly DueOn, DateOnly? LastDoneOn, string Status, int DaysOverdue, BookedVisit? NextVisit, Guid? AppointmentTypeId);

internal static class RecallEndpoints
{
    public static void MapRecallEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/recall-types", TypesAsync).RequireAuthorization("ManageAppointments").WithTags("Recall");
        var admin = api.MapGroup("").RequireAuthorization("ManagePractice").WithTags("Recall");
        admin.MapPost("/recall-types", CreateTypeAsync);
        admin.MapPut("/recall-types/{id:guid}", UpdateTypeAsync);
        var desk = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Recall");
        desk.MapGet("/patients/{id:guid}/recalls", PatientRecallsAsync);
        desk.MapPut("/patients/{id:guid}/recalls/{typeId:guid}", SetRecallAsync);
        desk.MapGet("/recalls", ListAsync);
    }

    private static async Task<IResult> TypesAsync(PmsDbContext database, CancellationToken token) =>
        Results.Ok((await database.RecallTypes.AsNoTracking().OrderBy(item => item.SortOrder).ThenBy(item => item.Name)
            .ToListAsync(token)).Select(Response));

    private static Task<IResult> CreateTypeAsync(RecallTypeRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token) => SaveTypeAsync(null, request, context, database, clock, token);

    private static Task<IResult> UpdateTypeAsync(Guid id, RecallTypeRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token) => SaveTypeAsync(id, request, context, database, clock, token);

    private static async Task<IResult> SaveTypeAsync(Guid? id, RecallTypeRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var codes = (request.Codes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(code => code.ToUpperInvariant()).Distinct().ToArray();
        if (!FieldValues.Required(request.Name, 80) || request.IntervalMonths is < 1 or > 120 || codes.Length is 0 or > 12 ||
            codes.Any(code => !Treatments.CdtCodes.Valid(code)))
            return ApiProblem.Invalid(context, "Enter a name, an interval of 1 to 120 months, and at least one valid procedure code.");
        if (request.AppointmentTypeId is Guid typeId && !await database.AppointmentTypes.AnyAsync(item => item.Id == typeId, token))
            return ApiProblem.Invalid(context, "Choose an existing appointment type.");
        var name = request.Name.Trim();
        if (await database.RecallTypes.AnyAsync(item => item.Name == name && item.Id != id, token))
            return ApiProblem.Invalid(context, "Another recall type already has that name.");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        RecallType type;
        if (id is Guid existing)
        {
            var found = await database.RecallTypes.SingleOrDefaultAsync(item => item.Id == existing, token);
            if (found is null) return Results.NotFound();
            if (found.Version != request.Version) return ApiProblem.Stale(context);
            type = found;
            type.MarkChanged(actor, now);
        }
        else
        {
            type = new RecallType { Id = Guid.NewGuid(), Name = name, SortOrder = await database.RecallTypes.CountAsync(token) + 1 };
            type.Initialize(actor, now);
            database.RecallTypes.Add(type);
        }

        type.Name = name;
        type.IntervalMonths = request.IntervalMonths;
        type.Codes = string.Join(',', codes);
        type.AppointmentTypeId = request.AppointmentTypeId;
        type.Active = request.Active;
        await database.SaveChangesAsync(token);
        return Results.Ok(Response(type));
    }

    private static async Task<IResult> PatientRecallsAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        return Results.Ok(await ForPatientAsync(database, id, clock, token));
    }

    internal static async Task<IReadOnlyList<PatientRecallResponse>> ForPatientAsync(PmsDbContext database, Guid patientId,
        TimeProvider clock, CancellationToken token)
    {
        var (today, _) = await AccountEndpoints.TodayAsync(database, clock, token);
        var now = clock.GetUtcNow();
        var rows = await (from recall in database.PatientRecalls.AsNoTracking()
                          join type in database.RecallTypes.AsNoTracking() on recall.RecallTypeId equals type.Id
                          where recall.PatientId == patientId && type.Active
                          orderby type.SortOrder
                          select new { recall, type }).ToListAsync(token);
        var next = await NextVisitsAsync(database, [patientId], now, token);
        return rows.Select(row =>
        {
            var visit = next.GetValueOrDefault(patientId);
            return new PatientRecallResponse(row.recall.Id, row.type.Id, row.type.Name, row.type.IntervalMonths, row.recall.DueOn,
                row.recall.LastDoneOn, row.recall.Paused, row.recall.Note, Status(row.recall, visit, today),
                row.type.AppointmentTypeId, visit);
        }).ToList();
    }

    private static async Task<IResult> SetRecallAsync(Guid id, Guid typeId, PatientRecallRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (request.Note is { Length: > 240 }) return ApiProblem.Invalid(context, "Keep the note under 240 characters.");
        if (!await database.Patients.AnyAsync(item => item.Id == id, token) ||
            !await database.RecallTypes.AnyAsync(item => item.Id == typeId, token)) return Results.NotFound();
        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        var recall = await database.PatientRecalls.SingleOrDefaultAsync(item => item.PatientId == id && item.RecallTypeId == typeId, token);
        if (recall is null)
        {
            recall = new PatientRecall { Id = Guid.NewGuid(), PatientId = id, RecallTypeId = typeId };
            recall.Initialize(actor, now);
            database.PatientRecalls.Add(recall);
        }
        else
        {
            recall.MarkChanged(actor, now);
        }

        recall.DueOn = request.DueOn;
        recall.Paused = request.Paused;
        recall.Note = FieldValues.TrimmedOrNull(request.Note);
        await database.SaveChangesAsync(token);
        return Results.Ok(await ForPatientAsync(database, id, clock, token));
    }

    /// <summary>
    /// The recall list: who is overdue or due within the window, whether they already have a visit booked, and how
    /// to reach them. Booked patients are listed last, so the work is at the top.
    /// </summary>
    private static async Task<IResult> ListAsync(PmsDbContext database, TimeProvider clock, CancellationToken token,
        int days = 30, bool includeBooked = false)
    {
        days = Math.Clamp(days, 0, 365);
        var (today, _) = await AccountEndpoints.TodayAsync(database, clock, token);
        var until = today.AddDays(days);
        var rows = await (from recall in database.PatientRecalls.AsNoTracking()
                          join type in database.RecallTypes.AsNoTracking() on recall.RecallTypeId equals type.Id
                          join patient in database.Patients.AsNoTracking() on recall.PatientId equals patient.Id
                          where type.Active && patient.Active && !recall.Paused && recall.DueOn <= until
                          select new
                          {
                              recall,
                              type.Name,
                              type.AppointmentTypeId,
                              PatientName = patient.FirstName + " " + patient.LastName,
                              patient.Phone
                          }).ToListAsync(token);
        var next = await NextVisitsAsync(database, rows.Select(row => row.recall.PatientId).Distinct().ToArray(), clock.GetUtcNow(), token);
        var list = rows.Select(row =>
        {
            var visit = next.GetValueOrDefault(row.recall.PatientId);
            return new RecallListRow(row.recall.PatientId, row.PatientName, row.Phone, row.Name, row.recall.RecallTypeId,
                row.recall.DueOn, row.recall.LastDoneOn, Status(row.recall, visit, today),
                Math.Max(0, today.DayNumber - row.recall.DueOn.DayNumber), visit, row.AppointmentTypeId);
        }).Where(row => includeBooked || row.NextVisit is null)
            .OrderBy(row => row.NextVisit is not null).ThenBy(row => row.DueOn).Take(200).ToList();
        return Results.Ok(list);
    }

    private static string Status(PatientRecall recall, BookedVisit? visit, DateOnly today) =>
        recall.Paused ? "Paused" : visit is not null ? "Booked" : recall.DueOn < today ? "Overdue" :
        recall.DueOn <= today.AddDays(30) ? "Due soon" : "Not due";

    private static async Task<Dictionary<Guid, BookedVisit>> NextVisitsAsync(PmsDbContext database, Guid[] patients,
        DateTimeOffset now, CancellationToken token)
    {
        var visits = await (from appointment in database.Appointments.AsNoTracking()
                            join type in database.AppointmentTypes.AsNoTracking() on appointment.AppointmentTypeId equals type.Id
                            where patients.Contains(appointment.PatientId) && appointment.ScheduledStart > now &&
                                appointment.Status == AppointmentStatus.Scheduled
                            select new { appointment.PatientId, appointment.Id, appointment.ScheduledStart, type.Name })
            .ToListAsync(token);
        return visits.GroupBy(item => item.PatientId).ToDictionary(group => group.Key, group =>
        {
            var first = group.OrderBy(item => item.ScheduledStart).First();
            return new BookedVisit(first.Id, first.ScheduledStart, first.Name);
        });
    }

    private static RecallTypeResponse Response(RecallType type) => new(type.Id, type.Name, type.IntervalMonths, type.CodeList,
        type.AppointmentTypeId, type.Active, type.Version);
}
