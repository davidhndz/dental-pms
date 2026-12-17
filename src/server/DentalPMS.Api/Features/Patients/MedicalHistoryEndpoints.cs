using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Patients;

internal static class MedicalHistoryEndpoints
{
    public static async Task<IResult> ListAsync(
        Guid id, HttpContext context, PmsDbContext database, CancellationToken cancellationToken,
        bool includeHistory = false, int page = 1)
    {
        const int pageSize = 25;
        if (page is < 1 or > 100000)
        {
            return ApiProblem.Invalid(context, "Enter a valid page.");
        }

        if (!await database.Patients.AnyAsync(patient => patient.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var actor = ApiProblem.ActorId(context);
        var clinical = await IsClinicalAsync(context, database, actor, cancellationToken);
        var administrator = context.User.IsInRole(StaffRoles.Administrator);
        var entries = database.MedicalHistory.AsNoTracking().Where(entry => entry.PatientId == id);
        var current = entries.Where(entry => !database.MedicalHistory.Any(revision => revision.SupersedesId == entry.Id));
        var alerts = current.Where(entry => entry.Type == MedicalHistoryType.Alert && entry.Active);
        var activeAlertCount = await alerts.CountAsync(cancellationToken);
        var activeAlerts = clinical || administrator
            ? await alerts.OrderByDescending(entry => entry.RecordedAt).ThenBy(entry => entry.Id)
                .Take(pageSize).Select(entry => new MedicalAlert(entry.Id, entry.Text)).ToListAsync(cancellationToken)
            : [];
        var visible = clinical && includeHistory ? entries : current;
        if (!clinical)
        {
            visible = visible.Where(entry =>
                (administrator && entry.Type == MedicalHistoryType.Alert && entry.Active) ||
                (entry.AuthorId == actor && entry.Type != MedicalHistoryType.Alert));
        }

        var items = await visible.OrderByDescending(entry => entry.RecordedAt).ThenBy(entry => entry.Id)
            .Skip((page - 1) * pageSize).Take(pageSize + 1)
            .Select(entry => new MedicalHistoryItem(entry.Id, entry.Type, entry.Text,
                entry.Active, entry.Author.Name, entry.RecordedAt, entry.SupersedesId, entry.ReviewedById != null,
                !database.MedicalHistory.Any(revision => revision.SupersedesId == entry.Id) &&
                (clinical || (entry.AuthorId == actor && entry.Type != MedicalHistoryType.Alert && entry.ReviewedById == null))))
            .ToListAsync(cancellationToken);
        return Results.Ok(new MedicalHistoryResponse(items.Take(pageSize).ToList(), activeAlerts, activeAlertCount,
            clinical, clinical, page, items.Count > pageSize));
    }

    public static Task<IResult> CreateAsync(
        Guid id, MedicalHistoryRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        return RecordAsync(id, null, request, context, database, resources, clock, cancellationToken);
    }

    public static Task<IResult> AmendAsync(
        Guid id, Guid entryId, MedicalHistoryRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        return RecordAsync(id, entryId, request, context, database, resources, clock, cancellationToken);
    }

    private static async Task<IResult> RecordAsync(
        Guid id, Guid? previousId, MedicalHistoryRequest request, HttpContext context,
        PmsDbContext database, ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Text, 1000) || !Enum.IsDefined(request.Type) || (previousId is null && !request.Active))
        {
            return ApiProblem.Invalid(context, "Enter an active history item with a valid category and description.");
        }

        var actor = ApiProblem.ActorId(context);
        var clinical = await IsClinicalAsync(context, database, actor, cancellationToken);
        if (!clinical && (request.Type == MedicalHistoryType.Alert || request.Reviewed))
        {
            return ApiProblem.Result(context, 403, "An active clinical provider must author alerts and confirm clinical review.", "ACCESS_DENIED");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var patient = await PatientEndpoints.LockPatientAsync(id, database, resources, cancellationToken);
        if (patient is null)
        {
            return Results.NotFound();
        }

        if (!patient.Active)
        {
            return ApiProblem.Result(context, 409, "This patient is inactive.", "PATIENT_INACTIVE");
        }

        if (previousId is not null)
        {
            var previous = await database.MedicalHistory.AsNoTracking()
                .SingleOrDefaultAsync(entry => entry.Id == previousId && entry.PatientId == id, cancellationToken);
            if (previous is null || (!clinical && (previous.AuthorId != actor ||
                previous.Type == MedicalHistoryType.Alert || previous.ReviewedById is not null)))
            {
                return Results.NotFound();
            }

            if (previous.Type != request.Type)
            {
                return ApiProblem.Invalid(context, "A correction must retain the original category.");
            }

            if (await database.MedicalHistory.AnyAsync(entry => entry.SupersedesId == previousId, cancellationToken))
            {
                return ApiProblem.Stale(context);
            }
        }

        var entry = new MedicalHistoryEntry
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            Type = request.Type,
            Text = request.Text.Trim(),
            Active = request.Active,
            AuthorId = actor,
            RecordedAt = clock.GetUtcNow(),
            SupersedesId = previousId,
            ReviewedById = request.Reviewed || request.Type == MedicalHistoryType.Alert ? actor : null
        };
        database.MedicalHistory.Add(entry);
        await database.SaveChangesAsync(cancellationToken);
        await database.Entry(entry).Reference(item => item.Author).LoadAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var response = new MedicalHistoryItem(entry.Id, entry.Type, entry.Text, entry.Active, entry.Author.Name,
            entry.RecordedAt, entry.SupersedesId, entry.ReviewedById is not null, true);
        return previousId is null ? Results.Created($"/api/v1/patients/{id}/medical-history", response) : Results.Ok(response);
    }

    private static Task<bool> IsClinicalAsync(
        HttpContext context, PmsDbContext database, Guid actor, CancellationToken cancellationToken)
    {
        return context.User.IsInRole(StaffRoles.ClinicalProvider)
            ? database.Providers.AnyAsync(provider => provider.StaffId == actor && provider.Active && provider.Staff.Active,
                cancellationToken)
            : Task.FromResult(false);
    }
}
