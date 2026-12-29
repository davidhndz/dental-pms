using System.Globalization;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Insurance;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Claims;

public sealed record ClaimIssue(string Text, bool Blocking);

/// <summary>Builds claims as a side effect of completed work, checks them, sends them and posts what comes back.</summary>
internal sealed class ClaimService(PmsDbContext database, IClearinghouse clearinghouse, TimeProvider clock)
{
    private static readonly string[] ToothCodes = ["D2", "D3", "D61", "D62", "D67", "D7"];

    /// <summary>
    /// Runs claim changes one at a time across the practice, so a double click, the worker and a person can never
    /// build, post or void the same claim twice. Joins a transaction the caller already opened.
    /// </summary>
    internal async Task<T> ExclusiveAsync<T>(Func<Task<T>> work, CancellationToken token)
    {
        if (database.Database.CurrentTransaction is not null)
        {
            await RequestIdentity.LockAsync(database, "claims", Guid.Empty, token);
            return await work();
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await RequestIdentity.LockAsync(database, "claims", Guid.Empty, token);
        var result = await work();
        await transaction.CommitAsync(token);
        return result;
    }

    internal static string NewNumber(DateTimeOffset now) =>
        $"CLM-{now:yyMMdd}-{Convert.ToHexString(Guid.NewGuid().ToByteArray())[..5]}";

    /// <summary>
    /// Queues a draft claim to the primary coverage for every insured procedure charge not on a claim yet, one claim
    /// per patient per day of service. Safe to run any number of times.
    /// </summary>
    public Task<int> BuildAsync(Guid? patientId, CancellationToken token) => ExclusiveAsync(() => BuildCoreAsync(patientId, token), token);

    private async Task<int> BuildCoreAsync(Guid? patientId, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var charges = await (from charge in database.LedgerTransactions.AsNoTracking()
                             join procedure in database.CompletedProcedures on charge.ProcedureId equals procedure.Id
                             where charge.Type == LedgerKind.ProcedureCharge && (patientId == null || charge.PatientId == patientId) &&
                                   !database.ClaimLines.Any(line => line.ChargeId == charge.Id)
                             select new { charge, procedure }).ToListAsync(token);
        if (charges.Count == 0) return 0;
        var patients = charges.Select(item => item.charge.PatientId).Distinct().ToArray();
        var primaries = await database.PatientCoverages.AsNoTracking()
            .Where(item => patients.Contains(item.PatientId) && item.EndedAt == null && item.Rank == CoverageRank.Primary)
            .ToDictionaryAsync(item => item.PatientId, token);
        var created = 0;
        foreach (var group in charges.Where(item => primaries.ContainsKey(item.charge.PatientId))
                     .GroupBy(item => (item.charge.PatientId, Day: Local(item.procedure.CompletedAt, zone))))
        {
            var claim = new InsuranceClaim
            {
                Id = Guid.NewGuid(),
                Number = NewNumber(now),
                PatientId = group.Key.PatientId,
                CoverageId = primaries[group.Key.PatientId].Id,
                Rank = CoverageRank.Primary,
                CreatedAt = now
            };
            claim.Lines.AddRange(group.Select(item => new ClaimLine
            {
                Id = Guid.NewGuid(),
                ClaimId = claim.Id,
                ChargeId = item.charge.Id,
                Code = item.procedure.ProcedureCode,
                Description = item.procedure.ProcedureName,
                Tooth = item.procedure.ToothNumber,
                Surfaces = string.Concat(item.procedure.Surfaces.Select(surface => surface.ToString()[0])),
                ServiceDate = group.Key.Day,
                Fee = item.charge.Amount,
                Estimate = item.charge.InsuranceEstimate
            }));
            database.InsuranceClaims.Add(claim);
            created++;
        }

        await database.SaveChangesAsync(token);
        return created;
    }

    /// <summary>What must be fixed before sending (blocking), and what is likely to be paid less or denied.</summary>
    public static IReadOnlyList<ClaimIssue> Scrub(InsuranceClaim claim, PatientCoverage coverage)
    {
        var issues = new List<ClaimIssue>();
        if (coverage.EndedAt is not null) issues.Add(new("The coverage has ended. Bill the patient or another plan.", true));
        if (string.IsNullOrWhiteSpace(coverage.MemberId)) issues.Add(new("The member ID is missing.", true));
        if (claim.Lines.Count == 0) issues.Add(new("There are no procedures on this claim.", true));
        foreach (var line in claim.Lines)
        {
            if (line.Tooth is null && ToothCodes.Any(prefix => line.Code.StartsWith(prefix, StringComparison.Ordinal)))
                issues.Add(new($"{line.Code} needs a tooth number.", true));
            if (line.Surfaces.Length == 0 && line.Code.Length == 5 && line.Code.StartsWith("D2", StringComparison.Ordinal) &&
                string.CompareOrdinal(line.Code, "D2140") >= 0 && string.CompareOrdinal(line.Code, "D2394") <= 0)
                issues.Add(new($"{line.Code} needs its surfaces.", true));
            if (line.Code.StartsWith("D27", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(claim.AttachmentNote))
                issues.Add(new($"{line.Code} usually needs a pre-operative X-ray attached.", false));
            if (!line.Code.StartsWith('D')) issues.Add(new($"{line.Description} has no CDT code, so the payer will reject it.", true));
        }

        if (!claim.Predetermination && claim.Lines.Sum(line => line.Estimate) == 0)
            issues.Add(new("No insurance payment is expected on this claim.", false));
        return issues;
    }

    public Task<(int Sent, List<string> Skipped)> SendAsync(IReadOnlyCollection<Guid>? ids, CancellationToken token) =>
        ExclusiveAsync(() => SendCoreAsync(ids, token), token);

    private async Task<(int Sent, List<string> Skipped)> SendCoreAsync(IReadOnlyCollection<Guid>? ids, CancellationToken token)
    {
        var claims = await database.InsuranceClaims.Include(item => item.Lines)
            .Where(item => item.Status == ClaimStatus.Draft && (ids == null || ids.Contains(item.Id))).ToListAsync(token);
        var coverages = await CoveragesAsync(claims, token);
        var batch = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var skipped = new List<string>();
        var sent = 0;
        foreach (var claim in claims)
        {
            var blocking = Scrub(claim, coverages[claim.CoverageId]).Where(item => item.Blocking).ToList();
            if (blocking.Count > 0)
            {
                skipped.Add($"{claim.Number}: {blocking[0].Text}");
                continue;
            }

            claim.Status = ClaimStatus.Sent;
            claim.SentAt = now;
            claim.BatchId = batch;
            claim.PayerReference = $"SIM{Convert.ToHexString(Guid.NewGuid().ToByteArray())[..10]}";
            sent++;
        }

        await database.SaveChangesAsync(token);
        return (sent, skipped);
    }

    /// <summary>
    /// Reads remittances for sent claims. When the payer paid exactly what was estimated, the payment is posted and
    /// the claim closed with no one touching it; anything else goes to the review list.
    /// </summary>
    public Task<(int Posted, int Review)> ReceiveAsync(Guid actor, CancellationToken token) =>
        ExclusiveAsync(() => ReceiveCoreAsync(actor, token), token);

    private async Task<(int Posted, int Review)> ReceiveCoreAsync(Guid actor, CancellationToken token)
    {
        var claims = await database.InsuranceClaims.Include(item => item.Lines)
            .Where(item => item.Status == ClaimStatus.Sent).ToListAsync(token);
        var now = clock.GetUtcNow();
        int posted = 0, review = 0;
        foreach (var claim in claims)
        {
            foreach (var line in claim.Lines)
            {
                var (paid, note) = clearinghouse.Adjudicate(claim, line);
                line.Paid = paid;
                line.PayerNote = note;
            }

            claim.RespondedAt = now;
            if (claim.Predetermination)
            {
                claim.Status = ClaimStatus.Approved;
                continue;
            }

            if (claim.Lines.All(line => line.Paid == line.Estimate))
            {
                await CloseAsync(claim, actor, now, token);
                posted++;
            }
            else
            {
                claim.Status = ClaimStatus.NeedsReview;
                review++;
            }
        }

        await database.SaveChangesAsync(token);
        return (posted, review);
    }

    /// <summary>
    /// Posts the insurance payment, settles each charge, and when a secondary plan exists and money is still
    /// owed, queues the secondary claim for it.
    /// </summary>
    public async Task CloseAsync(InsuranceClaim claim, Guid actor, DateTimeOffset now, CancellationToken token)
    {
        var total = claim.Lines.Sum(line => line.Paid ?? 0);
        if (total > 0)
            database.LedgerTransactions.Add(new LedgerTransaction
            {
                Id = Guid.NewGuid(),
                PatientId = claim.PatientId,
                Type = LedgerKind.Payment,
                Amount = total,
                PaymentMethod = PaymentMethod.Insurance,
                Description = $"Insurance payment, claim {claim.Number}",
                TransactionAt = now,
                RecordedAt = now,
                RecordedById = actor,
                RequestId = Guid.NewGuid(),
                RequestFingerprint = RequestIdentity.Fingerprint(claim.Id)
            });
        claim.Status = total > 0 ? ClaimStatus.Paid : ClaimStatus.Closed;
        claim.ClosedAt = now;
        claim.ClosedById = actor;

        if (claim.Rank == CoverageRank.Primary)
        {
            var secondary = await database.PatientCoverages.AsNoTracking().SingleOrDefaultAsync(item =>
                item.PatientId == claim.PatientId && item.EndedAt == null && item.Rank == CoverageRank.Secondary, token);
            var short_ = claim.Lines.Where(line => line.ChargeId is not null && (line.Paid ?? 0) < line.Estimate).ToList();
            if (secondary is not null && short_.Count > 0)
            {
                var follow = new InsuranceClaim
                {
                    Id = Guid.NewGuid(),
                    Number = NewNumber(now),
                    PatientId = claim.PatientId,
                    CoverageId = secondary.Id,
                    Rank = CoverageRank.Secondary,
                    PrimaryClaimId = claim.Id,
                    AttachmentNote = claim.AttachmentNote,
                    CreatedAt = now
                };
                follow.Lines.AddRange(short_.Select(line => new ClaimLine
                {
                    Id = Guid.NewGuid(),
                    ClaimId = follow.Id,
                    ChargeId = line.ChargeId,
                    Code = line.Code,
                    Description = line.Description,
                    Tooth = line.Tooth,
                    Surfaces = line.Surfaces,
                    ServiceDate = line.ServiceDate,
                    Fee = line.Fee,
                    Estimate = line.Estimate - (line.Paid ?? 0)
                }));
                database.InsuranceClaims.Add(follow);
            }
        }

        await database.SaveChangesAsync(token);
        await SettleAsync(claim.Lines.Where(line => line.ChargeId is not null).Select(line => line.ChargeId!.Value).ToList(), token);
    }

    /// <summary>
    /// Accepts what the payer paid on a claim in review. Returns false when the claim is missing or no longer in
    /// review (someone else got there first).
    /// </summary>
    public Task<bool> AcceptAsync(Guid id, Guid actor, CancellationToken token) => ExclusiveAsync(async () =>
    {
        var claim = await database.InsuranceClaims.Include(item => item.Lines).SingleOrDefaultAsync(item => item.Id == id, token);
        if (claim is null || claim.Status != ClaimStatus.NeedsReview) return false;
        await CloseAsync(claim, actor, clock.GetUtcNow(), token);
        return true;
    }, token);

    /// <summary>
    /// Voids a draft or a predetermination. Its lines stay, marked by the void claim, so those charges are not billed
    /// again automatically and their insurance share drops out of the patient's balance.
    /// </summary>
    public Task<bool> VoidAsync(Guid id, CancellationToken token) => ExclusiveAsync(async () =>
    {
        var claim = await database.InsuranceClaims.Include(item => item.Lines).SingleOrDefaultAsync(item => item.Id == id, token);
        if (claim is null || claim.Status is not (ClaimStatus.Draft or ClaimStatus.Approved)) return false;
        claim.Status = ClaimStatus.Void;
        claim.ClosedAt = clock.GetUtcNow();
        await database.SaveChangesAsync(token);
        if (!claim.Predetermination)
            await SettleAsync(claim.Lines.Where(line => line.ChargeId is not null).Select(line => line.ChargeId!.Value).ToList(), token);
        return true;
    }, token);

    /// <summary>A charge's insurance share is now what closed claims paid plus what open claims still expect.</summary>
    private async Task SettleAsync(List<Guid> chargeIds, CancellationToken token)
    {
        foreach (var chargeId in chargeIds.Distinct())
        {
            var lines = await database.ClaimLines.AsNoTracking().Where(line => line.ChargeId == chargeId)
                .Join(database.InsuranceClaims, line => line.ClaimId, claim => claim.Id, (line, claim) => new { line, claim.Status })
                .ToListAsync(token);
            var settled = lines.Where(item => item.Status is ClaimStatus.Paid or ClaimStatus.Closed).Sum(item => item.line.Paid ?? 0) +
                lines.Where(item => item.Status is ClaimStatus.Draft or ClaimStatus.Sent or ClaimStatus.NeedsReview)
                    .Sum(item => item.line.Estimate);
            var row = await database.ChargeSettlements.SingleOrDefaultAsync(item => item.ChargeId == chargeId, token);
            if (row is null) database.ChargeSettlements.Add(row = new ChargeSettlement { ChargeId = chargeId });
            row.Amount = settled;
            row.UpdatedAt = clock.GetUtcNow();
        }

        await database.SaveChangesAsync(token);
    }

    public async Task<InsuranceClaim?> PredeterminationAsync(Guid patientId, IReadOnlyCollection<Guid> itemIds, CancellationToken token)
    {
        var coverage = await database.PatientCoverages.AsNoTracking().Include(item => item.Plan).SingleOrDefaultAsync(item =>
            item.PatientId == patientId && item.EndedAt == null && item.Rank == CoverageRank.Primary, token);
        if (coverage is null) return null;
        var items = await database.TreatmentItems.AsNoTracking().Where(item => itemIds.Contains(item.Id) && item.Plan.PatientId == patientId &&
            (item.Status == TreatmentStatus.Proposed || item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled))
            .ToListAsync(token);
        if (items.Count == 0) return null;
        var now = clock.GetUtcNow();
        var claim = new InsuranceClaim
        {
            Id = Guid.NewGuid(),
            Number = NewNumber(now),
            PatientId = patientId,
            CoverageId = coverage.Id,
            Rank = CoverageRank.Primary,
            Predetermination = true,
            CreatedAt = now
        };
        claim.Lines.AddRange(items.Select(item => new ClaimLine
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            TreatmentItemId = item.Id,
            Code = item.ProcedureCode,
            Description = item.ProcedureName,
            Tooth = item.ToothNumber,
            Surfaces = string.Concat(item.Surfaces.Select(surface => surface.ToString()[0])),
            Fee = item.QuotedFee,
            Estimate = Math.Round(item.QuotedFee * Percent(coverage.Plan, item.ProcedureCode) / 100m, 2)
        }));
        database.InsuranceClaims.Add(claim);
        await database.SaveChangesAsync(token);
        return claim;
    }

    private static int Percent(InsurancePlan plan, string code) => BenefitCategories.For(code) switch
    {
        BenefitCategory.Preventive => plan.PreventivePercent,
        BenefitCategory.Basic => plan.BasicPercent,
        BenefitCategory.Major => plan.MajorPercent,
        _ => 0
    };

    public async Task<Dictionary<Guid, PatientCoverage>> CoveragesAsync(IEnumerable<InsuranceClaim> claims, CancellationToken token)
    {
        var ids = claims.Select(item => item.CoverageId).Distinct().ToArray();
        return await database.PatientCoverages.AsNoTracking().Include(item => item.Plan).ThenInclude(plan => plan.Carrier)
            .Where(item => ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, token);
    }

    /// <summary>Checks every coverage of every patient with a visit in the next days. Answers are stored, not just shown.</summary>
    public async Task<int> CheckEligibilityAsync(int days, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var visits = await database.Appointments.AsNoTracking()
            .Where(item => item.Status == AppointmentStatus.Scheduled && item.ScheduledStart > now && item.ScheduledStart <= now.AddDays(days))
            .Select(item => new { item.PatientId, item.ScheduledStart }).ToListAsync(token);
        var checkedCount = 0;
        foreach (var visit in visits.GroupBy(item => item.PatientId).Select(group => group.MinBy(item => item.ScheduledStart)!))
        {
            var coverages = await database.PatientCoverages.AsNoTracking().Include(item => item.Plan)
                .Where(item => item.PatientId == visit.PatientId && item.EndedAt == null).ToListAsync(token);
            foreach (var coverage in coverages)
            {
                var day = Local(visit.ScheduledStart, zone);
                var (active, summary) = clearinghouse.Eligibility(coverage, day);
                database.EligibilityChecks.Add(new EligibilityCheck
                {
                    Id = Guid.NewGuid(),
                    PatientId = visit.PatientId,
                    CoverageId = coverage.Id,
                    CheckedAt = now,
                    ForDate = day,
                    Active = active,
                    Summary = summary,
                    MaximumLeft = active ? Math.Max(0, coverage.Plan.AnnualMaximum - coverage.UsedThisYear) : null,
                    DeductibleLeft = active ? Math.Max(0, coverage.Plan.Deductible - coverage.DeductibleMet) : null
                });
                checkedCount++;
            }
        }

        await database.SaveChangesAsync(token);
        return checkedCount;
    }

    private static DateOnly Local(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

    internal static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>Checks eligibility for upcoming visits and queues claims every few hours, when enabled.</summary>
internal sealed class ClaimsWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ClaimsWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Claims:Worker:Enabled", false)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromHours(Math.Clamp(configuration.GetValue("Claims:Worker:Hours", 6), 1, 24)));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var claims = scope.ServiceProvider.GetRequiredService<ClaimService>();
                await claims.BuildAsync(null, stoppingToken);
                await claims.CheckEligibilityAsync(2, stoppingToken);
            }
            // A timeout is not a shutdown: only the app stopping may end this loop.
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(error, "The claims pass failed; it will try again.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
