using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Claims;
using DentalPMS.Api.Features.Labs;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Reports;

/// <summary>A day marked closed, with the totals as they stood and how many items were still open.</summary>
public sealed class DayClose
{
    public Guid Id { get; init; }
    public DateOnly Day { get; init; }
    public decimal Production { get; init; }
    public decimal Collections { get; init; }
    public decimal Adjustments { get; init; }
    public int OpenItems { get; init; }
    public string? Note { get; init; }
    public Guid ClosedById { get; init; }
    public DateTimeOffset ClosedAt { get; init; }
}

/// <summary>Something that needs a person: what it is, who it's about, and where to fix it.</summary>
public sealed record AttentionItem(string Kind, bool Blocking, string Title, string Detail, Guid? PatientId, string? PatientName,
    string ActionLabel, string ActionLink);

public sealed record DayTotals(decimal Production, decimal Collections, decimal Adjustments, int VisitsSeen,
    IReadOnlyDictionary<string, decimal> CollectionsByMethod);

public sealed record CloseDayResponse(DateOnly Day, DayTotals Totals, IReadOnlyList<AttentionItem> Items, DayCloseInfo? Closed);
public sealed record DayCloseInfo(DateTimeOffset ClosedAt, string ClosedBy, int OpenItems, string? Note, DayTotals Totals);
public sealed record CloseDayRequest(string Day, string? Note, bool AcknowledgeOpenItems);

public sealed record FollowUpList(string Key, string Title, string Why, int Count, decimal? Amount, IReadOnlyList<AttentionItem> Rows);

internal static class DailyOperationsEndpoints
{
    public static void MapDailyOperations(this RouteGroupBuilder api)
    {
        var close = api.MapGroup("").RequireAuthorization("RecordPayments").WithTags("Close the day");
        close.MapGet("/close-day", GetAsync);
        close.MapPost("/close-day", CloseAsync);
        api.MapGroup("").RequireAuthorization("ViewReports").WithTags("Reports").MapGet("/reports/follow-up", FollowUpAsync);
    }

    private static async Task<(DateOnly Day, DateTimeOffset DayStart, DateTimeOffset Until, TimeZoneInfo Zone)?> DayAsync(
        PmsDbContext database, string? day, TimeProvider clock, CancellationToken token)
    {
        var zone = await LabCaseEndpoints.ZoneAsync(database, token);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
        DateOnly chosen;
        if (string.IsNullOrWhiteSpace(day)) chosen = today;
        else if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", out chosen) || chosen > today) return null;
        var start = chosen.ToDateTime(TimeOnly.MinValue);
        var end = chosen.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return (chosen, new DateTimeOffset(start, zone.GetUtcOffset(start)).ToUniversalTime(),
            new DateTimeOffset(end, zone.GetUtcOffset(end)).ToUniversalTime(), zone);
    }

    private static async Task<IResult> GetAsync(HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token,
        string? day = null)
    {
        if (await DayAsync(database, day, clock, token) is not { } window)
            return ApiProblem.Invalid(context, "Choose today or an earlier day, as YYYY-MM-DD.");
        var totals = await TotalsAsync(database, window.DayStart, window.Until, token);
        var items = await AttentionAsync(database, window.DayStart, window.Until, clock.GetUtcNow(), token);
        var closed = await (from item in database.DayCloses.AsNoTracking()
                            join staff in database.Staff on item.ClosedById equals staff.Id
                            where item.Day == window.Day
                            select new DayCloseInfo(item.ClosedAt, staff.Name, item.OpenItems, item.Note,
                                new DayTotals(item.Production, item.Collections, item.Adjustments, 0, new Dictionary<string, decimal>())))
            .SingleOrDefaultAsync(token);
        return Results.Ok(new CloseDayResponse(window.Day, totals, items, closed));
    }

    private static async Task<IResult> CloseAsync(CloseDayRequest request, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        if (await DayAsync(database, request.Day, clock, token) is not { } window)
            return ApiProblem.Invalid(context, "Choose today or an earlier day, as YYYY-MM-DD.");
        if (request.Note is { Length: > 500 }) return ApiProblem.Invalid(context, "Keep the note under 500 characters.");
        if (await database.DayCloses.AnyAsync(item => item.Day == window.Day, token))
            return ApiProblem.Result(context, 409, "This day is already closed.", "DAY_ALREADY_CLOSED");
        var now = clock.GetUtcNow();
        var items = await AttentionAsync(database, window.DayStart, window.Until, now, token);
        var blocking = items.Count(item => item.Blocking);
        // Open items don't stop the close, but someone has to say they've seen them, and the note says why.
        if (blocking > 0 && (!request.AcknowledgeOpenItems || string.IsNullOrWhiteSpace(request.Note)))
            return ApiProblem.Result(context, 409,
                $"{blocking} item{(blocking == 1 ? "" : "s")} still need attention. Fix them, or close anyway with a note saying why.",
                "DAY_HAS_OPEN_ITEMS");
        var totals = await TotalsAsync(database, window.DayStart, window.Until, token);
        database.DayCloses.Add(new DayClose
        {
            Id = Guid.NewGuid(),
            Day = window.Day,
            Production = totals.Production,
            Collections = totals.Collections,
            Adjustments = totals.Adjustments,
            OpenItems = blocking,
            Note = FieldValues.TrimmedOrNull(request.Note),
            ClosedById = ApiProblem.ActorId(context),
            ClosedAt = now
        });
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateException)
        {
            // Two people closing at once: the unique day index keeps one.
            return ApiProblem.Result(context, 409, "This day is already closed.", "DAY_ALREADY_CLOSED");
        }

        return await GetAsync(context, database, clock, token, window.Day.ToString("yyyy-MM-dd"));
    }

    private static async Task<DayTotals> TotalsAsync(PmsDbContext database, DateTimeOffset dayStart, DateTimeOffset until, CancellationToken token)
    {
        var entries = await database.LedgerTransactions.AsNoTracking()
            .Where(item => item.TransactionAt >= dayStart && item.TransactionAt < until)
            .Select(item => new
            {
                item.Type,
                item.Amount,
                // A reversal has no method of its own; it comes off the method of the payment it reverses.
                PaymentMethod = item.PaymentMethod ?? database.LedgerTransactions
                    .Where(original => original.Id == item.ReferenceTransactionId).Select(original => original.PaymentMethod).FirstOrDefault()
            }).ToListAsync(token);
        decimal Sum(LedgerKind kind) => entries.Where(item => item.Type == kind).Sum(item => item.Amount);
        var byMethod = entries.Where(item => item.Type is LedgerKind.Payment or LedgerKind.PaymentReversal)
            .GroupBy(item => (item.PaymentMethod ?? PaymentMethod.Other).ToString())
            .ToDictionary(group => group.Key,
                group => group.Sum(item => item.Type == LedgerKind.Payment ? item.Amount : -item.Amount));
        var seen = await database.Appointments.CountAsync(item => item.ScheduledStart >= dayStart && item.ScheduledStart < until &&
                                                                  (item.Status == AppointmentStatus.CheckedOut ||
                                                                   item.Status == AppointmentStatus.Completed), token);
        return new DayTotals(Sum(LedgerKind.ProcedureCharge), Sum(LedgerKind.Payment) - Sum(LedgerKind.PaymentReversal),
            Sum(LedgerKind.CreditAdjustment) - Sum(LedgerKind.DebitAdjustment), seen, byMethod);
    }

    /// <summary>
    /// Only what needs a person. Blocking items belong to the day being closed (open visits, unsigned notes, claims not
    /// sent); the rest is about tomorrow (unconfirmed visits, lab work not back) and doesn't stop the close.
    /// </summary>
    internal static async Task<List<AttentionItem>> AttentionAsync(PmsDbContext database, DateTimeOffset dayStart, DateTimeOffset until,
        DateTimeOffset now, CancellationToken token)
    {
        var items = new List<AttentionItem>();
        var visits = await (from visit in database.Appointments.AsNoTracking()
                            join patient in database.Patients on visit.PatientId equals patient.Id
                            join type in database.AppointmentTypes on visit.AppointmentTypeId equals type.Id
                            where visit.ScheduledStart >= dayStart && visit.ScheduledStart < until
                            select new
                            {
                                visit.Id,
                                visit.PatientId,
                                Name = patient.FirstName + " " + patient.LastName,
                                visit.Status,
                                visit.ScheduledStart,
                                visit.ScheduledEnd,
                                Type = type.Name,
                                Note = database.VisitNotes.Where(note => note.AppointmentId == visit.Id)
                                    .Select(note => new { note.SignedAt }).FirstOrDefault()
                            }).OrderBy(item => item.ScheduledStart).ToListAsync(token);
        string Link(Guid visit, DateTimeOffset start) => $"/schedule?date={start:yyyy-MM-dd}&visit={visit}";
        foreach (var visit in visits)
        {
            if (visit.Status is AppointmentStatus.CheckedIn or AppointmentStatus.InTreatment or AppointmentStatus.Completed)
                items.Add(new AttentionItem("visit-open", true, "Visit not checked out",
                    $"{visit.Type} is still {Words(visit.Status)}.", visit.PatientId, visit.Name, "Open visit", Link(visit.Id, visit.ScheduledStart)));
            else if (visit.Status == AppointmentStatus.Scheduled && visit.ScheduledEnd < now)
                items.Add(new AttentionItem("visit-unmarked", true, "Visit never marked",
                    $"{visit.Type} is still scheduled. Check the patient in or mark a no-show.", visit.PatientId, visit.Name, "Open visit",
                    Link(visit.Id, visit.ScheduledStart)));

            var treated = visit.Status is AppointmentStatus.InTreatment or AppointmentStatus.Completed or AppointmentStatus.CheckedOut;
            if (treated && visit.Note?.SignedAt is null)
                items.Add(new AttentionItem("note-unsigned", true, visit.Note is null ? "No visit note" : "Visit note not signed",
                    $"{visit.Type} needs a signed note.", visit.PatientId, visit.Name, "Open notes",
                    $"/patients/{visit.PatientId}?tab=notes&visit={visit.Id}"));
        }

        var drafts = await (from claim in database.InsuranceClaims.AsNoTracking()
                            join patient in database.Patients on claim.PatientId equals patient.Id
                            where claim.Status == ClaimStatus.Draft && claim.CreatedAt < until && !claim.Predetermination
                            orderby claim.CreatedAt
                            select new { claim.Number, claim.PatientId, Name = patient.FirstName + " " + patient.LastName })
            .Take(50).ToListAsync(token);
        items.AddRange(drafts.Select(claim => new AttentionItem("claim-draft", true, "Claim not sent",
            $"Claim {claim.Number} is still a draft.", claim.PatientId, claim.Name, "Open claims", "/billing?tab=claims")));

        var declined = await (from payment in database.CardPayments.AsNoTracking()
                              join patient in database.Patients on payment.PatientId equals patient.Id
                              where payment.Status == "Declined" && payment.CreatedAt >= dayStart && payment.CreatedAt < until
                              select new { payment.PatientId, payment.Amount, Name = patient.FirstName + " " + patient.LastName })
            .ToListAsync(token);
        items.AddRange(declined.Select(payment => new AttentionItem("card-declined", false, "Card declined",
            $"A {payment.Amount:C} card payment was declined; the balance is still owed.", payment.PatientId, payment.Name,
            "Open billing", $"/patients/{payment.PatientId}?tab=billing")));

        // Tomorrow, for the people opening up.
        var tomorrowEnd = until.AddDays(1);
        var unconfirmed = await (from visit in database.Appointments.AsNoTracking()
                                 join patient in database.Patients on visit.PatientId equals patient.Id
                                 where visit.ScheduledStart >= until && visit.ScheduledStart < tomorrowEnd &&
                                       visit.Status == AppointmentStatus.Scheduled && visit.ConfirmedAt == null
                                 orderby visit.ScheduledStart
                                 select new { visit.Id, visit.PatientId, visit.ScheduledStart, Name = patient.FirstName + " " + patient.LastName })
            .ToListAsync(token);
        items.AddRange(unconfirmed.Select(visit => new AttentionItem("tomorrow-unconfirmed", false, "Tomorrow, not confirmed",
            "The patient hasn't confirmed tomorrow's visit.", visit.PatientId, visit.Name, "Open visit", Link(visit.Id, visit.ScheduledStart))));

        var labs = await LabCaseEndpoints.ProjectAsync(database, database.LabCases.AsNoTracking().Where(item =>
            item.Status == LabCaseStatus.ToSend || item.Status == LabCaseStatus.Sent), now, token);
        items.AddRange(labs.Where(item => item.Risk is not null || (item.Status == LabCaseStatus.Sent && item.DueBack < tomorrowEnd))
            .Select(item => new AttentionItem("lab-risk", false, "Lab case", item.Risk ?? $"{item.Description} is due back from {item.LabName}.",
                item.PatientId, item.PatientName, "Open production", "/production")));
        return items;
    }

    private static string Words(AppointmentStatus status) => status switch
    {
        AppointmentStatus.CheckedIn => "checked in",
        AppointmentStatus.InTreatment => "in treatment",
        AppointmentStatus.Completed => "completed but not checked out",
        _ => status.ToString().ToLowerInvariant()
    };

    /// <summary>
    /// The lists behind the numbers: each row is a patient and the thing to do next. Accepted treatment not booked,
    /// patient balances over 90 days, claims unanswered for 30 days, no-shows not rebooked, unsigned notes, lab risks.
    /// </summary>
    private static async Task<IResult> FollowUpAsync(PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var lists = new List<FollowUpList>();

        var accepted = await (from item in database.TreatmentItems.AsNoTracking()
                              join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                              join patient in database.Patients on plan.PatientId equals patient.Id
                              where item.Status == TreatmentStatus.Accepted && patient.Active
                              orderby item.QuotedFee descending
                              select new { patient.Id, Name = patient.FirstName + " " + patient.LastName, item.ProcedureName, item.ToothNumber, item.QuotedFee })
            .ToListAsync(token);
        lists.Add(new FollowUpList("accepted-unbooked", "Accepted treatment not booked",
            "The patient said yes but nothing is on the schedule.", accepted.Count, accepted.Sum(item => item.QuotedFee),
            accepted.Take(50).Select(item => new AttentionItem("accepted-unbooked", false, item.ProcedureName,
                $"{(item.ToothNumber is int tooth ? $"Tooth {tooth} · " : "")}{item.QuotedFee:C}", item.Id, item.Name, "Book",
                "/schedule?panel=treatment")).ToList()));

        var (today, zone) = await AccountEndpoints.TodayAsync(database, clock, token);
        var entries = await database.LedgerTransactions.AsNoTracking().Select(item => new
        {
            item.PatientId,
            Entry = new AccountEntry(item.Id, item.Type, item.Amount,
                database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount)
                    .FirstOrDefault() ?? item.InsuranceEstimate, item.PaymentMethod, item.ReferenceTransactionId, item.TransactionAt)
        }).ToListAsync(token);
        var byPatient = entries.ToLookup(item => item.PatientId, item => item.Entry);
        var patients = await database.Patients.AsNoTracking().Select(item => new { item.Id, item.FirstName, item.LastName, item.GuarantorId })
            .ToListAsync(token);
        var overdue = patients.GroupBy(item => item.GuarantorId ?? item.Id).Select(group =>
            {
                var summary = group.Aggregate(AccountSummary.Empty, (total, member) =>
                    total.Plus(AccountMath.Summarize(byPatient[member.Id].ToList(), today, zone)));
                var head = patients.Single(item => item.Id == group.Key);
                return new { group.Key, Name = $"{head.FirstName} {head.LastName}", summary.Over90, summary.PatientPortion };
            }).Where(item => item.Over90 > 0 && item.PatientPortion > 0).OrderByDescending(item => item.Over90).ToList();
        lists.Add(new FollowUpList("balance-90", "Patient balances over 90 days", "Owed by the patient for more than three months.",
            overdue.Count, overdue.Sum(item => item.Over90), overdue.Take(50).Select(item => new AttentionItem("balance-90", false,
                $"{item.Over90:C} over 90 days", $"{item.PatientPortion:C} owed in all.", item.Key, item.Name, "Open billing",
                $"/patients/{item.Key}?tab=billing")).ToList()));

        var stale = now.AddDays(-30);
        var claims = await (from claim in database.InsuranceClaims.AsNoTracking()
                            join patient in database.Patients on claim.PatientId equals patient.Id
                            where claim.Status == ClaimStatus.Sent && claim.SentAt < stale
                            orderby claim.SentAt
                            select new
                            {
                                claim.Number,
                                claim.SentAt,
                                claim.PatientId,
                                Name = patient.FirstName + " " + patient.LastName,
                                Total = claim.Lines.Sum(line => line.Fee)
                            })
            .ToListAsync(token);
        lists.Add(new FollowUpList("claims-30", "Claims unanswered for 30 days", "Sent, but the payer hasn't replied.", claims.Count,
            claims.Sum(item => item.Total), claims.Take(50).Select(item => new AttentionItem("claims-30", false, $"Claim {item.Number}",
                $"Sent {item.SentAt:MMM d} · {item.Total:C}", item.PatientId, item.Name, "Open claims", "/billing?tab=claims")).ToList()));

        var since = now.AddDays(-60);
        var noShows = await (from visit in database.Appointments.AsNoTracking()
                             join patient in database.Patients on visit.PatientId equals patient.Id
                             where visit.Status == AppointmentStatus.NoShow && visit.ScheduledStart >= since && patient.Active &&
                                   !database.Appointments.Any(later => later.PatientId == visit.PatientId &&
                                                                       later.ScheduledStart > visit.ScheduledStart &&
                                                                       later.Status != AppointmentStatus.Cancelled &&
                                                                       later.Status != AppointmentStatus.NoShow)
                             orderby visit.ScheduledStart descending
                             select new { visit.PatientId, visit.ScheduledStart, Name = patient.FirstName + " " + patient.LastName })
            .ToListAsync(token);
        var missed = noShows.DistinctBy(item => item.PatientId).ToList();
        lists.Add(new FollowUpList("no-show", "No-shows not rebooked", "Missed a visit in the last 60 days and has nothing booked since.",
            missed.Count, null, missed.Take(50).Select(item => new AttentionItem("no-show", false, "Missed visit",
                $"No-show on {item.ScheduledStart:MMM d}.", item.PatientId, item.Name, "Book",
                $"/schedule?patient={item.PatientId}")).ToList()));

        var unsigned = await (from note in database.VisitNotes.AsNoTracking()
                              join visit in database.Appointments on note.AppointmentId equals visit.Id
                              join patient in database.Patients on note.PatientId equals patient.Id
                              where note.SignedAt == null && visit.ScheduledStart < now.AddDays(-1)
                              orderby visit.ScheduledStart
                              select new { note.PatientId, visit.Id, visit.ScheduledStart, Name = patient.FirstName + " " + patient.LastName })
            .ToListAsync(token);
        lists.Add(new FollowUpList("notes-unsigned", "Unsigned visit notes", "Drafts older than a day.", unsigned.Count, null,
            unsigned.Take(50).Select(item => new AttentionItem("notes-unsigned", false, "Draft note", $"Visit on {item.ScheduledStart:MMM d}.",
                item.PatientId, item.Name, "Open notes", $"/patients/{item.PatientId}?tab=notes&visit={item.Id}")).ToList()));

        var labs = (await LabCaseEndpoints.ProjectAsync(database, database.LabCases.AsNoTracking().Where(item =>
            item.Status == LabCaseStatus.ToSend || item.Status == LabCaseStatus.Sent), now, token)).Where(item => item.Risk is not null).ToList();
        lists.Add(new FollowUpList("lab-risk", "Lab cases at risk", "Overdue, not sent, or due back too close to the fitting.", labs.Count,
            null, labs.Select(item => new AttentionItem("lab-risk", false, item.Description, item.Risk!, item.PatientId, item.PatientName,
                "Open production", "/production")).ToList()));
        return Results.Ok(lists);
    }
}

internal static class DayCloseMapping
{
    public static void MapDayClose(this ModelBuilder builder)
    {
        builder.Entity<DayClose>(entity =>
        {
            entity.ToTable("day_close");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Day).HasColumnName("day");
            entity.Property(item => item.Production).HasColumnName("production").HasPrecision(12, 2);
            entity.Property(item => item.Collections).HasColumnName("collections").HasPrecision(12, 2);
            entity.Property(item => item.Adjustments).HasColumnName("adjustments").HasPrecision(12, 2);
            entity.Property(item => item.OpenItems).HasColumnName("open_items");
            entity.Property(item => item.Note).HasColumnName("note").HasMaxLength(500);
            entity.Property(item => item.ClosedById).HasColumnName("closed_by_id");
            entity.Property(item => item.ClosedAt).HasColumnName("closed_at");
            entity.HasIndex(item => item.Day).IsUnique();
            entity.HasOne<Auth.StaffMember>().WithMany().HasForeignKey(item => item.ClosedById).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
