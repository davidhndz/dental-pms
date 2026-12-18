using DentalPMS.Api.Features.Billing;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Gives every demo patient a synthetic benefits plan so estimates have something to work from. The values vary a little
/// by patient so the presentation shows a deductible on some cases and an annual-maximum cap on others.
/// </summary>
internal static class BenefitsDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var covered = await database.BenefitPlans.Select(item => item.PatientId).ToListAsync(token);
        var patients = await database.Patients.Where(item => item.Active && !covered.Contains(item.Id))
            .OrderBy(item => item.PatientNumber).Select(item => item.Id).ToListAsync(token);
        foreach (var (patient, index) in patients.Select((patient, index) => (patient, index)))
        {
            var plan = new PatientBenefitPlan
            {
                PatientId = patient,
                Label = "Demo benefits",
                AnnualMaximum = index % 3 == 2 ? 1000m : 1500m,
                UsedThisYear = (index % 4) * 150m,
                Deductible = 50m,
                DeductibleMet = index % 2 == 0 ? 0m : 50m
            };
            plan.Initialize(null, now);
            database.BenefitPlans.Add(plan);
        }

        await database.SaveChangesAsync(token);
    }
}
