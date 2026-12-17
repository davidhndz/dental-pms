using System.Globalization;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal static class ProcedureCompletionEndpoints
{
    public static void MapProcedureCompletion(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Procedure completion");
        group.MapPost("/treatment-items/{id:guid}/complete",
            (Guid id, CompletePlannedRequest request, HttpContext context, ProcedureCompletion service, CancellationToken token) =>
                service.PlannedAsync(id, request, context, token));
        group.MapPost("/appointments/{id:guid}/performed-procedures",
            (Guid id, CompleteUnplannedRequest request, HttpContext context, ProcedureCompletion service, CancellationToken token) =>
                service.UnplannedAsync(id, request, context, token));
        group.MapGet("/appointments/{id:guid}/procedure-completion", GetAsync);
    }

    private static async Task<IResult> GetAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        var provider = await ClinicalAccess.ProviderIdAsync(context, database, token);
        if (provider is null)
        {
            return ProcedureCompletion.Denied(context);
        }

        var appointment = await database.Appointments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (appointment is null)
        {
            return Results.NotFound();
        }

        var items = await database.TreatmentItems.AsNoTracking()
            .Where(item => item.Plan.PatientId == appointment.PatientId &&
                (item.Status == TreatmentStatus.Accepted ||
                    (item.Status == TreatmentStatus.Scheduled && database.AppointmentTreatments.Any(link =>
                        link.AppointmentId == id && link.TreatmentItemId == item.Id && link.ReleasedAt == null))))
            .OrderBy(item => item.CreatedAt).Take(100).ToListAsync(token);
        var procedures = await database.CompletedProcedures.AsNoTracking().Where(item => item.AppointmentId == id)
            .OrderBy(item => item.CompletedAt).ThenBy(item => item.Id).ToListAsync(token);
        var charges = await database.LedgerTransactions.Where(item => item.ProcedureId != null &&
                database.CompletedProcedures.Any(performed => performed.AppointmentId == id && performed.Id == item.ProcedureId))
            .ToDictionaryAsync(item => item.ProcedureId!.Value, item => item.Id, token);

        return Results.Ok(new
        {
            choices = items.Select(item => new CompletionChoice(item.Id, item.ProcedureName, item.ToothNumber, item.Surfaces,
                item.FindingId, item.Version, item.QuotedFee.ToString("0.00", CultureInfo.InvariantCulture))),
            completed = procedures.Select(item => ProcedureCompletion.Response(item,
                charges.TryGetValue(item.Id, out var chargeId) ? chargeId : null))
        });
    }
}
