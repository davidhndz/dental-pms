using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Materials;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Economics;

/// <summary>The single row of practice-wide cost settings. Defaults match SprintRay's published Pro 2 page.</summary>
public sealed class ProductionCostSettings
{
    public Guid Id { get; init; }
    public decimal StaffHourly { get; set; } = 35m;
    public decimal EquipmentPrice { get; set; } = 20000m;
    public DateOnly PurchasedOn { get; set; }
    public decimal AnnualConsumables { get; set; } = 500m;
    public int PrintsPerYear { get; set; } = 600;
    public decimal ProtectionPlanAnnual { get; set; } = 1750m;
    public decimal VatCost { get; set; } = 80m;
    public int VatLifePrints { get; set; } = 150;
    public decimal Shipping { get; set; } = 25m;
    public decimal RushFee { get; set; } = 75m;
    public decimal RushRate { get; set; } = 0.20m;
    public decimal RemakeCost { get; set; } = 150m;
    public decimal RemakeRate { get; set; } = 0.038m;

    public CostSettings ToCosts() => new(StaffHourly, VatCost, VatLifePrints, AnnualConsumables, PrintsPerYear,
        Shipping, RushFee, RushRate, RemakeCost, RemakeRate);
}

internal static class EconomicsMapping
{
    public static void MapEconomics(this ModelBuilder builder) => builder.Entity<ProductionCostSettings>(entity =>
    {
        entity.ToTable("production_cost_settings");
        entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(item => item.StaffHourly).HasColumnName("staff_hourly").HasPrecision(10, 2);
        entity.Property(item => item.EquipmentPrice).HasColumnName("equipment_price").HasPrecision(12, 2);
        entity.Property(item => item.PurchasedOn).HasColumnName("purchased_on");
        entity.Property(item => item.AnnualConsumables).HasColumnName("annual_consumables").HasPrecision(10, 2);
        entity.Property(item => item.PrintsPerYear).HasColumnName("prints_per_year");
        entity.Property(item => item.ProtectionPlanAnnual).HasColumnName("protection_plan_annual").HasPrecision(10, 2);
        entity.Property(item => item.VatCost).HasColumnName("vat_cost").HasPrecision(10, 2);
        entity.Property(item => item.VatLifePrints).HasColumnName("vat_life_prints");
        entity.Property(item => item.Shipping).HasColumnName("shipping").HasPrecision(10, 2);
        entity.Property(item => item.RushFee).HasColumnName("rush_fee").HasPrecision(10, 2);
        entity.Property(item => item.RushRate).HasColumnName("rush_rate").HasPrecision(6, 4);
        entity.Property(item => item.RemakeCost).HasColumnName("remake_cost").HasPrecision(10, 2);
        entity.Property(item => item.RemakeRate).HasColumnName("remake_rate").HasPrecision(6, 4);
    });
}

internal static class EconomicsEndpoints
{
    private static readonly Guid SettingsId = Guid.Parse("da100000-0000-4000-8000-000000000060");

    internal static void MapEconomicsEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/production/economics").RequireAuthorization("ManagePractice");
        group.MapGet("", GetAsync);
        group.MapGet("/settings", async (PmsDbContext database, TimeProvider clock, CancellationToken token) =>
            Results.Ok(await SettingsAsync(database, clock, token)));
        group.MapPut("/settings", PutSettingsAsync);
    }

    internal static async Task<ProductionCostSettings> SettingsAsync(PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var row = await database.CostSettings.SingleOrDefaultAsync(token);
        if (row is not null) return row;
        row = new ProductionCostSettings { Id = SettingsId, PurchasedOn = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime) };
        database.CostSettings.Add(row);
        await database.SaveChangesAsync(token);
        return row;
    }

    private static async Task<IResult> PutSettingsAsync(CostSettingsRequest request, PmsDbContext database, TimeProvider clock,
        HttpContext context, CancellationToken token)
    {
        if (request.StaffHourly < 0 || request.EquipmentPrice < 0 || request.AnnualConsumables < 0 || request.PrintsPerYear < 1 ||
            request.VatCost < 0 || request.VatLifePrints < 1 || request.Shipping < 0 || request.RushFee < 0 ||
            request.RushRate is < 0 or > 1 || request.RemakeCost < 0 || request.RemakeRate is < 0 or > 1 || request.ProtectionPlanAnnual < 0)
            return ApiProblem.Invalid(context, "Costs cannot be negative, rates must be between 0 and 1, and counts must be at least 1.");

        var row = await SettingsAsync(database, clock, token);
        row.StaffHourly = request.StaffHourly;
        row.EquipmentPrice = request.EquipmentPrice;
        row.PurchasedOn = request.PurchasedOn;
        row.AnnualConsumables = request.AnnualConsumables;
        row.PrintsPerYear = request.PrintsPerYear;
        row.ProtectionPlanAnnual = request.ProtectionPlanAnnual;
        row.VatCost = request.VatCost;
        row.VatLifePrints = request.VatLifePrints;
        row.Shipping = request.Shipping;
        row.RushFee = request.RushFee;
        row.RushRate = request.RushRate;
        row.RemakeCost = request.RemakeCost;
        row.RemakeRate = request.RemakeRate;
        await database.SaveChangesAsync(token);
        return Results.Ok(row);
    }

    private sealed record Done(Guid ItemId, string Appliance, decimal Fee, DateTimeOffset ReadyAt, decimal LabFee, decimal InHouse,
        decimal Lab, decimal ResinMl, decimal ResinCost, string ResinName, decimal TouchMinutes, int Attempts, int Failed, decimal PrintMinutes);

    private static async Task<IResult> GetAsync(string from, string to, PmsDbContext database, TimeProvider clock,
        HttpContext context, CancellationToken token)
    {
        if (!ScheduleTime.TryInstant(from, out var start) || !ScheduleTime.TryInstant(to, out var end) || end <= start ||
            end - start > TimeSpan.FromDays(400))
            return ApiProblem.Invalid(context, "Select a period of up to 400 days.");

        var now = clock.GetUtcNow();
        var settings = await SettingsAsync(database, clock, token);
        var costs = settings.ToCosts();
        var resinTypes = await database.ResinTypes.AsNoTracking().ToDictionaryAsync(item => item.Tag, token);
        var rows = await (from requirement in database.FabricationRequirements.AsNoTracking()
                          join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                          join profile in database.ApplianceProfiles on item.CatalogId equals profile.Id
                          select new { requirement.Id, requirement.CompatibilityTag, ItemId = item.Id, item.ProcedureName, item.QuotedFee, profile.ResinMl, profile.LabFee })
            .ToListAsync(token);
        var jobs = (await database.PrintJobs.AsNoTracking().ToListAsync(token)).ToLookup(job => job.FabricationRequirementId);
        var tasks = (await database.ProductionTasks.AsNoTracking().Where(task => task.Status == ProductionTaskStatus.Completed).ToListAsync(token))
            .ToLookup(task => task.PrintJobId);

        var done = new List<Done>();
        foreach (var row in rows)
        {
            var attempts = jobs[row.Id].OrderBy(job => job.AttemptNumber).ToList();
            var ready = attempts.LastOrDefault(job => job.Status == PrintJobStatus.Ready && job.ActualReadyAt != null);
            if (ready is null) continue;

            var price = resinTypes.TryGetValue(row.CompatibilityTag, out var resin) ? resin.CostPerMl : 0m;
            var steps = attempts.Where(job => job.ActualSetupAt != null).Select(job =>
            {
                var ml = job.ResinUsedMl > 0 ? job.ResinUsedMl : job.Status == PrintJobStatus.Ready ? row.ResinMl : row.ResinMl * (decimal)(job.TelemetryProgress ?? 0.5);
                var touch = tasks[job.Id].Sum(task => task.ActualStart is { } a && task.ActualEnd is { } b ? (decimal)(b - a).TotalMinutes : (decimal)(task.PlannedEnd - task.PlannedStart).TotalMinutes);
                return new Attempt(ml, price, touch, true);
            }).ToList();
            if (steps.Count == 0) continue;

            var cost = CaseEconomics.InHouse(steps, costs);
            done.Add(new Done(row.ItemId, row.ProcedureName, row.QuotedFee, ready.ActualReadyAt!.Value, row.LabFee, cost.Total,
                CaseEconomics.LabEquivalent(row.LabFee, costs), steps.Sum(item => item.ResinMl), cost.Resin, resin?.Name ?? row.CompatibilityTag,
                steps.Sum(item => item.TouchMinutes), attempts.Count(job => job.ActualSetupAt != null),
                attempts.Count(job => job.Status == PrintJobStatus.Failed),
                attempts.Where(job => job.ActualSetupAt != null).Sum(job => (decimal)job.PrintMinutes)));
        }

        var inPeriod = done.Where(item => item.ReadyAt >= start && item.ReadyAt < end).ToList();
        var days = Math.Max(1, (decimal)(end - start).TotalDays);
        var printers = await database.Printers.CountAsync(item => item.RemovedAt == null && item.Active, token);
        var units = inPeriod.Count;
        var totalCost = inPeriod.Sum(item => item.InHouse);
        var totalLab = inPeriod.Sum(item => item.Lab);
        var attemptsInPeriod = inPeriod.Sum(item => item.Attempts);
        var printMinutes = inPeriod.Sum(item => item.PrintMinutes);

        var purchase = settings.PurchasedOn;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var monthsOwned = Math.Max(0, (today.Year - purchase.Year) * 12 + today.Month - purchase.Month);
        var savingsToDate = done.Where(item => DateOnly.FromDateTime(item.ReadyAt.UtcDateTime) >= purchase).Sum(item => item.Lab - item.InHouse);
        var planCosts = Math.Max(0, monthsOwned - 12) / 12m * settings.ProtectionPlanAnnual;
        var net = savingsToDate - planCosts;
        var perMonth = monthsOwned == 0 ? savingsToDate : savingsToDate / monthsOwned;
        var points = done.Where(item => DateOnly.FromDateTime(item.ReadyAt.UtcDateTime) >= purchase)
            .GroupBy(item => new DateOnly(item.ReadyAt.Year, item.ReadyAt.Month, 1)).OrderBy(group => group.Key)
            .Select(group => new { month = group.Key, saved = group.Sum(item => item.Lab - item.InHouse) }).ToList();
        var running = 0m;
        var series = points.Select(point => new { point.month, cumulative = Math.Round(running += point.saved, 2) }).ToList();

        return Results.Ok(new
        {
            settings,
            period = new { from = start, to = end, days = Math.Round(days, 1) },
            totals = new
            {
                units,
                revenue = Round(inPeriod.Sum(item => item.Fee)),
                inHouseCost = Round(totalCost),
                labCost = Round(totalLab),
                savings = Round(totalLab - totalCost),
                margin = Round(inPeriod.Sum(item => item.Fee) - totalCost),
                avgCost = units == 0 ? 0 : Round(totalCost / units),
                avgLabCost = units == 0 ? 0 : Round(totalLab / units),
                reprintRate = attemptsInPeriod == 0 ? 0 : Math.Round((decimal)inPeriod.Sum(item => item.Failed) / attemptsInPeriod, 3),
                touchMinutesPerUnit = units == 0 ? 0 : Math.Round(inPeriod.Sum(item => item.TouchMinutes) / units, 1),
                resinMl = Round(inPeriod.Sum(item => item.ResinMl)),
                printerHours = Math.Round(printMinutes / 60m, 1),
                utilization = printers == 0 ? 0 : Math.Round(printMinutes / 60m / (printers * days * 12m), 3)
            },
            appliances = inPeriod.GroupBy(item => item.Appliance).OrderByDescending(group => group.Sum(item => item.Fee)).Select(group => new
            {
                name = group.Key,
                units = group.Count(),
                revenue = Round(group.Sum(item => item.Fee)),
                avgCost = Round(group.Average(item => item.InHouse)),
                avgLabCost = Round(group.Average(item => item.Lab)),
                savings = Round(group.Sum(item => item.Lab - item.InHouse)),
                margin = Round(group.Sum(item => item.Fee - item.InHouse)),
                resinMl = Round(group.Sum(item => item.ResinMl))
            }),
            resins = inPeriod.GroupBy(item => item.ResinName).OrderByDescending(group => group.Sum(item => item.ResinCost)).Select(group => new
            {
                name = group.Key,
                ml = Round(group.Sum(item => item.ResinMl)),
                cost = Round(group.Sum(item => item.ResinCost))
            }),
            payback = new
            {
                equipmentPrice = settings.EquipmentPrice,
                purchasedOn = purchase,
                savingsToDate = Round(savingsToDate),
                protectionPlanCosts = Round(planCosts),
                net = Round(net),
                monthlySavings = Round(perMonth),
                monthsToBreakEven = CaseEconomics.MonthsToBreakEven(settings.EquipmentPrice - net, perMonth),
                series
            }
        });
    }

    private static decimal Round(decimal value) => Math.Round(value, 2);
}

internal sealed record CostSettingsRequest(decimal StaffHourly, decimal EquipmentPrice, DateOnly PurchasedOn, decimal AnnualConsumables,
    int PrintsPerYear, decimal ProtectionPlanAnnual, decimal VatCost, int VatLifePrints, decimal Shipping, decimal RushFee,
    decimal RushRate, decimal RemakeCost, decimal RemakeRate);
