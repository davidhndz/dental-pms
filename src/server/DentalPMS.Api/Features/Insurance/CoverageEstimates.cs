using System.Globalization;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Insurance;

/// <summary>
/// A patient's current primary and secondary coverage, ready to estimate a run of procedures. Each estimate uses up
/// the deductible and annual maximum for the ones after it, so a plan of several items never counts the same dollars
/// twice. Frequency limits count the patient's completed procedures plus the ones already estimated in this run.
/// </summary>
public sealed class BenefitLedger
{
    private readonly Running? _primary;
    private readonly Running? _secondary;

    private BenefitLedger(Running? primary, Running? secondary)
    {
        _primary = primary;
        _secondary = secondary;
    }

    public bool HasCoverage => _primary is not null;

    public static async Task<BenefitLedger> ForPatientAsync(
        PmsDbContext database, Guid patientId, DateTimeOffset now, CancellationToken token)
    {
        var coverages = await database.PatientCoverages.AsNoTracking().Include(item => item.Plan).ThenInclude(plan => plan.Carrier)
            .Where(item => item.PatientId == patientId && item.EndedAt == null && item.Plan.Active)
            .ToListAsync(token);
        var oldest = now.AddMonths(-Math.Max(1, coverages.SelectMany(item => item.Plan.Limits).Select(limit => limit.Months)
            .DefaultIfEmpty(12).Max()));
        var history = await database.CompletedProcedures.AsNoTracking()
            .Where(item => item.PatientId == patientId && item.CompletedAt >= oldest && item.ProcedureCode != "")
            .Select(item => new Done(item.ProcedureCode, item.CompletedAt)).ToListAsync(token);

        Running? Build(CoverageRank rank) =>
            coverages.SingleOrDefault(item => item.Rank == rank) is { } coverage ? new Running(coverage, history, now) : null;

        var primary = Build(CoverageRank.Primary);
        // A secondary with no primary is treated as the primary.
        return primary is null ? new BenefitLedger(Build(CoverageRank.Secondary), null) : new BenefitLedger(primary, Build(CoverageRank.Secondary));
    }

    public BenefitEstimate Next(decimal fee, string code)
    {
        var category = BenefitCategories.For(code);
        var estimate = BenefitEstimator.Estimate(fee, category, _primary?.Terms(code), _secondary?.Terms(code));
        var primaryPays = estimate.InsurancePays - estimate.SecondaryPays;
        _primary?.Use(code, primaryPays, estimate.DeductibleApplied);
        if (estimate.SecondaryPays > 0) _secondary?.Use(code, estimate.SecondaryPays, 0);
        return estimate;
    }

    private sealed record Done(string Code, DateTimeOffset At);

    private sealed class Running(PatientCoverage coverage, IReadOnlyList<Done> history, DateTimeOffset now)
    {
        private decimal _used = coverage.UsedThisYear;
        private decimal _deductibleMet = coverage.DeductibleMet;
        private readonly List<string> _planned = [];

        public CoverageTerms Terms(string code)
        {
            var plan = coverage.Plan;
            return new CoverageTerms($"{plan.Carrier.Name} {plan.Name}", plan.AnnualMaximum, _used, plan.Deductible,
                _deductibleMet, plan.PreventivePercent, plan.BasicPercent, plan.MajorPercent, Excluded(code));
        }

        public void Use(string code, decimal paid, decimal deductible)
        {
            _used += paid;
            _deductibleMet += deductible;
            _planned.Add(code);
        }

        private string? Excluded(string code)
        {
            foreach (var limit in coverage.Plan.Limits)
            {
                var codes = limit.CodeList();
                if (!codes.Contains(code, StringComparer.OrdinalIgnoreCase)) continue;
                var since = now.AddMonths(-limit.Months);
                var used = history.Count(item => item.At >= since && codes.Contains(item.Code, StringComparer.OrdinalIgnoreCase)) +
                    _planned.Count(item => codes.Contains(item, StringComparer.OrdinalIgnoreCase));
                if (used >= limit.Count)
                    return $"{limit.Label} limit reached ({limit.Count} per {limit.Months} months)";
            }

            return null;
        }
    }
}

public sealed record TreatmentEstimate(Guid TreatmentItemId, string Code, string Fee, string Category, string InsurancePays,
    string SecondaryPays, string PatientPays, IReadOnlyList<EstimateLine> Lines);

public sealed record TreatmentEstimates(bool HasCoverage, string? PlanLabel, IReadOnlyList<TreatmentEstimate> Items,
    string TotalFee, string TotalInsurance, string TotalPatient);

internal static class TreatmentEstimateEndpoint
{
    /// <summary>Estimates for every open treatment item, in plan order, so the patient sees the whole plan's cost.</summary>
    public static async Task<IResult> EstimateAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (!await database.Patients.AnyAsync(patient => patient.Id == id, token)) return Results.NotFound();
        var items = await database.TreatmentItems.AsNoTracking()
            .Where(item => item.Plan.PatientId == id && (item.Status == TreatmentStatus.Proposed ||
                item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled))
            .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync(token);
        var codes = await database.Procedures.AsNoTracking().ToDictionaryAsync(item => item.Id, item => item.Code, token);
        var ledger = await BenefitLedger.ForPatientAsync(database, id, clock.GetUtcNow(), token);

        var rows = new List<TreatmentEstimate>();
        string? label = null;
        foreach (var item in items)
        {
            var code = item.ProcedureCode.Length > 0 ? item.ProcedureCode : codes.GetValueOrDefault(item.CatalogId, "");
            var estimate = ledger.Next(item.QuotedFee, code);
            label ??= estimate.HasPlan ? estimate.PlanLabel : null;
            rows.Add(new TreatmentEstimate(item.Id, code, Text(estimate.Fee), estimate.Category, Text(estimate.InsurancePays),
                Text(estimate.SecondaryPays), Text(estimate.PatientPays), estimate.Lines));
        }

        return Results.Ok(new TreatmentEstimates(ledger.HasCoverage, label, rows,
            Text(items.Sum(item => item.QuotedFee)),
            Text(rows.Sum(row => decimal.Parse(row.InsurancePays, CultureInfo.InvariantCulture))),
            Text(rows.Sum(row => decimal.Parse(row.PatientPays, CultureInfo.InvariantCulture)))));
    }

    private static string Text(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
