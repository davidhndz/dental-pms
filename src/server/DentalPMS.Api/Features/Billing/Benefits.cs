using System.Globalization;
using System.Text.RegularExpressions;

namespace DentalPMS.Api.Features.Billing;

/// <summary>
/// What the estimator needs from one insurance plan for one patient: the plan's rules, what the patient has used this
/// benefit year, and whether a frequency limit already excludes this procedure.
/// </summary>
public sealed record CoverageTerms(
    string Label, decimal AnnualMaximum, decimal UsedThisYear, decimal Deductible, decimal DeductibleMet,
    int PreventivePercent, int BasicPercent, int MajorPercent, string? Excluded = null)
{
    public int PercentFor(BenefitCategory category) => category switch
    {
        BenefitCategory.Preventive => PreventivePercent,
        BenefitCategory.Basic => BasicPercent,
        BenefitCategory.Major => MajorPercent,
        _ => 0
    };
}

public enum BenefitCategory
{
    Preventive,
    Basic,
    Major,
    NotCovered
}

/// <summary>Benefit category for a procedure code by CDT range. In-house codes are not covered.</summary>
public static partial class BenefitCategories
{
    private static readonly Dictionary<string, BenefitCategory> Overrides = new(StringComparer.OrdinalIgnoreCase)
    {
        // Occlusal guards sit in the D9000 adjunctive range but plans usually cover them as major work.
        ["D9944"] = BenefitCategory.Major,
        ["D9945"] = BenefitCategory.Major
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
    decimal PatientPays, bool CappedByMaximum, bool HasPlan, string PlanLabel, IReadOnlyList<EstimateLine> Lines,
    decimal SecondaryPays = 0, string? SecondaryLabel = null);

/// <summary>
/// Plain arithmetic, no model involved. Each line is returned so the patient can follow the working. A secondary plan
/// uses standard coordination of benefits: it pays what it would have paid alone, up to what the primary left over.
/// </summary>
public static class BenefitEstimator
{
    public static BenefitEstimate Estimate(
        decimal fee, BenefitCategory category, CoverageTerms? primary, CoverageTerms? secondary = null)
    {
        fee = Money(Math.Max(0, fee));
        var lines = new List<EstimateLine> { new("Fee", fee) };
        if (primary is null)
        {
            lines.Add(new("You pay", fee));
            return new(fee, BenefitCategories.Name(category), 0, 0, 0, fee, false, false, "No insurance on file", lines);
        }

        var first = PlanShare(fee, category, primary);
        lines.AddRange(first.Lines);
        var remaining = Money(fee - first.Pays);
        decimal secondaryPays = 0;
        if (secondary is not null && remaining > 0)
        {
            var second = PlanShare(fee, category, secondary);
            secondaryPays = Money(Math.Min(second.Pays, remaining));
            if (secondaryPays > 0) lines.Add(new($"{secondary.Label} pays (secondary estimate)", secondaryPays));
            else if (second.Excluded is not null) lines.Add(new($"{secondary.Label}: {second.Excluded}", 0));
        }

        var insurance = Money(first.Pays + secondaryPays);
        var patient = Money(fee - insurance);
        lines.Add(new("You pay", patient));
        return new(fee, BenefitCategories.Name(category), first.Percent, first.Deductible, insurance, patient, first.Capped,
            true, primary.Label, lines, secondaryPays, secondary?.Label);
    }

    private sealed record Share(decimal Pays, int Percent, decimal Deductible, bool Capped, string? Excluded,
        IReadOnlyList<EstimateLine> Lines);

    private static Share PlanShare(decimal fee, BenefitCategory category, CoverageTerms plan)
    {
        if (plan.Excluded is not null)
            return new(0, 0, 0, false, plan.Excluded, [new($"Not covered: {plan.Excluded}", 0)]);

        var percent = plan.PercentFor(category);
        if (percent == 0)
            return new(0, 0, 0, false, "not covered by the plan", [new("Not covered by the plan", 0)]);

        var lines = new List<EstimateLine>();
        // Preventive care usually skips the deductible.
        var deductibleLeft = Math.Max(0, plan.Deductible - plan.DeductibleMet);
        var deductible = category == BenefitCategory.Preventive ? 0 : Math.Min(deductibleLeft, fee);
        var covered = Money((fee - deductible) * percent / 100m);
        var maximumLeft = Math.Max(0, plan.AnnualMaximum - plan.UsedThisYear);
        var capped = covered > maximumLeft;
        var pays = Money(Math.Min(covered, maximumLeft));

        if (deductible > 0) lines.Add(new("Deductible", deductible));
        lines.Add(new($"Plan covers {percent}%", covered));
        if (capped) lines.Add(new("Annual maximum left", maximumLeft));
        lines.Add(new("Insurance pays (estimate)", pays));
        return new(pays, percent, deductible, capped, null, lines);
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
