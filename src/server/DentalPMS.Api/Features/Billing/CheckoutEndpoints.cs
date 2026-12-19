using DentalPMS.Api.Features.Recall;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Billing;

public sealed record CheckoutProcedure(Guid Id, string Code, string Name, int? Tooth, string Fee, string Insurance, string Patient);
public sealed record CheckoutPayment(DateTimeOffset At, string Amount, string Method);
public sealed record CheckoutTreatment(Guid Id, string Code, string Name, int? Tooth, string Fee, string Status);
public sealed record NextVisitSuggestion(Guid RecallTypeId, string RecallName, DateOnly DueOn, Guid AppointmentTypeId,
    string AppointmentTypeName, int DurationMinutes, IReadOnlyList<SuggestedSlot> Slots);
public sealed record CheckoutResponse(AppointmentResponse Appointment, IReadOnlyList<CheckoutProcedure> Procedures,
    string TodayFees, string TodayInsurance, string TodayPatient, IReadOnlyList<CheckoutPayment> PaymentsToday,
    AgingResponse Account, string FamilyAmountDue, Guid GuarantorId, string GuarantorName,
    IReadOnlyList<PatientRecallResponse> Recalls, NextVisitSuggestion? NextVisit, IReadOnlyList<CheckoutTreatment> OpenTreatment);

/// <summary>
/// Everything the front desk needs to send a patient home, on one screen: what was done and what it cost, what to
/// collect, the next cleaning to book, and what treatment is still open. The actions themselves (payment, booking,
/// checking out) use the existing endpoints, so their rules stay in one place.
/// </summary>
internal static class CheckoutEndpoints
{
    public static void MapCheckoutEndpoints(this RouteGroupBuilder api) =>
        api.MapGet("/appointments/{id:guid}/checkout", CheckoutAsync).RequireAuthorization("ManageAppointments").WithTags("Billing");

    private static async Task<IResult> CheckoutAsync(Guid id, PmsDbContext database, SlotFinder slots, TimeProvider clock,
        CancellationToken token)
    {
        var appointment = await AppointmentQueries.FindAsync(database, id, token);
        if (appointment is null) return Results.NotFound();
        var patientId = appointment.PatientId;
        var (today, zone) = await AccountEndpoints.TodayAsync(database, clock, token);

        var completed = await database.CompletedProcedures.AsNoTracking().Where(item => item.AppointmentId == id)
            .OrderBy(item => item.CompletedAt).ToListAsync(token);
        var completedIds = completed.Select(item => item.Id).ToArray();
        var charges = await database.LedgerTransactions.AsNoTracking()
            .Where(item => item.ProcedureId != null && completedIds.Contains(item.ProcedureId.Value))
            .ToDictionaryAsync(item => item.ProcedureId!.Value, item => item.InsuranceEstimate, token);
        var procedures = completed.Select(item =>
        {
            var insurance = charges.GetValueOrDefault(item.Id);
            return new CheckoutProcedure(item.Id, item.ProcedureCode, item.ProcedureName, item.ToothNumber, Money(item.Fee),
                Money(insurance), Money(item.Fee - insurance));
        }).ToList();
        var fees = completed.Sum(item => item.Fee);
        var insuranceTotal = completed.Sum(item => charges.GetValueOrDefault(item.Id));

        var dayStart = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
        var payments = await database.LedgerTransactions.AsNoTracking()
            .Where(item => item.PatientId == patientId && item.Type == LedgerKind.Payment && item.RecordedAt >= dayStart)
            .OrderBy(item => item.RecordedAt)
            .Select(item => new { item.RecordedAt, item.Amount, item.PaymentMethod }).ToListAsync(token);

        // The family account, because the guarantor pays for everyone on it.
        var patient = await database.Patients.AsNoTracking().SingleAsync(item => item.Id == patientId, token);
        var guarantorId = patient.GuarantorId ?? patient.Id;
        var family = await database.Patients.AsNoTracking().Where(item => item.Id == guarantorId || item.GuarantorId == guarantorId)
            .Select(item => new { item.Id, item.FirstName, item.LastName }).ToListAsync(token);
        var familyIds = family.Select(item => item.Id).ToArray();
        var entries = (await database.LedgerTransactions.AsNoTracking().Where(item => familyIds.Contains(item.PatientId))
            .Select(item => new
            {
                item.PatientId,
                Entry = new AccountEntry(item.Id, item.Type, item.Amount, database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount).FirstOrDefault() ?? item.InsuranceEstimate, item.PaymentMethod,
                    item.ReferenceTransactionId, item.TransactionAt)
            }).ToListAsync(token)).ToLookup(item => item.PatientId, item => item.Entry);
        var own = AccountMath.Summarize(entries[patientId].ToList(), today, zone);
        var familyTotal = familyIds.Aggregate(AccountSummary.Empty,
            (total, member) => total.Plus(AccountMath.Summarize(entries[member].ToList(), today, zone)));
        var guarantor = family.Single(item => item.Id == guarantorId);

        var recalls = await RecallEndpoints.ForPatientAsync(database, patientId, clock, token);
        NextVisitSuggestion? next = null;
        var due = recalls.Where(item => !item.Paused && item.NextVisit is null && item.AppointmentTypeId is not null)
            .OrderBy(item => item.DueOn).FirstOrDefault();
        if (due is not null)
        {
            var type = await database.AppointmentTypes.AsNoTracking().SingleAsync(item => item.Id == due.AppointmentTypeId, token);
            // Look from two weeks before the due date, but never earlier than tomorrow.
            var fromDay = due.DueOn.AddDays(-14) > today ? due.DueOn.AddDays(-14) : today.AddDays(1);
            var from = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(fromDay.ToDateTime(new TimeOnly(0, 0)), zone), TimeSpan.Zero);
            var found = await slots.FindAsync(new SlotSearch(patientId, type.Id, null, null, null, from, 42, 4), token);
            next = new NextVisitSuggestion(due.RecallTypeId, due.Name, due.DueOn, type.Id, type.Name, type.DefaultDurationMinutes,
                found?.Slots ?? []);
        }

        var open = await database.TreatmentItems.AsNoTracking()
            .Where(item => item.Plan.PatientId == patientId &&
                (item.Status == TreatmentStatus.Proposed || item.Status == TreatmentStatus.Accepted))
            .OrderBy(item => item.CreatedAt)
            .Select(item => new { item.Id, item.ProcedureCode, item.ProcedureName, item.ToothNumber, item.QuotedFee, item.Status })
            .ToListAsync(token);

        return Results.Ok(new CheckoutResponse(appointment, procedures, Money(fees), Money(insuranceTotal),
            Money(fees - insuranceTotal),
            payments.Select(item => new CheckoutPayment(item.RecordedAt, Money(item.Amount), item.PaymentMethod?.ToString() ?? "")).ToList(), AccountEndpoints.Aging(own), Money(Math.Max(0, familyTotal.PatientPortion)),
            guarantorId, $"{guarantor.FirstName} {guarantor.LastName}", recalls, next,
            open.Select(item => new CheckoutTreatment(item.Id, item.ProcedureCode, item.ProcedureName, item.ToothNumber,
                Money(item.QuotedFee), item.Status.ToString())).ToList()));
    }

    private static string Money(decimal value) => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
