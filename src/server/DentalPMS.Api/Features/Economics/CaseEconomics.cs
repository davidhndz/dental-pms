namespace DentalPMS.Api.Features.Economics;

/// <summary>
/// Costs that apply to every case. Defaults come from SprintRay's published Pro 2 cost page; anything the page does
/// not publish is a labelled demo estimate that an administrator can change.
/// </summary>
public sealed record CostSettings(
    decimal StaffHourly, decimal VatCost, int VatLifePrints, decimal AnnualConsumables, int PrintsPerYear,
    decimal Shipping, decimal RushFee, decimal RushRate, decimal RemakeCost, decimal RemakeRate);

/// <summary>One print attempt of a case: the resin it drew and the minutes staff touched it.</summary>
public sealed record Attempt(decimal ResinMl, decimal CostPerMl, decimal TouchMinutes, bool Printed);

public sealed record CaseCost(decimal Resin, decimal Labor, decimal Vat, decimal Consumables)
{
    public decimal Total => Resin + Labor + Vat + Consumables;
}

/// <summary>The money for one finished appliance. Pure arithmetic, so it can be checked by hand.</summary>
public static class CaseEconomics
{
    /// <summary>What making the appliance in the practice cost, with every reprint rolled into the case.</summary>
    public static CaseCost InHouse(IEnumerable<Attempt> attempts, CostSettings settings)
    {
        var list = attempts.ToList();
        var printed = list.Count(item => item.Printed);
        return new CaseCost(
            Resin: list.Sum(item => item.ResinMl * item.CostPerMl),
            Labor: list.Sum(item => item.TouchMinutes) / 60m * settings.StaffHourly,
            Vat: printed * settings.VatCost / Math.Max(1, settings.VatLifePrints),
            Consumables: printed * settings.AnnualConsumables / Math.Max(1, settings.PrintsPerYear));
    }

    /// <summary>What sending the same appliance to a lab would cost: fee, shipping, and the expected rush and remake charges.</summary>
    public static decimal LabEquivalent(decimal labFee, CostSettings settings) =>
        labFee + settings.Shipping + settings.RushRate * settings.RushFee + settings.RemakeRate * settings.RemakeCost;

    /// <summary>Months until savings cover the price, or null when savings are not positive.</summary>
    public static decimal? MonthsToBreakEven(decimal remaining, decimal monthlySavings) =>
        remaining <= 0 ? 0 : monthlySavings > 0 ? Math.Round(remaining / monthlySavings, 1) : null;
}
