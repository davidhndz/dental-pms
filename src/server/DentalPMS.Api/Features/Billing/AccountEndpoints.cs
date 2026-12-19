using System.Globalization;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Billing;

/// <summary>
/// An in-house payment plan: the patient's share split into monthly installments, with no interest and no lender.
/// The charges themselves are on the ledger; the plan says when the patient will pay them.
/// </summary>
public sealed class PaymentPlan
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public required string Description { get; init; }
    public decimal Total { get; init; }
    public int Months { get; init; }
    public DateOnly FirstDue { get; init; }
    public Guid? PresentationId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid CreatedById { get; init; }
    public DateTimeOffset? CancelledAt { get; set; }
}

internal static class PaymentPlanMapping
{
    public static void MapPaymentPlans(this ModelBuilder builder)
    {
        builder.Entity<PaymentPlan>(entity =>
        {
            entity.ToTable("payment_plan", table =>
            {
                table.HasCheckConstraint("ck_payment_plan_total", "total > 0");
                table.HasCheckConstraint("ck_payment_plan_months", "months BETWEEN 1 AND 60");
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.Description).HasColumnName("description").HasMaxLength(240);
            entity.Property(item => item.Total).HasColumnName("total").HasPrecision(12, 2);
            entity.Property(item => item.Months).HasColumnName("months");
            entity.Property(item => item.FirstDue).HasColumnName("first_due");
            entity.Property(item => item.PresentationId).HasColumnName("presentation_id");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.Property(item => item.CreatedById).HasColumnName("created_by_id");
            entity.Property(item => item.CancelledAt).HasColumnName("cancelled_at");
            entity.HasIndex(item => item.PatientId);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed record AgingResponse(string Balance, string InsurancePending, string PatientPortion, string Current,
    string Days31To60, string Days61To90, string Over90);
public sealed record InstallmentResponse(int Number, DateOnly Due, string Amount, string Paid, string Status);
public sealed record PaymentPlanResponse(Guid Id, Guid PatientId, string PatientName, string Description, string Total,
    string Paid, int Months, DateOnly FirstDue, bool Cancelled, IReadOnlyList<InstallmentResponse> Installments);
public sealed record FamilyMemberResponse(Guid Id, string Name, DateOnly BirthDate, bool Guarantor, bool Active, AgingResponse Account);
public sealed record FamilyResponse(Guid GuarantorId, string GuarantorName, IReadOnlyList<FamilyMemberResponse> Members,
    AgingResponse Account, IReadOnlyList<PaymentPlanResponse> Plans);
public sealed record GuarantorRequest(Guid? GuarantorId);
public sealed record PaymentPlanRequest(string Amount, int Months, DateOnly? FirstDue, string Description);
public sealed record StatementLine(DateTimeOffset At, string Patient, string Description, string Amount);
public sealed record StatementResponse(string PracticeName, string? PracticePhone, string? PracticeEmail, DateOnly StatementDate,
    string GuarantorName, string? GuarantorPhone, IReadOnlyList<FamilyMemberResponse> Members, IReadOnlyList<StatementLine> Activity,
    AgingResponse Account, string AmountDue, IReadOnlyList<InstallmentResponse> UpcomingInstallments);
public sealed record AgingAccount(Guid GuarantorId, string GuarantorName, int Members, AgingResponse Account);
public sealed record PracticeAging(AgingResponse Totals, IReadOnlyList<AgingAccount> Accounts);

internal static class AccountEndpoints
{
    public static void MapAccountEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("RecordPayments").WithTags("Billing");
        group.MapGet("/patients/{id:guid}/family", FamilyAsync);
        group.MapPut("/patients/{id:guid}/guarantor", SetGuarantorAsync);
        group.MapGet("/patients/{id:guid}/statement", StatementAsync);
        group.MapGet("/patients/{id:guid}/payment-plans", PlansAsync);
        group.MapPost("/patients/{id:guid}/payment-plans", CreatePlanAsync);
        group.MapPost("/payment-plans/{id:guid}/cancel", CancelPlanAsync);
        group.MapGet("/billing/aging", AgingAsync);
    }

    // ---- Families ------------------------------------------------------------------------------------------------------

    private static async Task<IResult> FamilyAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var family = await FamilyOfAsync(database, id, token);
        if (family is null) return Results.NotFound();
        var (today, zone) = await TodayAsync(database, clock, token);
        var members = await MembersAsync(database, family.Value.Members, today, zone, token);
        var plans = await PlanResponsesAsync(database, family.Value.Members.Select(item => item.Id).ToArray(), today, token);
        return Results.Ok(new FamilyResponse(family.Value.Guarantor.Id, Name(family.Value.Guarantor), members.Responses,
            Aging(members.Total), plans));
    }

    private static async Task<IResult> SetGuarantorAsync(Guid id, GuarantorRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var patient = await database.Patients.SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        if (request.GuarantorId is Guid guarantorId)
        {
            var guarantor = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == guarantorId, token);
            if (guarantorId == id || guarantor is null || !guarantor.Active)
                return ApiProblem.Invalid(context, "Choose another active patient as the guarantor.");
            // One level only: the guarantor pays for themselves, and someone who pays for others has no guarantor.
            if (guarantor.GuarantorId is not null)
                return ApiProblem.Invalid(context, $"{Name(guarantor)} has a guarantor of their own; choose that person instead.");
            if (await database.Patients.AnyAsync(item => item.GuarantorId == id, token))
                return ApiProblem.Invalid(context, "This patient is the guarantor for other family members; move them first.");
        }

        patient.GuarantorId = request.GuarantorId;
        patient.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(token);
        return await FamilyAsync(id, database, clock, token);
    }

    // ---- Statement -----------------------------------------------------------------------------------------------------

    private static async Task<IResult> StatementAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var family = await FamilyOfAsync(database, id, token);
        if (family is null) return Results.NotFound();
        var (today, zone) = await TodayAsync(database, clock, token);
        var practice = await database.Practice.AsNoTracking().SingleAsync(token);
        var ids = family.Value.Members.Select(item => item.Id).ToArray();
        var names = family.Value.Members.ToDictionary(item => item.Id, Name);
        var members = await MembersAsync(database, family.Value.Members, today, zone, token);
        var since = clock.GetUtcNow().AddDays(-90);
        var activity = await database.LedgerTransactions.AsNoTracking()
            .Where(item => ids.Contains(item.PatientId) && item.TransactionAt >= since)
            .OrderBy(item => item.TransactionAt).ThenBy(item => item.RecordedAt)
            .Select(item => new { item.PatientId, item.TransactionAt, item.Description, item.Type, item.Amount, item.PaymentMethod })
            .ToListAsync(token);
        var plans = await PlanResponsesAsync(database, ids, today, token);
        var upcoming = plans.Where(plan => !plan.Cancelled).SelectMany(plan => plan.Installments)
            .Where(item => item.Status != "Paid" && item.Due <= today.AddDays(30)).OrderBy(item => item.Due).ToList();
        var guarantor = family.Value.Guarantor;
        return Results.Ok(new StatementResponse(practice.Name, practice.Phone, practice.Email, today, Name(guarantor),
            guarantor.Phone, members.Responses,
            activity.Select(item => new StatementLine(item.TransactionAt, names[item.PatientId],
                item.Type == LedgerKind.Payment ? $"Payment ({item.PaymentMethod})" : item.Description,
                Money(AccountMath.Impact(item.Type, item.Amount)))).ToList(),
            Aging(members.Total), Money(Math.Max(0, members.Total.PatientPortion)), upcoming));
    }

    // ---- Payment plans -------------------------------------------------------------------------------------------------

    private static async Task<IResult> PlansAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var (today, _) = await TodayAsync(database, clock, token);
        return Results.Ok(await PlanResponsesAsync(database, [id], today, token));
    }

    private static async Task<IResult> CreatePlanAsync(Guid id, PaymentPlanRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (!decimal.TryParse(request.Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
            amount <= 0 || amount > 1_000_000 || decimal.Round(amount, 2) != amount || request.Months is < 1 or > 60 ||
            !FieldValues.Required(request.Description, 240))
            return ApiProblem.Invalid(context, "Enter a positive amount, 1 to 60 months, and what the plan is for.");
        if (!await database.Patients.AnyAsync(item => item.Id == id && item.Active, token)) return Results.NotFound();

        var (today, _) = await TodayAsync(database, clock, token);
        var plan = Create(id, request.Description.Trim(), amount, request.Months, request.FirstDue ?? today, null,
            ApiProblem.ActorId(context), clock.GetUtcNow());
        if (plan.FirstDue < today.AddDays(-31))
            return ApiProblem.Invalid(context, "The first payment cannot be more than a month ago.");
        database.PaymentPlans.Add(plan);
        await database.SaveChangesAsync(token);
        return Results.Ok((await PlanResponsesAsync(database, [id], today, token)).Single(item => item.Id == plan.Id));
    }

    private static async Task<IResult> CancelPlanAsync(Guid id, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        var plan = await database.PaymentPlans.SingleOrDefaultAsync(item => item.Id == id && item.CancelledAt == null, token);
        if (plan is null) return Results.NotFound();
        plan.CancelledAt = clock.GetUtcNow();
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }

    internal static PaymentPlan Create(Guid patientId, string description, decimal total, int months, DateOnly firstDue,
        Guid? presentationId, Guid actor, DateTimeOffset now) => new()
        {
            Id = Guid.NewGuid(),
            PatientId = patientId,
            Description = description.Length > 240 ? description[..240] : description,
            Total = total,
            Months = months,
            FirstDue = firstDue,
            PresentationId = presentationId,
            CreatedAt = now,
            CreatedById = actor
        };

    /// <summary>
    /// Plans with their installments. Each patient's own payments made since a plan started are applied to their
    /// plans oldest first, then to each plan's installments in order.
    /// </summary>
    private static async Task<IReadOnlyList<PaymentPlanResponse>> PlanResponsesAsync(
        PmsDbContext database, Guid[] patients, DateOnly today, CancellationToken token)
    {
        var plans = await database.PaymentPlans.AsNoTracking().Where(item => patients.Contains(item.PatientId))
            .OrderBy(item => item.CreatedAt).ToListAsync(token);
        if (plans.Count == 0) return [];
        var oldest = plans.Min(item => item.CreatedAt);
        var rows = await database.LedgerTransactions.AsNoTracking()
            .Where(item => patients.Contains(item.PatientId) && item.RecordedAt >= oldest &&
                (item.Type == LedgerKind.Payment || item.Type == LedgerKind.PaymentReversal))
            .Select(item => new { item.Id, item.PatientId, item.Type, item.Amount, item.PaymentMethod, item.ReferenceTransactionId, item.RecordedAt })
            .ToListAsync(token);
        var insurance = rows.Where(item => item.PaymentMethod == PaymentMethod.Insurance).Select(item => item.Id).ToHashSet();
        var names = await database.Patients.AsNoTracking().Where(item => patients.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, Name, token);

        var result = new List<PaymentPlanResponse>();
        foreach (var group in plans.GroupBy(item => item.PatientId))
        {
            var mine = rows.Where(item => item.PatientId == group.Key && !insurance.Contains(item.ReferenceTransactionId ?? item.Id)).ToList();
            var usedFromPayments = 0m;
            foreach (var plan in group)
            {
                var available = mine.Where(item => item.RecordedAt >= plan.CreatedAt)
                    .Sum(item => item.Type == LedgerKind.Payment ? item.Amount : -item.Amount) - usedFromPayments;
                var paid = plan.CancelledAt is null ? Math.Clamp(available, 0, plan.Total) : 0;
                usedFromPayments += paid;
                var schedule = AccountMath.Schedule(plan.Total, plan.Months, plan.FirstDue, paid, today);
                result.Add(new PaymentPlanResponse(plan.Id, plan.PatientId, names.GetValueOrDefault(plan.PatientId, ""),
                    plan.Description, Money(plan.Total), Money(paid), plan.Months, plan.FirstDue, plan.CancelledAt is not null,
                    schedule.Select(item => new InstallmentResponse(item.Number, item.Due, Money(item.Amount), Money(item.Paid),
                        plan.CancelledAt is null ? item.Status : "Cancelled")).ToList()));
            }
        }

        return result.OrderBy(item => item.FirstDue).ToList();
    }

    // ---- Practice aging ------------------------------------------------------------------------------------------------

    private static async Task<IResult> AgingAsync(PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var (today, zone) = await TodayAsync(database, clock, token);
        var entries = await database.LedgerTransactions.AsNoTracking().Select(item => new
        {
            item.PatientId,
            Entry = new AccountEntry(item.Id, item.Type, item.Amount, database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount).FirstOrDefault() ?? item.InsuranceEstimate, item.PaymentMethod,
                item.ReferenceTransactionId, item.TransactionAt)
        }).ToListAsync(token);
        var patients = await database.Patients.AsNoTracking()
            .Select(item => new { item.Id, item.FirstName, item.LastName, item.GuarantorId }).ToListAsync(token);
        var byPatient = entries.ToLookup(item => item.PatientId, item => item.Entry);

        var accounts = patients.GroupBy(item => item.GuarantorId ?? item.Id).Select(group =>
        {
            var summary = group.Aggregate(AccountSummary.Empty, (total, member) =>
                total.Plus(AccountMath.Summarize(byPatient[member.Id].ToList(), today, zone)));
            var guarantor = patients.Single(item => item.Id == group.Key);
            return new { group.Key, Name = $"{guarantor.FirstName} {guarantor.LastName}", Count = group.Count(), Summary = summary };
        }).Where(item => item.Summary.Balance != 0).ToList();
        var totals = accounts.Aggregate(AccountSummary.Empty, (total, item) => total.Plus(item.Summary));
        return Results.Ok(new PracticeAging(Aging(totals), accounts
            .Where(item => item.Summary.PatientPortion > 0)
            .OrderByDescending(item => item.Summary.Over90 + item.Summary.Days61To90).ThenByDescending(item => item.Summary.PatientPortion)
            .Take(25).Select(item => new AgingAccount(item.Key, item.Name, item.Count, Aging(item.Summary))).ToList()));
    }

    // ---- Helpers -------------------------------------------------------------------------------------------------------

    private static async Task<(Patient Guarantor, List<Patient> Members)?> FamilyOfAsync(
        PmsDbContext database, Guid id, CancellationToken token)
    {
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return null;
        var guarantorId = patient.GuarantorId ?? patient.Id;
        var members = await database.Patients.AsNoTracking()
            .Where(item => item.Id == guarantorId || item.GuarantorId == guarantorId)
            .OrderBy(item => item.BirthDate).ToListAsync(token);
        var guarantor = members.Single(item => item.Id == guarantorId);
        return (guarantor, members.OrderByDescending(item => item.Id == guarantorId).ThenBy(item => item.BirthDate).ToList());
    }

    private static async Task<(List<FamilyMemberResponse> Responses, AccountSummary Total)> MembersAsync(
        PmsDbContext database, List<Patient> members, DateOnly today, TimeZoneInfo zone, CancellationToken token)
    {
        var ids = members.Select(item => item.Id).ToArray();
        var entries = (await database.LedgerTransactions.AsNoTracking().Where(item => ids.Contains(item.PatientId))
            .Select(item => new
            {
                item.PatientId,
                Entry = new AccountEntry(item.Id, item.Type, item.Amount, database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount).FirstOrDefault() ?? item.InsuranceEstimate, item.PaymentMethod,
                    item.ReferenceTransactionId, item.TransactionAt)
            }).ToListAsync(token)).ToLookup(item => item.PatientId, item => item.Entry);
        var total = AccountSummary.Empty;
        var responses = new List<FamilyMemberResponse>();
        foreach (var member in members)
        {
            var summary = AccountMath.Summarize(entries[member.Id].ToList(), today, zone);
            total = total.Plus(summary);
            responses.Add(new FamilyMemberResponse(member.Id, Name(member), member.BirthDate, member.GuarantorId is null,
                member.Active, Aging(summary)));
        }

        return (responses, total);
    }

    internal static async Task<(DateOnly Today, TimeZoneInfo Zone)> TodayAsync(PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        return (DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime), zone);
    }

    internal static AgingResponse Aging(AccountSummary item) => new(Money(item.Balance), Money(item.InsurancePending),
        Money(item.PatientPortion), Money(item.Current), Money(item.Days31To60), Money(item.Days61To90), Money(item.Over90));

    private static string Name(Patient patient) => $"{patient.FirstName} {patient.LastName}";

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
