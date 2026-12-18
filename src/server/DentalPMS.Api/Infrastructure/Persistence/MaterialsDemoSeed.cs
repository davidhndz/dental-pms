using DentalPMS.Api.Features.Materials;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Resin types and prices, bottles in stock, what is loaded in each printer, and per-appliance resin use and lab fees.
/// Published figures come from SprintRay's Pro 2 cost page: 1 kg bottles of Die and Model $149, Surgical Guide $323,
/// Ceramic Crown $490 and NightGuard Flex $535, and a crown using about 10 mL against a $150 lab fee. Treat 1 kg as
/// about 1,000 mL. Every other price, volume and fee is a demo estimate and is marked as one.
/// Safe to run again: it only fills what is missing.
/// </summary>
internal static class MaterialsDemoSeed
{
    // Tag, name, $ per mL, estimate, resin mL per unit, lab fee.
    private static readonly (string Tag, string Name, decimal Cost, bool Estimate, decimal Ml, decimal Lab)[] Resins =
    [
        ("night-guard-resin", "NightGuard Flex", 0.535m, false, 22m, 200m),
        ("sports-guard-resin", "Flexible guard resin", 0.40m, true, 25m, 150m),
        ("ortho-retainer-resin", "Clear ortho resin", 0.30m, true, 12m, 120m),
        ("bonding-tray-resin", "Flexible tray resin", 0.35m, true, 15m, 180m),
        ("model-resin", "Die and Model", 0.149m, false, 20m, 60m),
        ("surgical-guide-resin", "Surgical Guide", 0.323m, false, 18m, 350m),
        ("restorative-capsule", "Ceramic Crown", 0.49m, false, 10m, 150m),
        ("denture-resin", "Denture resin", 0.60m, true, 60m, 900m),
        ("demo-model", "Demo resin", 0.15m, true, 15m, 60m)
    ];

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var known = await database.ResinTypes.Select(item => item.Tag).ToListAsync(token);
        foreach (var resin in Resins.Where(item => !known.Contains(item.Tag)))
            database.ResinTypes.Add(new ResinType { Tag = resin.Tag, Name = resin.Name, CostPerMl = resin.Cost, Estimate = resin.Estimate });
        await database.SaveChangesAsync(token);

        foreach (var profile in await database.ApplianceProfiles.Where(item => item.ResinMl == 0).ToListAsync(token))
        {
            var match = Resins.FirstOrDefault(item => item.Tag == profile.CompatibilityTag);
            if (match.Tag is null) continue;
            profile.ResinMl = match.Ml;
            profile.LabFee = match.Lab;
        }

        // Finished work seeded before resin tracking existed gets a believable amount of resin used.
        var finished = await database.PrintJobs.Where(item => item.Status == Features.Manufacturing.PrintJobStatus.Ready && item.ResinUsedMl == 0)
            .ToListAsync(token);
        if (finished.Count > 0)
        {
            var perRequirement = await (from requirement in database.FabricationRequirements
                                        join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                                        join profile in database.ApplianceProfiles on item.CatalogId equals profile.Id
                                        select new { requirement.Id, profile.ResinMl }).ToDictionaryAsync(row => row.Id, row => row.ResinMl, token);
            var spread = 0;
            foreach (var job in finished.Where(job => perRequirement.ContainsKey(job.FabricationRequirementId)))
            {
                job.ResinUsedMl = perRequirement[job.FabricationRequirementId] * (0.92m + spread++ % 5 * 0.04m);
                job.TelemetryProgress = 1;
            }
        }

        if (!await database.CostSettings.AnyAsync(token))
            database.CostSettings.Add(new Features.Economics.ProductionCostSettings
            {
                Id = Guid.Parse("da100000-0000-4000-8000-000000000060"),
                PurchasedOn = today.AddDays(-150)
            });

        if (!await database.ResinLots.AnyAsync(token))
        {
            var number = 0;
            foreach (var resin in Resins)
            {
                number++;
                database.ResinLots.Add(Lot(number, 1, resin.Tag, 1000m, 1000m, today.AddMonths(11)));
                database.ResinLots.Add(Lot(number, 2, resin.Tag, 1000m, 420m + number * 20m, today.AddMonths(6)));
            }

            // One bottle close to its date, so the expiry warning has something to show.
            database.ResinLots.Add(Lot(1, 3, "night-guard-resin", 1000m, 300m, today.AddDays(18)));
        }

        var types = Resins.Select(item => item.Tag).ToHashSet();
        var printers = await database.Printers.Where(item => item.LoadedResinTag == null && item.RemovedAt == null)
            .OrderBy(item => item.Name).ToListAsync(token);
        var index = 0;
        foreach (var printer in printers)
        {
            var tags = printer.CompatibilityTags.Where(types.Contains).ToArray();
            if (tags.Length == 0) continue;
            var tag = tags[index % tags.Length];
            printer.LoadedResinTag = tag;
            printer.TankCapacityMl = 500;
            // Mostly well filled, one nearly empty so the low-resin alert and refill are visible straight away.
            printer.TankMl = index == 2 ? 70 : 300 + (index * 37 % 180);
            printer.TankExpiresOn = today.AddMonths(6);
            printer.VatPrintCount = 20 + index * 23 % 110;
            printer.VatLifePrints = 150;
            printer.TelemetryState = "Idle";
            printer.LastSeenAt = now;
            index++;
        }

        await database.SaveChangesAsync(token);
    }

    private static ResinLot Lot(int resin, int bottle, string tag, decimal volume, decimal remaining, DateOnly expires) => new()
    {
        Id = DemoSeed.DemoId(50, resin * 10 + bottle),
        ResinTag = tag,
        LotCode = $"L{today(expires)}-{resin:D2}{bottle}",
        VolumeMl = volume,
        RemainingMl = remaining,
        ExpiresOn = expires
    };

    private static string today(DateOnly expires) => expires.ToString("yyMM");
}
