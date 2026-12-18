using System.Globalization;
using System.Text.RegularExpressions;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Billing;

/// <summary>
/// Synthetic dental benefits for the demo. It is not connected to any carrier and every screen that shows it says
/// "Demo benefits". The shape (annual maximum, deductible, coverage by category) is the common one for dental plans.
/// </summary>
public sealed class PatientBenefitPlan : VersionedRecord
{
    public Guid PatientId { get; init; }
    public required string Label { get; set; }
    public decimal AnnualMaximum { get; set; }
    public decimal UsedThisYear { get; set; }
    public decimal Deductible { get; set; }
    public decimal DeductibleMet { get; set; }
    public int PreventivePercent { get; set; } = 100;
    public int BasicPercent { get; set; } = 80;
    public int MajorPercent { get; set; } = 50;
}

public enum BenefitCategory
{
    Preventive,
    Basic,
    Major,
    NotCovered
}

/// <summary>Benefit category for a procedure code: CDT ranges, plus the demo catalog's short codes.</summary>
public static partial class BenefitCategories
{
    private static readonly Dictionary<string, BenefitCategory> Overrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EXAM"] = BenefitCategory.Preventive,
        ["RECALL"] = BenefitCategory.Preventive,
        ["CLEAN"] = BenefitCategory.Preventive,
        ["MODEL"] = BenefitCategory.Preventive,
        ["FILL"] = BenefitCategory.Basic,
        ["EXT"] = BenefitCategory.Basic,
        ["CROWN"] = BenefitCategory.Major,
        ["CBRIDGE"] = BenefitCategory.Major,
        ["DENTURE"] = BenefitCategory.Major,
        ["GUARD"] = BenefitCategory.Major,
        ["SGUIDE"] = BenefitCategory.Major,
        ["SPORT"] = BenefitCategory.NotCovered,
        ["RETAIN"] = BenefitCategory.NotCovered,
        ["IBT"] = BenefitCategory.NotCovered,
        ["FIT"] = BenefitCategory.NotCovered,
        ["REVIEW"] = BenefitCategory.NotCovered
    };

    public static BenefitCategory For(string code)
    {
        if (Overrides.TryGetValue(code.Trim(), out var known)) return known;
        var match = CdtCode().Match(code.Trim());
        if (!match.Success) return BenefitCategory.NotCovered;

        var number = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return number switch
        {
            < 2000 => BenefitCategory.Preventive,
            >= 2700 and < 2900 => BenefitCategory.Major,
            < 4000 => BenefitCategory.Basic,
            >= 4000 and < 5000 => BenefitCategory.Basic,
            >= 5000 and < 7000 => BenefitCategory.Major,
            >= 7000 and < 8000 => BenefitCategory.Basic,
            _ => BenefitCategory.NotCovered
        };
    }

    public static string Name(BenefitCategory category) => category switch
    {
        BenefitCategory.Preventive => "Preventive",
        BenefitCategory.Basic => "Basic",
        BenefitCategory.Major => "Major",
        _ => "Not covered"
    };

    [GeneratedRegex("^D(\\d{4})$", RegexOptions.IgnoreCase)]
    private static partial Regex CdtCode();
}

public sealed record EstimateLine(string Label, decimal Amount);

public sealed record BenefitEstimate(
    decimal Fee, string Category, int CoveragePercent, decimal DeductibleApplied, decimal InsurancePays,
    decimal PatientPays, bool CappedByMaximum, bool HasPlan, string PlanLabel, IReadOnlyList<EstimateLine> Lines);

/// <summary>Plain arithmetic, no model involved. Each line is returned so the patient can follow the working.</summary>
public static class BenefitEstimator
{
    public static BenefitEstimate Estimate(decimal fee, BenefitCategory category, PatientBenefitPlan? plan)
    {
        fee = Money(Math.Max(0, fee));
        var lines = new List<EstimateLine> { new("Fee", fee) };
        if (plan is null)
        {
            lines.Add(new("You pay", fee));
            return new(fee, BenefitCategories.Name(category), 0, 0, 0, fee, false, false, "No benefits on file", lines);
        }

        var percent = category switch
        {
            BenefitCategory.Preventive => plan.PreventivePercent,
            BenefitCategory.Basic => plan.BasicPercent,
            BenefitCategory.Major => plan.MajorPercent,
            _ => 0
        };
        if (percent == 0)
        {
            lines.Add(new("Not covered by the plan", 0));
            lines.Add(new("You pay", fee));
            return new(fee, BenefitCategories.Name(category), 0, 0, 0, fee, false, true, plan.Label, lines);
        }

        // Preventive care usually skips the deductible.
        var deductibleLeft = Math.Max(0, plan.Deductible - plan.DeductibleMet);
        var deductible = category == BenefitCategory.Preventive ? 0 : Math.Min(deductibleLeft, fee);
        var covered = Money((fee - deductible) * percent / 100m);
        var maximumLeft = Math.Max(0, plan.AnnualMaximum - plan.UsedThisYear);
        var capped = covered > maximumLeft;
        var insurance = Money(Math.Min(covered, maximumLeft));
        var patient = Money(fee - insurance);

        if (deductible > 0) lines.Add(new("Deductible", deductible));
        lines.Add(new($"Plan covers {percent}%", covered));
        if (capped) lines.Add(new("Annual maximum left", maximumLeft));
        lines.Add(new("Insurance pays (estimate)", insurance));
        lines.Add(new("You pay", patient));
        return new(fee, BenefitCategories.Name(category), percent, deductible, insurance, patient, capped, true, plan.Label, lines);
    }

    public static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

public sealed record PaymentOption(int Months, decimal Monthly, decimal Last, decimal Total, string Label);

/// <summary>In-house payment splits: no interest, no credit check, no lender.</summary>
public static class PaymentPlans
{
    public static readonly int[] Terms = [0, 3, 6, 12];

    public static IReadOnlyList<PaymentOption> For(decimal amount)
    {
        amount = BenefitEstimator.Money(Math.Max(0, amount));
        var options = new List<PaymentOption> { new(0, amount, amount, amount, "Pay in full") };
        if (amount < 100) return options;

        foreach (var months in Terms.Where(term => term > 0))
        {
            var monthly = Math.Floor(amount / months * 100) / 100;
            var last = BenefitEstimator.Money(amount - monthly * (months - 1));
            options.Add(new(months, monthly, last, amount,
                $"{months} payments of {Currency(monthly)}" + (last != monthly ? $" (last {Currency(last)})" : "")));
        }

        return options;
    }

    public static string Currency(decimal value) => value.ToString("$#,##0.00", CultureInfo.InvariantCulture);
}

internal static class DemoBenefitMapping
{
    public static void MapBenefits(this ModelBuilder builder)
    {
        builder.Entity<PatientBenefitPlan>(entity =>
        {
            entity.ToTable("patient_benefit_plan", table =>
            {
                table.HasCheckConstraint("ck_benefit_percent",
                    "preventive_percent BETWEEN 0 AND 100 AND basic_percent BETWEEN 0 AND 100 AND major_percent BETWEEN 0 AND 100");
                table.HasCheckConstraint("ck_benefit_amounts",
                    "annual_maximum >= 0 AND used_this_year >= 0 AND deductible >= 0 AND deductible_met >= 0");
            });
            entity.HasKey(item => item.PatientId);
            entity.Property(item => item.PatientId).HasColumnName("patient_id").ValueGeneratedNever();
            entity.Property(item => item.Label).HasColumnName("label").HasMaxLength(100);
            entity.Property(item => item.AnnualMaximum).HasColumnName("annual_maximum").HasPrecision(10, 2);
            entity.Property(item => item.UsedThisYear).HasColumnName("used_this_year").HasPrecision(10, 2);
            entity.Property(item => item.Deductible).HasColumnName("deductible").HasPrecision(10, 2);
            entity.Property(item => item.DeductibleMet).HasColumnName("deductible_met").HasPrecision(10, 2);
            entity.Property(item => item.PreventivePercent).HasColumnName("preventive_percent");
            entity.Property(item => item.BasicPercent).HasColumnName("basic_percent");
            entity.Property(item => item.MajorPercent).HasColumnName("major_percent");
            entity.HasOne<Patient>().WithOne().HasForeignKey<PatientBenefitPlan>(item => item.PatientId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
    }
}

internal static class DemoBenefitEndpoints
{
    public static void MapBenefitEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/patients/{id:guid}/benefits", GetAsync).RequireAuthorization("ManagePatientDemographics");
        api.MapPut("/patients/{id:guid}/benefits", SaveAsync).RequireAuthorization("ManagePractice");
    }

    private static async Task<IResult> GetAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var plan = await database.BenefitPlans.AsNoTracking().SingleOrDefaultAsync(item => item.PatientId == id, token);
        return Results.Ok(plan is null ? null : ToResponse(plan));
    }

    private static async Task<IResult> SaveAsync(Guid id, BenefitRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        decimal[] amounts = [request.AnnualMaximum, request.UsedThisYear, request.Deductible, request.DeductibleMet];
        int[] percents = [request.PreventivePercent, request.BasicPercent, request.MajorPercent];
        if (amounts.Any(value => value is < 0 or > 100000) || percents.Any(value => value is < 0 or > 100) ||
            request.DeductibleMet > request.Deductible || request.UsedThisYear > request.AnnualMaximum)
            return ApiProblem.Invalid(context, "Enter amounts from 0 to 100,000 and percentages from 0 to 100.");

        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var plan = await database.BenefitPlans.SingleOrDefaultAsync(item => item.PatientId == id, token);
        var now = clock.GetUtcNow();
        var actor = ApiProblem.ActorId(context);
        if (plan is null)
        {
            plan = new PatientBenefitPlan { PatientId = id, Label = "Demo benefits" };
            plan.Initialize(actor, now);
            database.BenefitPlans.Add(plan);
        }
        else if (request.Version is not Guid version || version != plan.Version)
        {
            return ApiProblem.Stale(context);
        }
        else
        {
            plan.MarkChanged(actor, now);
        }

        plan.AnnualMaximum = request.AnnualMaximum;
        plan.UsedThisYear = request.UsedThisYear;
        plan.Deductible = request.Deductible;
        plan.DeductibleMet = request.DeductibleMet;
        plan.PreventivePercent = request.PreventivePercent;
        plan.BasicPercent = request.BasicPercent;
        plan.MajorPercent = request.MajorPercent;
        await database.SaveChangesAsync(token);
        return Results.Ok(ToResponse(plan));
    }

    private static object ToResponse(PatientBenefitPlan plan) => new
    {
        plan.Label,
        plan.AnnualMaximum,
        plan.UsedThisYear,
        maximumLeft = Math.Max(0, plan.AnnualMaximum - plan.UsedThisYear),
        plan.Deductible,
        plan.DeductibleMet,
        plan.PreventivePercent,
        plan.BasicPercent,
        plan.MajorPercent,
        plan.Version,
        synthetic = true
    };

    private sealed record BenefitRequest(Guid? Version, decimal AnnualMaximum, decimal UsedThisYear, decimal Deductible,
        decimal DeductibleMet, int PreventivePercent, int BasicPercent, int MajorPercent);
}
