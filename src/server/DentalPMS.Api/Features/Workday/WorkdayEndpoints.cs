using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Insurance;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Workday;

public sealed record PatientSummary(Guid Id, string Name, int Age, string? Pronunciation, int ActiveAlerts,
    IReadOnlyList<string>? AlertTexts, SummaryVisit? NextVisit, SummaryVisit? LastVisit, SummaryBalance? Balance,
    IReadOnlyList<string> Insurance, string? RecallDue, string? RecallStatus, int OpenTreatmentCount, string OpenTreatmentTotal,
    int CasesInProgress);
public sealed record SummaryVisit(Guid Id, DateTimeOffset Start, string Type, string Provider);
public sealed record SummaryBalance(string PatientOwes, string InsuranceExpected, bool Overdue);

public sealed record MyDayVisit(Guid Id, Guid PatientId, string PatientName, DateTimeOffset Start, DateTimeOffset End,
    string Status, string Type, string Provider, string Operatory, int ActiveAlerts, bool ExamForMe);
public sealed record MyDayTask(string Kind, string Title, string Detail, string Link, int Priority);
public sealed record MyDay(DateOnly Date, string Greeting, bool Treating, IReadOnlyList<MyDayVisit> Visits,
    IReadOnlyList<MyDayTask> Tasks);

/// <summary>
/// The two "where am I" views: a one-line summary at the top of every patient, and a work list for the person
/// signed in, so the day starts from what needs them rather than from a menu.
/// </summary>
internal static class WorkdayEndpoints
{
    public static void MapWorkdayEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/patients/{id:guid}/summary", SummaryAsync).RequireAuthorization(Permissions.ManagePatientDemographics)
            .WithTags("Patients");
        api.MapGet("/my-day", MyDayAsync).RequireAuthorization(Permissions.ManagePatientDemographics).WithTags("My day");
    }

    private static async Task<IResult> SummaryAsync(Guid id, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        var (today, zone) = await AccountEndpoints.TodayAsync(database, clock, token);
        var now = clock.GetUtcNow();

        var alerts = database.MedicalHistory.AsNoTracking().Where(item => item.PatientId == id && item.Active &&
            (item.Type == MedicalHistoryType.Alert || item.Type == MedicalHistoryType.Allergy) &&
            !database.MedicalHistory.Any(next => next.SupersedesId == item.Id));
        var alertCount = await alerts.CountAsync(token);
        var alertTexts = ClinicalAccess.CanRead(context)
            ? await alerts.OrderBy(item => item.RecordedAt).Select(item => item.Text).Take(5).ToListAsync(token)
            : null;

        var visits = from visit in database.Appointments.AsNoTracking()
                     join type in database.AppointmentTypes on visit.AppointmentTypeId equals type.Id
                     join provider in database.Providers on visit.ProviderId equals provider.Id
                     where visit.PatientId == id && visit.Status != AppointmentStatus.Cancelled && visit.Status != AppointmentStatus.NoShow
                     select new { visit.Id, visit.ScheduledStart, visit.Status, Type = type.Name, Provider = provider.DisplayName };
        var next = await visits.Where(item => item.ScheduledStart >= now && item.Status == AppointmentStatus.Scheduled)
            .OrderBy(item => item.ScheduledStart).FirstOrDefaultAsync(token);
        var last = await visits.Where(item => item.Status == AppointmentStatus.CheckedOut || item.Status == AppointmentStatus.Completed)
            .OrderByDescending(item => item.ScheduledStart).FirstOrDefaultAsync(token);

        SummaryBalance? balance = null;
        if (Permissions.Matrix.Single(item => item.Name == Permissions.RecordPayments).Roles.Any(context.User.IsInRole))
        {
            var entries = await database.LedgerTransactions.AsNoTracking().Where(item => item.PatientId == id)
                .Select(item => new AccountEntry(item.Id, item.Type, item.Amount, database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount).FirstOrDefault() ?? item.InsuranceEstimate, item.PaymentMethod,
                    item.ReferenceTransactionId, item.TransactionAt)).ToListAsync(token);
            var account = AccountMath.Summarize(entries, today, zone);
            balance = new SummaryBalance(Money(account.PatientPortion), Money(account.InsurancePending),
                account.Days61To90 + account.Over90 > 0);
        }

        var insurance = await database.PatientCoverages.AsNoTracking()
            .Where(item => item.PatientId == id && item.EndedAt == null)
            .OrderBy(item => item.Rank).Select(item => item.Plan.Carrier.Name + (item.Rank == CoverageRank.Primary ? "" : " (secondary)"))
            .ToListAsync(token);

        var recall = await database.PatientRecalls.AsNoTracking()
            .Where(item => item.PatientId == id && !item.Paused)
            .OrderBy(item => item.DueOn).Select(item => new { item.DueOn }).FirstOrDefaultAsync(token);
        string? recallStatus = recall?.DueOn is DateOnly due
            ? next is not null ? "Booked" : due < today ? "Overdue" : due <= today.AddDays(30) ? "Due soon" : "Not due"
            : null;

        var open = await database.TreatmentItems.AsNoTracking()
            .Where(item => item.Plan.PatientId == id &&
                (item.Status == TreatmentStatus.Proposed || item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled))
            .Select(item => item.QuotedFee).ToListAsync(token);
        var cases = await database.FabricationRequirements.AsNoTracking()
            .CountAsync(item => database.TreatmentItems.Any(treatment => treatment.Id == item.TreatmentItemId &&
                treatment.Plan.PatientId == id && treatment.Status != TreatmentStatus.Completed &&
                treatment.Status != TreatmentStatus.Cancelled && treatment.Status != TreatmentStatus.Declined), token);

        var age = today.Year - patient.BirthDate.Year - (today < patient.BirthDate.AddYears(today.Year - patient.BirthDate.Year) ? 1 : 0);
        return Results.Ok(new PatientSummary(patient.Id, $"{patient.FirstName} {patient.LastName}", age, null, alertCount, alertTexts,
            next is null ? null : new SummaryVisit(next.Id, next.ScheduledStart, next.Type, next.Provider),
            last is null ? null : new SummaryVisit(last.Id, last.ScheduledStart, last.Type, last.Provider),
            balance, insurance, recall?.DueOn.ToString("yyyy-MM-dd"), recallStatus, open.Count, Money(open.Sum()), cases));
    }

    private static async Task<IResult> MyDayAsync(HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var staffId = DentalPMS.Api.Shared.ApiProblem.ActorId(context);
        var (today, zone) = await AccountEndpoints.TodayAsync(database, clock, token);
        var start = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(today.ToDateTime(TimeOnly.MinValue))).ToUniversalTime();
        var end = start.AddDays(1);
        var providerId = StaffRoles.IsTreating(context.User)
            ? await database.Providers.Where(item => item.StaffId == staffId && item.Active).Select(item => (Guid?)item.Id)
                .FirstOrDefaultAsync(token)
            : null;
        var name = await database.Staff.Where(item => item.Id == staffId).Select(item => item.Name).SingleAsync(token);
        var hour = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).Hour;
        var greeting = $"Good {(hour < 12 ? "morning" : hour < 17 ? "afternoon" : "evening")}, {name}";

        var alertCounts = database.MedicalHistory.Where(item => item.Active &&
            (item.Type == MedicalHistoryType.Alert || item.Type == MedicalHistoryType.Allergy) &&
            !database.MedicalHistory.Any(next => next.SupersedesId == item.Id));
        var visitQuery = from visit in database.Appointments.AsNoTracking()
                         join patient in database.Patients on visit.PatientId equals patient.Id
                         join type in database.AppointmentTypes on visit.AppointmentTypeId equals type.Id
                         join doctor in database.Providers on visit.ProviderId equals doctor.Id
                         join room in database.Operatories on visit.OperatoryId equals room.Id
                         where visit.ScheduledStart >= start && visit.ScheduledStart < end &&
                               visit.Status != AppointmentStatus.Cancelled
                         select new
                         {
                             visit.Id,
                             visit.PatientId,
                             PatientName = patient.FirstName + " " + patient.LastName,
                             visit.ScheduledStart,
                             visit.ScheduledEnd,
                             visit.Status,
                             visit.ProviderId,
                             visit.ExamProviderId,
                             Type = type.Name,
                             Provider = doctor.DisplayName,
                             Room = room.Name,
                             Alerts = alertCounts.Count(item => item.PatientId == visit.PatientId)
                         };
        if (providerId is Guid mine) visitQuery = visitQuery.Where(item => item.ProviderId == mine || item.ExamProviderId == mine);
        var visits = await visitQuery.OrderBy(item => item.ScheduledStart).ToListAsync(token);

        var tasks = new List<MyDayTask>();
        foreach (var visit in visits)
        {
            if (visit.Status == AppointmentStatus.CheckedIn && providerId is not null)
                tasks.Add(new("waiting", $"{visit.PatientName} is waiting", $"Checked in for {visit.Type} in {visit.Room}",
                    $"/patients/{visit.PatientId}", 1));
            if (visit.Status == AppointmentStatus.Completed && providerId is null)
                tasks.Add(new("checkout", $"Check out {visit.PatientName}", $"{visit.Type} with {visit.Provider} is finished",
                    $"/appointments/{visit.Id}/checkout", 1));
        }

        if (providerId is Guid provider)
        {
            var unsigned = await (from note in database.VisitNotes.AsNoTracking()
                                  join patient in database.Patients on note.PatientId equals patient.Id
                                  where note.AuthorId == staffId && note.SignedAt == null
                                  select new { note.AppointmentId, note.PatientId, Name = patient.FirstName + " " + patient.LastName })
                .Take(20).ToListAsync(token);
            tasks.AddRange(unsigned.Select(note => new MyDayTask("note", $"Sign the note for {note.Name}",
                "Unsigned notes cannot be billed or shared", $"/patients/{note.PatientId}", 2)));
            var reviews = await (from requirement in database.FabricationRequirements.AsNoTracking()
                                 join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                                 join patient in database.Patients on item.Plan.PatientId equals patient.Id
                                 where requirement.Design == DesignStatus.Review && item.Plan.ProviderId == provider
                                 select new { patient.Id, Name = patient.FirstName + " " + patient.LastName })
                .Take(20).ToListAsync(token);
            tasks.AddRange(reviews.Select(item => new MyDayTask("design", $"Approve the design for {item.Name}",
                "The print cannot start until a dentist approves it", "/production", 2)));
        }

        var forms = await (from submission in database.IntakeSubmissions.AsNoTracking()
                           join patient in database.Patients on submission.PatientId equals patient.Id
                           where submission.Status == "Pending"
                           orderby submission.SubmittedAt
                           select new { patient.Id, Name = patient.FirstName + " " + patient.LastName }).Take(10).ToListAsync(token);
        tasks.AddRange(forms.Select(item => new MyDayTask("intake", $"Review {item.Name}'s intake form",
            providerId is null ? "Accept their contact details; a dentist accepts health history" : "Accept their health history",
            $"/patients/{item.Id}", 2)));

        if (Permissions.Matrix.Single(item => item.Name == Permissions.RecordPayments).Roles.Any(context.User.IsInRole))
        {
            var claimCounts = await database.InsuranceClaims.AsNoTracking()
                .Where(item => item.Status == Claims.ClaimStatus.Draft || item.Status == Claims.ClaimStatus.NeedsReview)
                .GroupBy(item => item.Status).Select(group => new { group.Key, Count = group.Count() }).ToListAsync(token);
            var review = claimCounts.FirstOrDefault(item => item.Key == Claims.ClaimStatus.NeedsReview)?.Count ?? 0;
            var drafts = claimCounts.FirstOrDefault(item => item.Key == Claims.ClaimStatus.Draft)?.Count ?? 0;
            if (review > 0)
                tasks.Add(new("claims", $"{review} insurance payment{(review == 1 ? "" : "s")} to review",
                    "The payer paid differently from the estimate", "/claims", 1));
            if (drafts > 0)
                tasks.Add(new("claims", $"{drafts} claim{(drafts == 1 ? "" : "s")} waiting to send", "Check and send the batch", "/claims", 2));
            var since = clock.GetUtcNow().AddDays(-3);
            var inactive = await database.EligibilityChecks.AsNoTracking().Where(item => item.CheckedAt >= since)
                .GroupBy(item => item.CoverageId).Select(group => group.OrderByDescending(item => item.CheckedAt).First())
                .CountAsync(item => !item.Active, token);
            if (inactive > 0)
                tasks.Add(new("eligibility", $"{inactive} upcoming patient{(inactive == 1 ? "" : "s")} with an insurance problem",
                    "Eligibility check failed before the visit", "/claims", 1));
        }

        var failed = await database.PrintJobs.AsNoTracking()
            .Where(job => job.Status == PrintJobStatus.Failed && !database.PrintJobs.Any(other =>
                other.FabricationRequirementId == job.FabricationRequirementId && other.AttemptNumber > job.AttemptNumber))
            .CountAsync(token);
        var agentNow = clock.GetUtcNow();
        var recovery = await database.AgentProposals.AsNoTracking().CountAsync(item => item.Kind == Agents.ProposalKind.ProductionRecovery &&
            item.Status == Agents.ProposalStatus.Open && item.ExpiresAt > agentNow, token);
        if (recovery > 0)
            tasks.Add(new("suggestion", recovery == 1 ? "A recovery plan for a failed print is ready" : $"{recovery} recovery plans are ready",
                "Review the suggested reprint and fitting, then apply it", "/production", 0));
        else if (failed > 0)
            tasks.Add(new("print", failed == 1 ? "A print failed" : $"{failed} prints failed",
                "Reprint or reschedule before the patient's visit", "/production", 0));

        if (providerId is null && Permissions.Matrix.Single(item => item.Name == Permissions.ManageAppointments).Roles
                .Any(context.User.IsInRole))
        {
            var overdue = await database.PatientRecalls.AsNoTracking().CountAsync(item => !item.Paused && item.DueOn < today &&
                database.Patients.Any(patient => patient.Id == item.PatientId && patient.Active) &&
                !database.Appointments.Any(visit => visit.PatientId == item.PatientId && visit.ScheduledStart >= start &&
                    visit.Status == AppointmentStatus.Scheduled), token);
            if (overdue > 0)
                tasks.Add(new("recall", $"{overdue} patients are overdue for recall", "None of them has a visit booked", "/recall", 3));
            var changes = await database.AgentProposals.AsNoTracking().Where(item => item.Kind == Agents.ProposalKind.ScheduleChange &&
                item.Status == Agents.ProposalStatus.Open && item.ExpiresAt > agentNow).Select(item => item.PatientId).ToListAsync(token);
            if (changes.Count > 0)
                tasks.Add(new("suggestion", changes.Count == 1 ? "A schedule change from a patient's text is ready" :
                    $"{changes.Count} schedule changes from patients' texts are ready", "Check the suggested time and apply it with one click",
                    changes.Count == 1 ? $"/messages?patient={changes[0]}" : "/messages", 1));
            var unread = await database.PatientMessages.AsNoTracking().Where(item =>
                    item.Direction == Messaging.MessageDirection.Inbound && item.ReadAt == null)
                .Select(item => item.PatientId).Distinct().CountAsync(token);
            if (unread > 0)
                tasks.Add(new("message", unread == 1 ? "A patient is waiting for a reply" : $"{unread} patients are waiting for a reply",
                    "Their texts need a person", "/messages", 1));
            var now = clock.GetUtcNow();
            var unconfirmed = await database.Appointments.AsNoTracking().CountAsync(item =>
                item.Status == AppointmentStatus.Scheduled && item.ConfirmedAt == null && item.ScheduledStart > now &&
                item.ScheduledStart <= now.AddDays(2), token);
            if (unconfirmed > 0)
                tasks.Add(new("confirm", $"{unconfirmed} visits in the next two days are not confirmed",
                    "Call the ones the reminder did not reach", "/messages", 3));
        }

        return Results.Ok(new MyDay(today, greeting, providerId is not null,
            visits.Select(item => new MyDayVisit(item.Id, item.PatientId, item.PatientName, item.ScheduledStart, item.ScheduledEnd,
                item.Status.ToString(), item.Type, item.Provider, item.Room, item.Alerts,
                providerId is not null && item.ExamProviderId == providerId)).ToList(),
            tasks.OrderBy(item => item.Priority).ToList()));
    }

    private static string Money(decimal value) => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
